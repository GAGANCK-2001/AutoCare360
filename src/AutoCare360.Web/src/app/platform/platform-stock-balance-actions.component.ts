import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Subject, catchError, finalize, of, switchMap } from 'rxjs';
interface Order { id: string; orderNumber: string }
interface Page { items: Order[]; pageNumber: number; pageSize: number; totalCount: number }
@Component({
  selector: 'app-platform-stock-balance-actions', imports: [FormsModule],
  template: `
    <button type="button" [disabled]="disabled() || saving()" (click)="open('reserve')">Reserve</button>
    <button type="button" [disabled]="disabled() || saving()" (click)="open('adjust')">Request adjustment</button>
    @if (mode(); as current) {
      <form (ngSubmit)="save()" #form="ngForm"><fieldset [disabled]="disabled() || saving()">
        <legend>{{ current === 'reserve' ? 'Reserve stock' : 'Request adjustment' }}</legend>
        @if (current === 'reserve') {
          <label>Repair order <select name="order" required [(ngModel)]="orderId"><option value="">Select order</option>
            @for (order of orders()?.items ?? []; track order.id) { <option [value]="order.id">{{ order.orderNumber }}</option> }
          </select></label>
          @if (orders(); as page) {
            <span>Page {{ page.pageNumber }}; {{ page.totalCount }} orders</span>
            <button type="button" [disabled]="page.pageNumber <= 1" (click)="loadOrders(page.pageNumber - 1)">Previous orders</button>
            <button type="button" [disabled]="page.pageNumber * page.pageSize >= page.totalCount" (click)="loadOrders(page.pageNumber + 1)">Next orders</button>
          }
        } @else {
          <label><input name="damaged" type="checkbox" [(ngModel)]="damaged"> Adjust damaged quantity</label>
          <label>Reason <input name="reason" required maxlength="500" [(ngModel)]="reason"></label>
        }
        <label>Quantity {{ current === 'adjust' ? '(positive or negative)' : '' }} <input name="quantity" type="number" required step="0.0001" [(ngModel)]="quantity"></label>
        <button type="submit" [disabled]="form.invalid">Submit</button><button type="button" (click)="close()">Cancel</button>
      </fieldset></form>
    }
    @if (error()) { <span role="alert">{{ error() }}</span> }
  `,
})
export class PlatformStockBalanceActionsComponent {
  private readonly http = inject(HttpClient); private readonly destroy = inject(DestroyRef);
  private readonly queries = new Subject<number | null>();
  readonly id = input.required<string>(); readonly locationId = input.required<string>(); readonly version = input.required<string>(); readonly disabled = input(false);
  readonly savingChanged = output<boolean>(); readonly completed = output<void>();
  readonly mode = signal<'reserve' | 'adjust' | null>(null); readonly saving = signal(false); readonly error = signal(''); readonly orders = signal<Page | null>(null);
  orderId = ''; quantity: number | null = null; damaged = false; reason = '';
  private key = ''; private fingerprint = '';
  constructor() {
    this.queries.pipe(switchMap(page => page ? this.http.get<Page>('/api/v1/platform/workspace/inventory/orders', { params: { pageNumber: page, pageSize: 10 } })
      .pipe(catchError(() => { this.error.set('Could not load repair orders.'); return of(null); })) : of(null)), takeUntilDestroyed(this.destroy)).subscribe(page => this.orders.set(page));
  }
  open(mode: 'reserve' | 'adjust'): void { if (this.disabled() || this.saving()) return; this.mode.set(mode); this.error.set(''); if (mode === 'reserve') this.loadOrders(1); }
  close(): void { if (!this.saving()) { this.mode.set(null); this.queries.next(null); } }
  loadOrders(page: number): void { this.orderId = ''; this.orders.set(null); this.queries.next(page); }
  save(): void {
    const mode = this.mode(); if (!mode || this.disabled() || this.saving()) return;
    const quantity = Number(this.quantity);
    if (!this.id() || !this.locationId() || !this.version() || !Number.isFinite(quantity) || quantity === 0 ||
      (mode === 'reserve' && (quantity < 0 || !this.orderId)) || (mode === 'adjust' && !this.reason.trim())) { this.error.set('Complete all fields with a valid quantity.'); return; }
    const body = mode === 'reserve' ? { locationId: this.locationId(), version: this.version(), quantity, orderId: this.orderId }
      : { locationId: this.locationId(), version: this.version(), quantity, damaged: this.damaged, reason: this.reason.trim() };
    const path = `/api/v1/platform/workspace/inventory/balances/${encodeURIComponent(this.id())}/${mode === 'reserve' ? 'reservations' : 'adjustments'}`;
    const fingerprint = JSON.stringify([path, body]); if (fingerprint !== this.fingerprint) { this.fingerprint = fingerprint; this.key = crypto.randomUUID(); }
    this.error.set(''); this.saving.set(true); this.savingChanged.emit(true);
    this.http.get<void>('/api/v1/auth/platform/csrf').pipe(switchMap(() => this.http.post(path, body, { headers: { 'Idempotency-Key': this.key } })),
      finalize(() => { this.saving.set(false); this.savingChanged.emit(false); }), takeUntilDestroyed(this.destroy)).subscribe({
      next: () => { this.mode.set(null); this.fingerprint = ''; this.key = ''; this.completed.emit(); },
      error: () => this.error.set('Could not confirm the operation. Refresh the balance before retrying.'),
    });
  }
}
