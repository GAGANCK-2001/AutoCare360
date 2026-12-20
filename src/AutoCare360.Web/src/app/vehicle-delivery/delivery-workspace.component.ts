import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { EMPTY, Observable, Subject, catchError, finalize, map, switchMap, takeUntil } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { Delivery, DeliveryPage, DeliverySource, Handover, OdometerUnit, RecipientCategory, VerificationMethod } from './delivery.models';
import { DeliveryService } from './delivery.service';

type Mode = 'list' | 'eligible' | 'detail';
type Action = 'prepare' | 'complete' | 'cancel';
const guid = /^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i;
const controlled = /^[A-Za-z0-9_-]+(?:\.[A-Za-z0-9_-]+)*$/;
const nonblank = (max: number) => [Validators.required, Validators.maxLength(max), Validators.pattern(/.*\S.*/s)];

@Component({
  selector: 'app-delivery-workspace',
  imports: [ReactiveFormsModule, DatePipe],
  templateUrl: './delivery-workspace.component.html',
  styleUrls: ['../customers/customers.component.css', '../claims/claims-workspace.component.css'],
})
export class DeliveryWorkspaceComponent {
  readonly auth = inject(AuthService);
  private readonly api = inject(DeliveryService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly loads = new Subject<{ mode: Mode; page: number; id?: string }>();
  private readonly stop = new Subject<void>();
  private key = '';
  private fingerprint = '';
  private version = '';
  readonly mode = signal<Mode>('list');
  readonly action = signal<Action | null>(null);
  readonly page = signal<DeliveryPage<Delivery> | null>(null);
  readonly eligible = signal<DeliveryPage<DeliverySource> | null>(null);
  readonly selected = signal<Delivery | null>(null);
  readonly source = signal<DeliverySource | null>(null);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly formError = signal('');
  readonly conflict = signal(false);
  readonly notice = signal('');
  readonly form = new FormGroup({
    pickup: new FormControl('', { nonNullable: true }),
    category: new FormControl<RecipientCategory>('Customer', { nonNullable: true, validators: Validators.required }),
    method: new FormControl<VerificationMethod>('InPerson', { nonNullable: true, validators: Validators.required }),
    reference: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(100), Validators.pattern(controlled)] }),
    verified: new FormControl('', { nonNullable: true, validators: Validators.required }),
    odometer: new FormControl<number | null>(null, [Validators.required, Validators.min(0), Validators.max(2147483647)]),
    unit: new FormControl<OdometerUnit>('Km', { nonNullable: true }),
    condition: new FormControl('', { nonNullable: true, validators: nonblank(500) }),
    items: new FormControl('', { nonNullable: true }),
    reason: new FormControl('', { nonNullable: true, validators: nonblank(500) }),
  });

  constructor() {
    this.loads.pipe(switchMap(({ mode, page, id }) => {
      this.loading.set(true); this.error.set('');
      const request: Observable<unknown> = mode === 'eligible' ? this.api.eligible(page) : mode === 'detail' ? this.api.get(id!) : this.api.list(page);
      return request.pipe(
        catchError(e => { this.error.set(deliveryError(e)); return EMPTY; }),
        finalize(() => this.loading.set(false)),
        map(value => ({ mode, value })),
      );
    }), takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy)).subscribe(({ mode, value }) => {
      if (mode === 'list') this.page.set(value as DeliveryPage<Delivery>);
      if (mode === 'eligible') this.eligible.set(value as DeliveryPage<DeliverySource>);
      if (mode === 'detail') this.selected.set(value as Delivery);
    });
    this.route.queryParamMap.pipe(takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy)).subscribe(params => {
      this.clear();
      const id = params.get('deliveryId');
      if (id && !guid.test(id)) { this.error.set('Delivery not found.'); return; }
      this.load(id ? 'detail' : 'list', 1, id ?? undefined);
    });
    this.auth.workspaceChanged.pipe(takeUntilDestroyed(this.destroy)).subscribe(() => this.clear());
  }
  private clear() {
    this.stop.next(); this.busy.set(false); this.page.set(null); this.eligible.set(null);
    this.selected.set(null); this.action.set(null); this.mode.set('list'); this.resetForm(); this.error.set('');
  }
  private resetForm() {
    this.key = ''; this.fingerprint = ''; this.formError.set(''); this.conflict.set(false); this.source.set(null);
    this.form.reset({ pickup: '', category: 'Customer', method: 'InPerson', reference: '', verified: '',
      odometer: null, unit: 'Km', condition: '', items: '', reason: '' });
  }
  private load(mode: Mode, page = 1, id?: string) {
    this.mode.set(mode); this.loads.next({ mode, page, id });
  }
  list() {
    if (this.busy()) return;
    this.resetForm(); this.action.set(null); this.selected.set(null); this.notice.set('');
    if (this.route.snapshot.queryParamMap.has('deliveryId')) void this.router.navigate(['/vehicle-deliveries']);
    else { this.page.set(null); this.load('list'); }
  }
  browse() {
    if (!this.busy() && this.auth.can('vehicle-delivery.read')) {
      this.resetForm(); this.action.set(null); this.eligible.set(null); this.selected.set(null); this.load('eligible');
    }
  }
  open(id: string) { if (!this.busy()) void this.router.navigate(['/vehicle-deliveries'], { queryParams: { deliveryId: id } }); }
  paginate(page: number) { if (page > 0 && !this.busy()) this.load(this.mode(), page); }
  refresh() {
    if (this.busy()) return;
    if (this.action() && !window.confirm('Discard entered details and reload the current sources?')) return;
    const mode = this.mode(), id = this.selected()?.id ?? this.route.snapshot.queryParamMap.get('deliveryId') ?? undefined;
    this.resetForm(); this.action.set(null);
    if (mode === 'detail' && id) { this.selected.set(null); this.load('detail', 1, id); }
    else if (mode === 'eligible') { const p = this.eligible()?.pageNumber ?? 1; this.eligible.set(null); this.load('eligible', p); }
    else { const p = this.page()?.pageNumber ?? 1; this.page.set(null); this.load('list', p); }
  }
  allowed(action: Action) {
    const d = this.selected();
    return this.auth.can('vehicle-delivery.' + action) &&
      (action === 'prepare' ? this.mode() === 'eligible' : d?.state === 'Ready' && this.mode() === 'detail');
  }
  start(action: Action, source?: DeliverySource) {
    if (this.busy() || !this.allowed(action) || (action === 'prepare' && !source)) return;
    this.resetForm(); this.source.set(source ?? null); this.action.set(action);
    this.version = this.selected()?.version ?? ''; this.notice.set('');
  }
  dismiss() { if (!this.busy()) { this.resetForm(); this.action.set(null); } }
  submit() {
    const action = this.action(), d = this.selected(), source = this.source();
    if (!action || this.busy() || this.conflict() || !this.allowed(action)) return;
    this.form.markAllAsTouched();
    const f = this.form.getRawValue();
    const items = f.items.split('\n').map(x => x.trim()).filter(Boolean);
    const verified = new Date(f.verified), pickup = f.pickup ? new Date(f.pickup) : null;
    let body: Handover | null = null, pickupUtc: string | null = null;
    if (action === 'prepare') {
      if (!source || (pickup && !Number.isFinite(pickup.getTime()))) { this.formError.set('Select an eligible order and a valid pickup time.'); return; }
      pickupUtc = pickup?.toISOString() ?? null;
    } else if (action === 'complete') {
      if (this.form.controls.reference.invalid || this.form.controls.condition.invalid ||
          !['Customer', 'Representative'].includes(f.category) || !['InPerson', 'Phone', 'Written'].includes(f.method) ||
          !['Km', 'Mi'].includes(f.unit) || !Number.isFinite(verified.getTime()) || verified.getTime() > Date.now() ||
          f.odometer === null || !Number.isInteger(f.odometer) || f.odometer < 0 || f.odometer > 2147483647 ||
          items.length > 20 || items.some(x => x.length > 100 || /[\u0000-\u001f]/.test(x)) ||
          /[\u0000-\u001f]/.test(f.condition)) { this.formError.set('Check all required handover fields, verification time, reference and item limits.'); return; }
      body = { category: f.category, method: f.method, reference: f.reference, verifiedAtUtc: verified.toISOString(),
        odometer: f.odometer, unit: f.unit, condition: f.condition.trim(), items };
    } else if (this.form.controls.reason.invalid || /[\u0000-\u001f]/.test(f.reason)) {
      this.formError.set('Enter a cancellation reason of up to 500 characters.'); return;
    }
    const fingerprint = JSON.stringify([action, source, d?.id, this.version, pickupUtc, body, f.reason.trim()]);
    if (fingerprint !== this.fingerprint) { this.key = crypto.randomUUID(); this.fingerprint = fingerprint; }
    const request = action === 'prepare' ? this.api.prepare(source!.orderId, source!.version, pickupUtc, this.key)
      : action === 'complete' ? this.api.complete(d!.id, this.version, body!, this.key)
      : this.api.cancel(d!.id, this.version, f.reason.trim(), this.key);
    this.busy.set(true); this.formError.set('');
    request.pipe(takeUntil(this.stop), takeUntilDestroyed(this.destroy), finalize(() => this.busy.set(false))).subscribe({
      next: result => {
        this.selected.set(result); this.resetForm(); this.action.set(null);
        this.notice.set(action === 'prepare' ? 'Delivery prepared.' : action === 'complete' ? 'Handover completed.' : 'Delivery cancelled.');
        if (action === 'prepare') void this.router.navigate(['/vehicle-deliveries'], { queryParams: { deliveryId: result.id } });
      },
      error: e => { this.formError.set(deliveryError(e)); if (e instanceof HttpErrorResponse && e.status === 409) this.conflict.set(true); },
    });
  }
}

export function deliveryError(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 0) return 'Network unavailable. Retry the same submission or reload to check its outcome.';
    if (error.status === 400) return 'Check the entered values. The server could not validate this request.';
    if (error.status === 401 || error.status === 403) return 'Your account cannot perform this delivery action.';
    if (error.status === 404) return 'This delivery or source is unavailable.';
    if (error.status === 409) return 'The delivery or its source changed or is no longer eligible. Reload and review before continuing.';
  }
  return 'Vehicle Delivery is unavailable. Retry the same submission or reload to check its outcome.';
}