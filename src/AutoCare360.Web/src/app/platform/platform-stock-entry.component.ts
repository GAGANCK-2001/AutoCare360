import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Subject, catchError, finalize, of, switchMap } from 'rxjs';
interface Part { id: string; sku: string; description: string; unit: string }
interface PartPage { items: Part[]; pageNumber: number; pageSize: number; totalCount: number }
@Component({
  selector: 'app-platform-stock-entry', imports: [FormsModule],
  template: `
    <button type="button" [disabled]="disabled() || saving()" (click)="open('part')">Add part</button>
    <button type="button" [disabled]="disabled() || saving()" (click)="open('receipt')">Receive stock</button>
    @if (mode(); as current) {
      <form (ngSubmit)="save()" #form="ngForm"><fieldset [disabled]="disabled() || saving()">
        <legend>{{ current === 'part' ? 'Add part' : 'Receive stock' }}</legend>
        @if (current === 'part') {
          <label>SKU <input name="sku" required maxlength="64" pattern="[A-Za-z0-9._-]+" [(ngModel)]="sku"></label>
          <label>Description <input name="description" required maxlength="200" [(ngModel)]="description"></label>
          <label>Unit <input name="unit" required maxlength="32" [(ngModel)]="unit"></label>
        } @else {
          <label>Find part <input name="search" [(ngModel)]="search"></label>
          <button type="button" (click)="loadParts(1)">Search</button>
          <label>Part <select name="part" required [(ngModel)]="partId"><option value="">Select part</option>
            @for (part of parts()?.items ?? []; track part.id) { <option [value]="part.id">{{ part.sku }} — {{ part.description }}</option> }
          </select></label>
          @if (parts(); as page) {
            <span>Page {{ page.pageNumber }}; {{ page.totalCount }} parts</span>
            <button type="button" [disabled]="page.pageNumber <= 1" (click)="loadParts(page.pageNumber - 1)">Previous parts</button>
            <button type="button" [disabled]="page.pageNumber * page.pageSize >= page.totalCount" (click)="loadParts(page.pageNumber + 1)">Next parts</button>
          }
          <label>Quantity <input name="quantity" type="number" required min="0.0001" step="0.0001" [(ngModel)]="quantity"></label>
          <label>Receipt reference <input name="reference" required maxlength="100" [(ngModel)]="reference"></label>
          @if (!locationId()) { <p>Stock location is unavailable.</p> }
        }
        <button type="submit" [disabled]="form.invalid || (current === 'receipt' && !locationId())">Save</button>
        <button type="button" (click)="close()">Cancel</button>
      </fieldset></form>
    }
    @if (error()) { <p role="alert">{{ error() }}</p> }
  `,
})
export class PlatformStockEntryComponent {
  private readonly http = inject(HttpClient); private readonly destroy = inject(DestroyRef);
  private readonly partQueries = new Subject<{ page: number; search: string } | null>();
  readonly disabled = input(false); readonly savingChanged = output<boolean>(); readonly completed = output<void>();
  readonly mode = signal<'part' | 'receipt' | null>(null); readonly saving = signal(false); readonly error = signal('');
  readonly parts = signal<PartPage | null>(null); readonly locationId = signal('');
  sku = ''; description = ''; unit = ''; search = ''; partId = ''; quantity: number | null = null; reference = '';
  private fingerprint = ''; private key = '';
  constructor() {
    this.partQueries.pipe(switchMap(query => query ? this.http.get<PartPage>('/api/v1/platform/workspace/inventory/parts',
      { params: { pageNumber: query.page, pageSize: 10, search: query.search } }).pipe(catchError(() => { this.error.set('Could not load parts.'); return of(null); })) : of(null)),
      takeUntilDestroyed(this.destroy)).subscribe(page => this.parts.set(page));
  }
  open(mode: 'part' | 'receipt'): void {
    if (this.disabled() || this.saving()) return;
    this.mode.set(mode); this.error.set('');
    if (mode === 'receipt') {
      this.locationId.set(''); this.loadParts(1);
      this.http.get<{ id: string }>('/api/v1/platform/workspace/inventory/location').pipe(takeUntilDestroyed(this.destroy))
        .subscribe({ next: location => this.locationId.set(location.id), error: () => this.error.set('Could not load the stock location.') });
    }
  }
  close(): void { if (!this.saving()) { this.mode.set(null); this.partQueries.next(null); } }
  loadParts(page: number): void { this.partId = ''; this.parts.set(null); this.partQueries.next({ page, search: this.search.trim() }); }
  save(): void {
    const mode = this.mode(); if (!mode || this.disabled() || this.saving()) return;
    const part = { sku: this.sku.trim(), description: this.description.trim(), unit: this.unit.trim() };
    const receipt = { partId: this.partId, locationId: this.locationId(), quantity: Number(this.quantity), reference: this.reference.trim() };
    if (mode === 'part' ? !part.sku || !part.description || !part.unit :
      !receipt.partId || !receipt.locationId || !Number.isFinite(receipt.quantity) || receipt.quantity <= 0 || !receipt.reference) {
      this.error.set('Complete all fields.'); return;
    }
    const body = mode === 'part' ? part : receipt; const fingerprint = JSON.stringify([mode, body]);
    if (fingerprint !== this.fingerprint) { this.fingerprint = fingerprint; this.key = crypto.randomUUID(); }
    this.error.set(''); this.saving.set(true); this.savingChanged.emit(true);
    this.http.get<void>('/api/v1/auth/platform/csrf').pipe(switchMap(() => this.http.post(
      `/api/v1/platform/workspace/inventory/${mode === 'part' ? 'parts' : 'receipts'}`, body, { headers: { 'Idempotency-Key': this.key } })),
      finalize(() => { this.saving.set(false); this.savingChanged.emit(false); }), takeUntilDestroyed(this.destroy))
      .subscribe({ next: () => { this.mode.set(null); this.fingerprint = ''; this.key = ''; this.completed.emit(); },
        error: () => this.error.set('Could not confirm the operation. Retry unchanged to use the same request key.') });
  }
}
