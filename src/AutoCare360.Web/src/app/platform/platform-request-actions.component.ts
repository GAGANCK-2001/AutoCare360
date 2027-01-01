import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { finalize, switchMap } from 'rxjs';

@Component({
  selector: 'app-platform-request-actions', imports: [FormsModule],
  template: `
    @if (status() === 'New' || status() === 'Scheduled') {
      <button type="button" [disabled]="disabled() || saving()" (click)="run('check-in')">Check in</button>
      @if (!scheduling()) { <button type="button" [disabled]="disabled() || saving()" (click)="scheduling.set(true)">Schedule</button> }
      @else {
        <label>Appointment in the garage's local time <input type="datetime-local" [(ngModel)]="appointment"></label>
        <button type="button" [disabled]="disabled() || saving() || !appointment" (click)="run('schedule')">Save appointment</button>
        <button type="button" [disabled]="disabled() || saving()" (click)="scheduling.set(false)">Close schedule</button>
      }
    }
    @if (status() === 'CheckedIn') {
      <button type="button" [disabled]="disabled() || saving()" (click)="run('convert')">Convert to repair order</button>
    }
    @if (status() !== 'Cancelled' && status() !== 'Converted') {
      @if (!cancelling()) { <button type="button" [disabled]="disabled() || saving()" (click)="cancelling.set(true)">Cancel request</button> }
      @else {
        <label>Cancellation reason <input [(ngModel)]="reason" maxlength="500"></label>
        <button type="button" [disabled]="disabled() || saving() || !reason.trim()" (click)="run('cancel')">Confirm cancellation</button>
        <button type="button" [disabled]="disabled() || saving()" (click)="cancelling.set(false)">Keep request</button>
      }
    }
    @if (error()) { <span role="alert">{{ error() }}</span> }
  `,
})
export class PlatformRequestActionsComponent {
  private readonly http = inject(HttpClient); private readonly destroy = inject(DestroyRef);
  readonly disabled = input(false); readonly id = input.required<string>(); readonly version = input.required<string>(); readonly status = input.required<string>();
  readonly savingChanged = output<boolean>(); readonly completed = output<void>();
  readonly saving = signal(false); readonly cancelling = signal(false); readonly scheduling = signal(false); readonly error = signal('');
  reason = ''; appointment = ''; private conversionFingerprint = ''; private conversionKey = '';
  run(action: 'check-in' | 'convert' | 'cancel' | 'schedule'): void {
    if (this.disabled() || this.saving() || !this.id() || !this.version() || (action === 'cancel' && !this.reason.trim()) ||
        (action === 'schedule' && !this.appointment)) return;
    const fingerprint = this.id() + ':' + this.version();
    if (action === 'convert' && this.conversionFingerprint !== fingerprint) {
      this.conversionFingerprint = fingerprint; this.conversionKey = crypto.randomUUID();
    }
    const body = action === 'cancel' ? { version: this.version(), reason: this.reason.trim() }
      : action === 'schedule' ? { version: this.version(), localAppointment: this.appointment } : { version: this.version() };
    const headers: Record<string, string> = action === 'convert' ? { 'Idempotency-Key': this.conversionKey } : {};
    this.error.set(''); this.saving.set(true); this.savingChanged.emit(true);
    this.http.get<void>('/api/v1/auth/platform/csrf').pipe(
      switchMap(() => this.http.post(`/api/v1/platform/workspace/service-requests/${encodeURIComponent(this.id())}/${action}`, body, { headers })),
      finalize(() => { this.saving.set(false); this.savingChanged.emit(false); }), takeUntilDestroyed(this.destroy),
    ).subscribe({ next: () => this.completed.emit(), error: () => this.error.set('Could not confirm the action. Refresh the request before trying again.') });
  }
}
