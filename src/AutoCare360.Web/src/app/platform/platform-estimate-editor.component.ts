import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { finalize, switchMap } from 'rxjs';
import { Estimate, EstimateLineInput } from '../estimates/estimate.models';
const blankLine = (): EstimateLineInput => ({ type: 'Labor', description: '', quantity: 1, unitRate: 0, discountRate: 0 });
@Component({
  selector: 'app-platform-estimate-editor', imports: [FormsModule],
  template: `
    @if (orderId()) { <button type="button" [disabled]="disabled() || saving()" (click)="open('create')">Create estimate</button> }
    @if (estimateId()) {
      @if (status() === 'Draft') { <button type="button" [disabled]="disabled() || saving()" (click)="open('draft')">Edit draft</button> }
      @else if (status() !== 'Cancelled') { <button type="button" [disabled]="disabled() || saving()" (click)="open('revise')">Create revision</button> }
    }
    @if (loading()) { <p>Loading current estimate…</p> }
    @if (mode(); as current) {
      <form (ngSubmit)="save()" #form="ngForm"><fieldset [disabled]="disabled() || saving()">
        <legend>{{ current === 'create' ? 'New estimate' : current === 'draft' ? 'Edit draft' : 'New revision' }}</legend>
        <p>Prices and totals are calculated by the garage's pricing policy when saved.</p>
        @for (line of lines; track $index; let i = $index) {
          <fieldset><legend>Line {{ i + 1 }}</legend>
            <label>Type <select [name]="'type' + i" [(ngModel)]="line.type"><option>Labor</option><option>Part</option><option>Fee</option></select></label>
            <label>Description <input [name]="'description' + i" required maxlength="200" [(ngModel)]="line.description"></label>
            <label>Quantity <input [name]="'quantity' + i" type="number" required min="0.0001" max="100000" step="0.0001" [(ngModel)]="line.quantity"></label>
            <label>Unit rate <input [name]="'rate' + i" type="number" required min="0" max="1000000" step="0.0001" [(ngModel)]="line.unitRate"></label>
            <label>Discount fraction (0–1) <input [name]="'discount' + i" type="number" required min="0" max="1" step="0.0001" [(ngModel)]="line.discountRate"></label>
            <button type="button" [disabled]="lines.length <= 1" (click)="removeLine(i)">Remove line</button>
          </fieldset>
        }
        <button type="button" [disabled]="lines.length >= 100" (click)="addLine()">Add line</button>
        <button type="submit" [disabled]="form.invalid">Save estimate</button><button type="button" (click)="close()">Cancel</button>
      </fieldset></form>
    }
    @if (error()) { <p role="alert">{{ error() }}</p> }
  `,
})
export class PlatformEstimateEditorComponent {
  private readonly http = inject(HttpClient); private readonly destroy = inject(DestroyRef);
  readonly orderId = input(''); readonly estimateId = input(''); readonly status = input(''); readonly disabled = input(false);
  readonly savingChanged = output<boolean>(); readonly completed = output<void>(); readonly saving = signal(false); readonly loading = signal(false);
  readonly error = signal(''); readonly mode = signal<'create' | 'draft' | 'revise' | null>(null);
  lines: EstimateLineInput[] = [blankLine()]; private version = ''; private fingerprint = ''; private key = '';
  open(mode: 'create' | 'draft' | 'revise'): void {
    if (this.disabled() || this.saving() || this.loading()) return;
    this.error.set('');
    if (mode === 'create') { if (!this.orderId()) return; this.lines = [blankLine()]; this.version = ''; this.mode.set(mode); return; }
    if (!this.estimateId()) return;
    this.loading.set(true); this.savingChanged.emit(true);
    this.http.get<Estimate>(`/api/v1/platform/workspace/estimates/${encodeURIComponent(this.estimateId())}`).pipe(
      finalize(() => { this.loading.set(false); this.savingChanged.emit(false); }), takeUntilDestroyed(this.destroy)).subscribe({
      next: estimate => {
        if (estimate.id !== this.estimateId() || (mode === 'draft' ? estimate.status !== 'Draft' : estimate.status === 'Draft' || estimate.status === 'Cancelled')) {
          this.error.set('The estimate changed. Refresh before editing.'); return;
        }
        this.version = estimate.version;
        this.lines = estimate.currentRevision.pricing.lines.map(line => ({ type: line.type, description: line.description, quantity: line.quantity, unitRate: line.unitRate, discountRate: line.discountRate }));
        this.mode.set(mode);
      }, error: () => this.error.set('Could not load the current estimate. Refresh before editing.'),
    });
  }
  close(): void { if (!this.saving()) this.mode.set(null); }
  addLine(): void { if (this.lines.length < 100) this.lines.push(blankLine()); }
  removeLine(index: number): void { if (this.lines.length > 1) this.lines.splice(index, 1); }
  save(): void {
    const mode = this.mode(); if (!mode || this.disabled() || this.saving()) return;
    const lines = this.lines.map(line => ({ ...line, description: line.description.trim() }));
    if (!lines.length || lines.some(line => !line.description || !Number.isFinite(line.quantity) || line.quantity <= 0 || line.quantity > 100000 ||
      !Number.isFinite(line.unitRate) || line.unitRate < 0 || line.unitRate > 1000000 || !Number.isFinite(line.discountRate) || line.discountRate < 0 || line.discountRate > 1)) {
      this.error.set('Complete all estimate lines with valid values.'); return;
    }
    const path = mode === 'create' ? `/api/v1/platform/workspace/repair-orders/${encodeURIComponent(this.orderId())}/estimates`
      : `/api/v1/platform/workspace/estimates/${encodeURIComponent(this.estimateId())}/${mode === 'draft' ? 'draft' : 'revise'}`;
    const body = mode === 'create' ? { lines } : { version: this.version, draft: { lines } };
    const fingerprint = JSON.stringify([path, body]); if (fingerprint !== this.fingerprint) { this.fingerprint = fingerprint; this.key = crypto.randomUUID(); }
    const headers = { 'Idempotency-Key': this.key };
    this.error.set(''); this.saving.set(true); this.savingChanged.emit(true);
    this.http.get<void>('/api/v1/auth/platform/csrf').pipe(switchMap(() => mode === 'draft' ? this.http.put(path, body) : this.http.post(path, body, { headers })),
      finalize(() => { this.saving.set(false); this.savingChanged.emit(false); }), takeUntilDestroyed(this.destroy)).subscribe({
      next: () => { this.mode.set(null); this.fingerprint = ''; this.key = ''; this.completed.emit(); },
      error: () => this.error.set('Could not confirm the estimate was saved. Your lines are retained; refresh if the version changed.'),
    });
  }
}
