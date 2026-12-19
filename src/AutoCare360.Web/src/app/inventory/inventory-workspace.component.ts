import { DatePipe, DecimalPipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { EMPTY, Observable, Subject, catchError, finalize, switchMap, takeUntil } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { StockService } from './stock.service';
import { StockAdjustment, StockBalance, StockLocation, StockMovement, StockOrder, StockPage, StockPart, StockReservation, StockResult } from './stock.models';

type Tab = 'parts' | 'balances' | 'reservations' | 'adjustments' | 'movements';
type Action = 'part' | 'receipt' | 'reserve' | 'release' | 'adjust' | 'approve';
@Component({
  selector: 'app-inventory-workspace',
  imports: [ReactiveFormsModule, DatePipe, DecimalPipe],
  templateUrl: './inventory-workspace.component.html',
  styleUrls: ['../claims/claims-workspace.component.css', './inventory-workspace.component.css']
})
export class InventoryWorkspaceComponent {
  readonly auth = inject(AuthService);
  private readonly api = inject(StockService);
  private readonly destroy = inject(DestroyRef);
  private readonly stop = new Subject<void>();
  private readonly loads = new Subject<{ tab: Tab; page: number; search: string }>();
  readonly tab = signal<Tab>('parts');
  readonly page = signal(1);
  readonly total = signal(0);
  readonly parts = signal<StockPart[]>([]);
  readonly balances = signal<StockBalance[]>([]);
  readonly reservations = signal<StockReservation[]>([]);
  readonly adjustments = signal<StockAdjustment[]>([]);
  readonly movements = signal<StockMovement[]>([]);
  readonly location = signal<StockLocation | null>(null);
  readonly orders = signal<StockOrder[]>([]);
  readonly orderPage = signal(1);
  readonly partPage = signal(1);
  readonly partChoices = signal<StockPart[]>([]);
  private readonly partLoads = new Subject<number>();
  private readonly orderLoads = new Subject<number>();
  readonly mode = signal<Action | null>(null);
  readonly target = signal<StockBalance | StockReservation | StockAdjustment | null>(null);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly formError = signal('');
  readonly notice = signal('');
  readonly search = new FormControl('', { nonNullable: true, validators: [Validators.maxLength(200)] });
  private appliedSearch = '';
  private fingerprint = '';
  private key = '';
  readonly form = new FormGroup({
    sku: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(64)] }),
    description: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(200)] }),
    unit: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(32)] }),
    partId: new FormControl('', { nonNullable: true }),
    balanceId: new FormControl('', { nonNullable: true }),
    orderId: new FormControl('', { nonNullable: true }),
    quantity: new FormControl<number | null>(null),
    reference: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(100)] }),
    reason: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(500)] }),
    damaged: new FormControl(false, { nonNullable: true }),
  });
  constructor() {
    this.loads.pipe(switchMap(({tab, page, search}) => {
      this.loading.set(true); this.error.set('');
      const request: Observable<StockPage<unknown>> = tab === 'parts' ? this.api.parts(page, search) :
        tab === 'balances' ? this.api.balances(page) : tab === 'reservations' ? this.api.reservations(page) :
        tab === 'adjustments' ? this.api.adjustments(page) : this.api.movements(page);
      return request.pipe(catchError(e => { this.error.set(stockError(e)); return EMPTY; }), finalize(() => this.loading.set(false)));
    }), takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy)).subscribe(result => {
      this.page.set(result.pageNumber); this.total.set(result.totalCount);
      switch (this.tab()) {
        case 'parts': this.parts.set(result.items as StockPart[]); break;
        case 'balances': this.balances.set(result.items as StockBalance[]); break;
        case 'reservations': this.reservations.set(result.items as StockReservation[]); break;
        case 'adjustments': this.adjustments.set(result.items as StockAdjustment[]); break;
        case 'movements': this.movements.set(result.items as StockMovement[]); break;
      }
    });
    this.partLoads.pipe(switchMap(page => this.api.parts(page).pipe(catchError(e => { this.formError.set(stockError(e)); return EMPTY; }))),
      takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy)).subscribe(p => { this.partChoices.set(p.items); this.partPage.set(p.pageNumber); });
    this.orderLoads.pipe(switchMap(page => this.api.orders(page).pipe(catchError(e => { this.formError.set(stockError(e)); return EMPTY; }))),
      takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy)).subscribe(p => { this.orders.set(p.items); this.orderPage.set(p.pageNumber); });
    this.load(1);
    this.api.location().pipe(takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy)).subscribe({
      next: l => this.location.set(l), error: e => { if (!(e instanceof HttpErrorResponse && e.status === 404)) this.error.set(stockError(e)); }
    });
    this.auth.workspaceChanged.pipe(takeUntilDestroyed(this.destroy)).subscribe(() => {
      this.stop.next(); this.parts.set([]); this.balances.set([]); this.reservations.set([]); this.adjustments.set([]);
      this.movements.set([]); this.orders.set([]); this.partChoices.set([]); this.location.set(null); this.reset(); this.busy.set(false);
    });
  }
  can(permission: string) { return this.auth.can('inventory.' + permission); }
  select(tab: Tab) {
    if (this.busy() || (['adjustments','movements'].includes(tab) && !this.can('history')) ||
      (tab === 'reservations' && !this.can('reserve'))) return;
    this.stop.next(); this.reset(); this.tab.set(tab); this.load(1);
  }
  load(page: number) { if (page > 0) this.loads.next({ tab: this.tab(), page, search: this.appliedSearch }); }
  applySearch() { if (this.search.invalid) return; this.appliedSearch = this.search.value.trim(); this.load(1); }
  private reset() { this.mode.set(null); this.target.set(null); this.form.reset(); this.formError.set(''); this.fingerprint = ''; this.key = ''; this.orders.set([]); this.partChoices.set([]); }
  start(mode: Action, target: StockBalance | StockReservation | StockAdjustment | null = null) {
    const permission: Record<Action,string> = { part:'catalog', receipt:'receive', reserve:'reserve', release:'reserve', adjust:'adjust', approve:'adjust-approve' };
    if (this.busy() || !this.can(permission[mode]) || (mode === 'approve' && (target as StockAdjustment)?.requestedBy === this.auth.employee()?.userId)) return;
    this.stop.next(); this.reset(); this.mode.set(mode); this.target.set(target); this.notice.set('');
    if (mode === 'receipt') this.loadParts();
    if (mode === 'reserve') this.loadOrders(1);
    if (mode === 'adjust' && target) this.form.controls.balanceId.setValue(target.id);
  }
  loadParts(page = 1) { if (page > 0) this.partLoads.next(page); }
  loadOrders(page: number) { if (page > 0) this.orderLoads.next(page); }
  clearSearch() { this.search.setValue(""); this.appliedSearch = ""; this.load(1); }
  refresh() {
    if (this.busy()) return;
    this.stop.next(); this.reset(); this.load(this.page());
    this.api.location().pipe(takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy)).subscribe({
      next: l => this.location.set(l), error: e => { if (e instanceof HttpErrorResponse && e.status === 404) this.location.set(null); else this.error.set(stockError(e)); }
    });
  }
  cancel() { if (!this.busy()) { this.stop.next(); this.reset(); } }
  save() {
    if (this.busy()) return;
    this.formError.set('');
    const mode = this.mode(), loc = this.location(), target = this.target(), v = this.form.getRawValue();
    const quantity = v.quantity;
    if (!mode || (!loc && mode !== 'part')) { this.formError.set('The default stock location is unavailable.'); return; }
    const validQty = quantity !== null && Number.isFinite(quantity) && quantity !== 0 && Math.abs(quantity) <= 1e9 && Math.abs(Math.round(quantity * 10000) - quantity * 10000) < 0.001;
    let request: (key: string) => Observable<StockResult>;
    if (mode === 'part' && v.sku.trim() && v.sku.length <= 64 && /^[A-Za-z0-9_.-]+$/.test(v.sku.trim()) && v.description.trim() && v.unit.trim())
      request = key => this.api.part({sku:v.sku.trim(),description:v.description.trim(),unit:v.unit.trim()},key);
    else if (mode === 'receipt' && v.partId && validQty && quantity! > 0 && v.reference.trim() && v.reference.length <= 100)
      request = key => this.api.receipt({partId:v.partId,locationId:loc!.id,quantity:quantity!,reference:v.reference.trim()},key);
    else if (mode === 'reserve' && target && 'available' in target && v.orderId && validQty && quantity! > 0)
      request = key => this.api.reserve(target.id,{orderId:v.orderId,locationId:loc!.id,quantity:quantity!,version:target.version},key);
    else if (mode === 'release' && target && 'released' in target)
      request = key => this.api.release(target.id,{locationId:loc!.id,version:target.version},key);
    else if (mode === 'adjust' && target && 'available' in target && validQty && v.reason.trim() && v.reason.length <= 500)
      request = key => this.api.adjust(target.id,{locationId:loc!.id,quantity:quantity!,damaged:v.damaged,reason:v.reason.trim(),version:target.version},key);
    else if (mode === 'approve' && target && 'requestedBy' in target && target.requestedBy !== this.auth.employee()?.userId)
      request = key => this.api.approve(target.id,{locationId:loc!.id,version:target.version},key);
    else { this.formError.set('Complete the required fields and enter a valid quantity where needed.'); return; }
    const fingerprint = JSON.stringify([mode, target?.id, loc?.id, v]);
    if (fingerprint !== this.fingerprint) { this.fingerprint = fingerprint; this.key = crypto.randomUUID(); }
    this.busy.set(true);
    request(this.key).pipe(takeUntil(this.stop), takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy),
      finalize(() => this.busy.set(false))).subscribe({
      next: result => {
        if (result.location) this.location.set(result.location);
        this.reset(); this.notice.set('Inventory change saved.'); this.load(this.page());
      },
      error: e => this.formError.set(stockError(e))
    });
  }
}
export function stockError(error: unknown): string {
  const e = error instanceof HttpErrorResponse ? error : null;
  if (!e || e.status === 0) return 'Connection unavailable. Your entries are retained. Retry or refresh to check the result.';
  if (e.status === 401) return 'Your session ended. Sign in again.';
  if (e.status === 403) return 'You do not have permission for this inventory action.';
  if (e.status === 404) return 'This stock resource is no longer available in your workspace.';
  if (e.status === 409) return 'Stock changed or this action conflicts. Refresh to review the current balance before retrying.';
  if (e.status === 400) {
    const errors = e.error?.errors;
    const messages = errors && typeof errors === 'object' ? Object.values(errors).flat().filter((v): v is string => typeof v === 'string') : [];
    return messages.length ? messages.join(' ') : 'Check the entered values.';
  }
  return 'Inventory is temporarily unavailable. Your entries are retained.';
}
