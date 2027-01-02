import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { finalize, of, switchMap } from 'rxjs';
import { EligiblePage, Invoice, Payment } from '../billing/billing.models';
type Mode = 'create' | 'draft' | 'issue' | 'payment' | 'reverse';
@Component({ selector: 'app-platform-billing-workflow', imports: [FormsModule], template: `
  @if (!invoiceId()) { <button type="button" [disabled]="locked()" (click)="open('create')">Draft invoice</button> }
  @else if (state() === 0) {
    <button type="button" [disabled]="locked()" (click)="open('draft')">Refresh invoice draft</button><button type="button" [disabled]="locked()" (click)="open('issue')">Issue invoice</button>
  } @else if (state() === 1) {
    <button type="button" [disabled]="locked()" (click)="open('payment')">Record payment</button><button type="button" [disabled]="locked()" (click)="open('reverse')">Reverse payment</button>
  }
  @if (loading()) { <p>Loading billing references…</p> }
  @if (mode(); as current) {
    <form (ngSubmit)="save()" #form="ngForm"><fieldset [disabled]="locked()"><legend>{{ current }} invoice</legend>
      @if (current === 'create') {
        <label>Ready repair order <select name="order" required [(ngModel)]="orderId"><option value="">Select order</option>
          @for (order of eligible()?.items ?? []; track order.orderId) { <option [value]="order.orderId">{{ order.orderId }}</option> }
        </select></label>
        @if (eligible(); as page) {
          <span>Page {{ page.pageNumber }}; {{ page.totalCount }} ready orders</span>
          <button type="button" [disabled]="page.pageNumber <= 1" (click)="loadEligible(page.pageNumber - 1)">Previous orders</button><button type="button" [disabled]="page.pageNumber * page.pageSize >= page.totalCount" (click)="loadEligible(page.pageNumber + 1)">Next orders</button>
        }
      } @else { <p>Invoice {{ invoice()?.number ?? 'Draft' }}. Total {{ invoice()?.total }} {{ invoice()?.currency }}; outstanding {{ invoice()?.outstanding }}.</p> }
      @if (current === 'issue') { <p>Issuing finalizes this invoice snapshot.</p> }
      @if (current === 'payment') {
        <label>Amount <input name="amount" type="number" required min="0.0001" step="0.0001" [(ngModel)]="amount"></label>
        <label>Method <select name="method" [(ngModel)]="method"><option>Cash</option><option>BankTransfer</option><option>Other</option></select></label>
        <label>Payment reference <input name="reference" required maxlength="100" pattern="[A-Za-z0-9._-]+" [(ngModel)]="reference"></label>
        <label>Received at (local time) <input name="received" required type="datetime-local" [(ngModel)]="received"></label>
      }
      @if (current === 'reverse') {
        <label>Payment <select name="payment" required [(ngModel)]="paymentId"><option value="">Select unreversed payment</option>
          @for (payment of payments(); track payment.id) { @if (!payment.reversed) { <option [value]="payment.id">{{ payment.amount }} {{ payment.currency }} — {{ payment.method }} — {{ payment.receivedAtUtc }}</option> } }
        </select></label><label>Reversal reason <textarea name="reason" required maxlength="500" [(ngModel)]="reason"></textarea></label>
        <p>Platform self-reversal is separately audited. Reversal can affect delivery readiness.</p>
      }
      <button type="submit" [disabled]="form.invalid">Confirm</button><button type="button" (click)="mode.set(null)">Cancel</button>
    </fieldset></form>
  }
  @if (error()) { <p role="alert">{{ error() }}</p> }
` })
export class PlatformBillingWorkflowComponent {
  private readonly http = inject(HttpClient); private readonly destroy = inject(DestroyRef);
  readonly invoiceId = input(''); readonly state = input<number>(0); readonly disabled = input(false);
  readonly savingChanged = output<boolean>(); readonly completed = output<void>(); readonly loading = signal(false); readonly saving = signal(false); readonly mode = signal<Mode | null>(null); readonly error = signal('');
  readonly eligible = signal<EligiblePage | null>(null); readonly invoice = signal<Invoice | null>(null); readonly payments = signal<Payment[]>([]);
  orderId = ''; paymentId = ''; amount: number | null = null; method = 'Cash'; reference = ''; received = ''; reason = '';
  private fingerprint = ''; private key = '';
  locked(): boolean { return this.disabled() || this.loading() || this.saving(); }
  loadEligible(page: number): void {
    if (this.locked()) return;
    this.orderId = ''; this.eligible.set(null); this.loading.set(true); this.savingChanged.emit(true);
    this.http.get<EligiblePage>('/api/v1/platform/workspace/billing/eligible-orders', { params: { pageNumber: page, pageSize: 10 } }).pipe(
      finalize(() => { this.loading.set(false); this.savingChanged.emit(false); }), takeUntilDestroyed(this.destroy)).subscribe({ next: result => this.eligible.set(result), error: () => this.error.set('Could not load billing readiness.') });
  }
  open(mode: Mode): void {
    if (this.locked()) return; this.mode.set(null); this.error.set(''); this.paymentId = '';
    if (mode === 'create') { this.mode.set(mode); this.loadEligible(1); return; }
    this.loading.set(true); this.savingChanged.emit(true);
    this.http.get<Invoice>(`/api/v1/platform/workspace/invoices/${encodeURIComponent(this.invoiceId())}`).pipe(
      switchMap(invoice => { this.invoice.set(invoice); return mode === 'reverse' ? this.http.get<Payment[]>(`/api/v1/platform/workspace/invoices/${encodeURIComponent(this.invoiceId())}/payments`) : of([]); }),
      finalize(() => { this.loading.set(false); this.savingChanged.emit(false); }), takeUntilDestroyed(this.destroy)).subscribe({
        next: payments => { this.payments.set(payments); this.mode.set(mode); }, error: () => this.error.set('Could not load current invoice or payments.'),
      });
  }
  save(): void {
    const mode = this.mode(); if (!mode || this.locked()) return;
    const invoice = this.invoice(); let path: string; let body: object;
    if (mode === 'create') {
      const source = this.eligible()?.items.find(order => order.orderId === this.orderId); if (!source) { this.error.set('Select a ready order.'); return; }
      path = `/api/v1/platform/workspace/repair-orders/${encodeURIComponent(source.orderId)}/invoices`; body = { revisionId: source.revisionId, executionVersion: source.executionVersion };
    } else {
      if (!invoice || invoice.id !== this.invoiceId()) return;
      path = `/api/v1/platform/workspace/invoices/${encodeURIComponent(invoice.id)}/${mode === 'reverse' ? 'payments/reverse' : mode === 'payment' ? 'payments' : mode}`;
      body = { version: invoice.version };
      if (mode === 'payment') {
        const receivedAt = new Date(this.received); if (!this.amount || this.amount <= 0 || !Number.isFinite(this.amount) || !this.reference.trim() || !Number.isFinite(receivedAt.getTime()) || receivedAt.getTime() > Date.now()) { this.error.set('Provide a valid amount, reference and received time.'); return; }
        body = { version: invoice.version, amount: this.amount, currency: invoice.currency, method: this.method, reference: this.reference.trim(), receivedAtUtc: receivedAt.toISOString() };
      } else if (mode === 'reverse') {
        if (!this.payments().some(payment => payment.id === this.paymentId && !payment.reversed) || !this.reason.trim()) { this.error.set('Select an unreversed payment and provide a reason.'); return; }
        body = { version: invoice.version, paymentId: this.paymentId, reason: this.reason.trim() };
      }
    }
    const fingerprint = JSON.stringify([path, body]); if (fingerprint !== this.fingerprint) { this.fingerprint = fingerprint; this.key = crypto.randomUUID(); }
    const headers = { 'Idempotency-Key': this.key }; this.error.set(''); this.saving.set(true); this.savingChanged.emit(true);
    this.http.get<void>('/api/v1/auth/platform/csrf').pipe(switchMap(() => mode === 'draft' ? this.http.put(path, body, { headers }) : this.http.post(path, body, { headers })),
      finalize(() => { this.saving.set(false); this.savingChanged.emit(false); }), takeUntilDestroyed(this.destroy)).subscribe({ next: () => { this.mode.set(null); this.fingerprint = ''; this.key = ''; this.completed.emit(); }, error: () => this.error.set('Could not confirm the billing action. Input is retained; refresh if the invoice changed.') });
  }
}
