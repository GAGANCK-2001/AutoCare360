import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { finalize, switchMap } from 'rxjs';
@Component({
  selector: 'app-platform-estimate-actions', imports: [FormsModule],
  template: `
    @if (status() === 'Draft') { <button type="button" [disabled]="disabled() || saving()" (click)="run('submit')">Submit estimate</button> }
    @if (status() === 'Submitted') {
      <button type="button" [disabled]="disabled() || saving()" (click)="decision.set('approve')">Record approval</button>
      <button type="button" [disabled]="disabled() || saving()" (click)="decision.set('decline')">Record decline</button>
    }
    @if (status() === 'Draft' || status() === 'Submitted') {
      <button type="button" [disabled]="disabled() || saving()" (click)="decision.set('cancel')">Cancel estimate</button>
    }
    @if (decision(); as action) {
      <form (ngSubmit)="run(action)" #form="ngForm"><fieldset [disabled]="disabled() || saving()">
        <legend>{{ action === 'approve' ? 'Record approval' : action === 'decline' ? 'Record decline' : 'Cancel estimate' }}</legend>
        @if (action !== 'cancel') {
          <label>Evidence reference <input name="reference" required maxlength="100" pattern="[A-Za-z0-9._-]+" [(ngModel)]="reference"></label>
          <label>Method <select name="method" [(ngModel)]="method"><option>InPerson</option><option>Phone</option><option>Written</option></select></label>
          <label>Verified at (local time) <input name="verified" type="datetime-local" required [(ngModel)]="verified"></label>
        }
        @if (action !== 'approve') { <label>Reason <input name="reason" required maxlength="500" [(ngModel)]="reason"></label> }
        <button type="submit" [disabled]="form.invalid">Confirm</button><button type="button" (click)="decision.set(null)">Back</button>
      </fieldset></form>
    }
    @if (error()) { <p role="alert">{{ error() }}</p> }
  `,
})
export class PlatformEstimateActionsComponent {
  private readonly http = inject(HttpClient); private readonly destroy = inject(DestroyRef);
  readonly id = input.required<string>(); readonly version = input.required<string>(); readonly status = input.required<string>(); readonly revisionId = input.required<string>(); readonly disabled = input(false);
  readonly savingChanged = output<boolean>(); readonly completed = output<void>(); readonly saving = signal(false); readonly error = signal('');
  readonly decision = signal<'approve' | 'decline' | 'cancel' | null>(null);
  reference = ''; method = 'InPerson'; verified = ''; reason = '';
  run(action: 'submit' | 'approve' | 'decline' | 'cancel'): void {
    if (this.disabled() || this.saving() || !this.id() || !this.version()) return;
    let body: object = { version: this.version() };
    if (action === 'approve' || action === 'decline') {
      const verifiedAt = new Date(this.verified);
      if (!this.revisionId() || !/^[A-Za-z0-9._-]{1,100}$/.test(this.reference.trim()) || !this.verified ||
          !Number.isFinite(verifiedAt.getTime()) || verifiedAt.getTime() > Date.now() || (action === 'decline' && !this.reason.trim())) {
        this.error.set('Provide a valid evidence reference and verification time, and a reason for a decline.'); return;
      }
      body = { version: this.version(), revisionId: this.revisionId(), reason: action === 'decline' ? this.reason.trim() : null,
        evidence: { reference: this.reference.trim(), method: this.method, verifiedAtUtc: verifiedAt.toISOString() } };
    } else if (action === 'cancel') {
      if (!this.reason.trim()) { this.error.set('Enter a cancellation reason.'); return; }
      body = { version: this.version(), revisionId: '00000000-0000-0000-0000-000000000000', reason: this.reason.trim() };
    }
    this.error.set(''); this.saving.set(true); this.savingChanged.emit(true);
    this.http.get<void>('/api/v1/auth/platform/csrf').pipe(switchMap(() => this.http.post(`/api/v1/platform/workspace/estimates/${encodeURIComponent(this.id())}/${action}`, body)),
      finalize(() => { this.saving.set(false); this.savingChanged.emit(false); }), takeUntilDestroyed(this.destroy))
      .subscribe({ next: () => this.completed.emit(), error: () => this.error.set('Could not confirm the estimate action. Refresh before retrying.') });
  }
}
