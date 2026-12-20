import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { EMPTY, Observable, Subject, catchError, finalize, map, switchMap, takeUntil } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { EligiblePage, Invoice, InvoicePage, Payment } from './billing.models';
import { BillingService } from './billing.service';

type Mode = 'view' | 'create' | 'refresh' | 'issue' | 'payment' | 'reverse';
const guid = /^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i;
const reference = [Validators.required, Validators.maxLength(100), Validators.pattern(/^[A-Za-z0-9_-]+(?:\.[A-Za-z0-9_-]+)*$/)];

@Component({
  selector: 'app-billing-workspace',
  imports: [ReactiveFormsModule, DatePipe],
  templateUrl: './billing-workspace.component.html',
  styleUrls: ['../customers/customers.component.css', '../claims/claims-workspace.component.css'],
})
export class BillingWorkspaceComponent {
  readonly auth = inject(AuthService);
  private readonly api = inject(BillingService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly loads = new Subject<{ kind: 'list' | 'detail' | 'eligible' | 'payments'; id: string; page: number }>();
  private readonly stop = new Subject<void>();
  private key = '';
  private fingerprint = '';
  private version = '';
  readonly page = signal<InvoicePage | null>(null);
  readonly eligible = signal<EligiblePage | null>(null);
  readonly selected = signal<Invoice | null>(null);
  readonly payments = signal<Payment[]>([]);
  readonly mode = signal<Mode>('view');
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly formError = signal('');
  readonly notice = signal('');
  readonly orderId = signal('');
  readonly paymentId = signal('');
  readonly form = new FormGroup({
    amount: new FormControl<number | null>(null, [Validators.required, Validators.min(0.0001)]),
    reference: new FormControl('', { nonNullable: true, validators: reference }),
    method: new FormControl('Cash', { nonNullable: true }),
    received: new FormControl('', { nonNullable: true, validators: Validators.required }),
    reason: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(500), Validators.pattern(/.*\S.*/s)] }),
  });

  constructor() {
    this.loads.pipe(switchMap(({ kind, id, page }) => {
      this.loading.set(true); this.error.set('');
      const request: Observable<unknown> = kind === 'list' ? this.api.list(page) : kind === 'detail' ? this.api.get(id)
        : kind === 'eligible' ? this.api.eligible(page) : this.api.payments(id);
      return request.pipe(catchError(e => { this.error.set(billingError(e)); return EMPTY; }),
        finalize(() => this.loading.set(false)),
        // Keep the response associated with the request that produced it.
        map(value => ({ kind, value, id })));
    }), takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy)).subscribe(({ kind, value, id }) => {
      if (kind === 'list') this.page.set(value as InvoicePage);
      if (kind === 'eligible') this.eligible.set(value as EligiblePage);
      if (kind === 'detail') {
        this.selected.set(value as Invoice);
        if (this.auth.can('payments.read')) this.loads.next({ kind: 'payments', id, page: 1 });
      }
      if (kind === 'payments') this.payments.set(value as Payment[]);
    });
    this.route.queryParamMap.pipe(takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy)).subscribe(params => {
      this.clear();
      const id = params.get('invoiceId') ?? '';
      if (id && !guid.test(id)) { this.error.set('Invoice not found.'); return; }
      this.loads.next({ kind: id ? 'detail' : 'list', id, page: 1 });
    });
    this.auth.workspaceChanged.pipe(takeUntilDestroyed(this.destroy)).subscribe(() => this.clear());
  }
  private clear() {
    this.stop.next(); this.busy.set(false); this.selected.set(null); this.page.set(null); this.eligible.set(null);
    this.payments.set([]); this.mode.set('view'); this.reset();
  }
  private reset() {
    this.key = ''; this.fingerprint = ''; this.formError.set(''); this.orderId.set(''); this.paymentId.set('');
    this.form.reset({ amount: null, reference: '', method: 'Cash', received: '', reason: '' });
  }
  open(id: string) { void this.router.navigate(['/billing'], { queryParams: { invoiceId: id } }); }
  all() { void this.router.navigate(['/billing']); }
  listPage(page: number) { if (page > 0) this.loads.next({ kind: 'list', id: '', page }); }
  eligiblePage(page: number) { if (page > 0) { this.orderId.set(''); this.loads.next({ kind: 'eligible', id: '', page }); } }
  retry() {
    if (this.busy()) return;
    if (this.mode() !== 'view' && this.mode() !== 'create') {
      if (!window.confirm('Discard this form and reload the current invoice?')) return;
      this.reset(); this.mode.set('view');
    }
    if (this.mode() === 'create') this.eligiblePage(this.eligible()?.pageNumber ?? 1);
    else if (this.selected()) this.loads.next({ kind: 'detail', id: this.selected()!.id, page: 1 });
    else if (this.route.snapshot.queryParamMap.get('invoiceId')) this.loads.next({ kind: 'detail', id: this.route.snapshot.queryParamMap.get('invoiceId')!, page: 1 });
    else this.listPage(this.page()?.pageNumber ?? 1);
  }
  allowed(mode: Mode) {
    const i = this.selected(), draft = i?.state === 0;
    switch (mode) {
      case 'create': return this.auth.can('billing.draft');
      case 'refresh': return !!i && draft && this.auth.can('billing.draft');
      case 'issue': return !!i && draft && this.auth.can('billing.issue');
      case 'payment': return i?.state === 1 && i.outstanding > 0 && this.auth.can('payments.record');
      case 'reverse': return i?.state === 1 && this.auth.can('payments.reverse') && this.auth.can('payments.read');
      default: return true;
    }
  }
  start(mode: Mode, payment?: Payment) {
    if (this.busy() || !this.allowed(mode) || (mode === 'reverse' && (!payment || payment.reversed))) return;
    this.reset(); this.mode.set(mode); this.version = this.selected()?.version ?? ''; this.notice.set('');
    if (payment) this.paymentId.set(payment.id);
    if (mode === 'create') { this.eligible.set(null); this.eligiblePage(1); }
  }
  cancel() { if (!this.busy()) { this.reset(); this.mode.set('view'); this.error.set(''); } }
  submit() {
    const mode = this.mode(), i = this.selected(), order = this.eligible()?.items.find(x => x.orderId === this.orderId());
    if (this.busy() || mode === 'view' || !this.allowed(mode)) return;
    this.form.markAllAsTouched();
    const f = this.form.getRawValue();
    if ((mode === 'create' && !order) || (mode === 'payment' && (!f.amount || f.amount <= 0 ||
        !f.reference || !f.received || !Number.isFinite(new Date(f.received).getTime()) ||
        new Date(f.received).getTime() > Date.now() || this.form.controls.reference.invalid ||
        this.form.controls.method.invalid)) ||
        (mode === 'reverse' && (this.form.controls.reason.invalid || !this.paymentId()))) {
      this.formError.set('Complete the required fields with valid values.'); return;
    }
    const body = mode === 'payment' ? { version: this.version, amount: f.amount!, currency: i!.currency,
      reference: f.reference, method: f.method, receivedAtUtc: new Date(f.received).toISOString() } : null;
    const fingerprint = JSON.stringify([mode, i?.id, this.version, order, body, this.paymentId(), f.reason]);
    if (fingerprint !== this.fingerprint) { this.key = crypto.randomUUID(); this.fingerprint = fingerprint; }
    const key = this.key;
    const request = mode === 'create' ? this.api.create(order!.orderId, order!.revisionId, order!.executionVersion, key)
      : mode === 'refresh' ? this.api.refresh(i!.id, this.version, key)
      : mode === 'issue' ? this.api.issue(i!.id, this.version, key)
      : mode === 'payment' ? this.api.record(i!.id, body!, key)
      : this.api.reverse(i!.id, this.version, this.paymentId(), f.reason.trim(), key);
    this.busy.set(true); this.formError.set('');
    request.pipe(takeUntil(this.stop), takeUntilDestroyed(this.destroy), finalize(() => this.busy.set(false))).subscribe({
      next: invoice => {
        this.selected.set(invoice); this.mode.set('view'); this.reset(); this.notice.set('Billing action completed.');
        if (mode === 'create') this.open(invoice.id);
        else if (this.auth.can('payments.read')) this.loads.next({ kind: 'payments', id: invoice.id, page: 1 });
      },
      error: e => this.formError.set(billingError(e)),
    });
  }
}
export function billingError(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 0) return 'Network unavailable. Retry the same submission to avoid duplicates.';
    if (error.status === 400) return 'Check the entered values and billing configuration.';
    if (error.status === 401 || error.status === 403) return 'Your account cannot perform this action.';
    if (error.status === 404) return 'This billing record is unavailable.';
    if (error.status === 409) return 'The record changed or the action conflicts. Refresh before trying again.';
  }
  return 'Billing is unavailable. Retry the same submission or refresh to check its status.';
}
