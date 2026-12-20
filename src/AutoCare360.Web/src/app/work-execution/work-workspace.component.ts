import { DatePipe } from '@angular/common';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Observable, expand, reduce, EMPTY, Subject, catchError, finalize, forkJoin, switchMap, takeUntil } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { Authorization, TechnicianPage, WorkAction, WorkBody, WorkDetail, WorkPage, WorkService } from './work.service';

interface Estimate { id: string; repairOrderId: string; status: string; currentRevision: { id: string; sequence: number } }
interface Order { id: string; orderNumber: string }
interface Reservation { id: string; orderId: string; quantity: number; released: boolean }
@Component({
  selector: 'app-work-workspace', imports: [ReactiveFormsModule, DatePipe],
  templateUrl: './work-workspace.component.html',
  styleUrls: ['../customers/customers.component.css', './work-workspace.component.css'],
})
export class WorkWorkspaceComponent {
  readonly auth = inject(AuthService);
  private api = inject(WorkService);
  private http = inject(HttpClient);
  private destroy = inject(DestroyRef);
  private loads = new Subject<{ id: string; page: number }>();
  private stop = new Subject<void>();
  private lookup = new Subject<{ search: string; page: number }>();
  private retryKey = '';
  private fingerprint = '';
  readonly page = signal<WorkPage | null>(null);
  readonly detail = signal<WorkDetail | null>(null);
  readonly history = signal<Authorization[]>([]);
  readonly technicians = signal<TechnicianPage | null>(null);
  readonly estimates = signal<Estimate[]>([]);
  readonly orders = signal<Order[]>([]);
  readonly reservations = signal<Reservation[]>([]);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly action = signal<WorkAction | 'create' | null>(null);
  readonly search = new FormControl('', { nonNullable: true });
  readonly form = new FormGroup({
    technicianId: new FormControl('', { nonNullable: true }),
    revisionId: new FormControl('', { nonNullable: true }),
    reference: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(100), Validators.pattern(/^[A-Za-z0-9_.-]*$/)] }),
    method: new FormControl('Phone', { nonNullable: true }),
    verifiedAt: new FormControl('', { nonNullable: true }),
    reason: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(500)] }),
    text: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(500)] }),
    kind: new FormControl('note', { nonNullable: true }),
    taskId: new FormControl('', { nonNullable: true }),
    reservationId: new FormControl('', { nonNullable: true }),
    issueId: new FormControl('', { nonNullable: true }),
    originalId: new FormControl('', { nonNullable: true }),
    quantity: new FormControl<number | null>(null),
    estimateLineIndex: new FormControl<number | null>(null),
    partId: new FormControl('', { nonNullable: true }),
    orderId: new FormControl('', { nonNullable: true }),
  });
  constructor() {
    this.loads.pipe(switchMap(({id,page}) => {
      this.loading.set(true); this.error.set('');
      const request: Observable<WorkPage | {detail: WorkDetail; history: Authorization[]}> = id ? forkJoin({ detail: this.api.get(id), history: this.api.history(id) })
        : this.api.list(page);
      return request.pipe(
          catchError(e => { this.error.set(this.message(e)); return EMPTY; }),
          finalize(() => this.loading.set(false)));
    }), takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy)).subscribe(value => {
      if ('detail' in value) { this.detail.set(value.detail); this.history.set(value.history); }
      else this.page.set(value);
    });
    this.lookup.pipe(switchMap(({search,page}) => this.api.technicians(search,page).pipe(
      catchError(e => { this.error.set(this.message(e)); return EMPTY; }))),
      takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy)).subscribe(v => this.technicians.set(v));
    this.auth.workspaceChanged.pipe(takeUntilDestroyed(this.destroy)).subscribe(() => {
      this.stop.next(); this.detail.set(null); this.page.set(null); this.history.set([]); this.clearOptions();
      this.form.reset({method:"Phone",kind:"note"}); this.action.set(null); this.busy.set(false);
    });
    this.list();
  }
  can(p: string) { return this.auth.can('work-execution.' + p); }
  message(e: unknown) {
    if (!(e instanceof HttpErrorResponse)) return 'The operation could not be completed.';
    return ({400:'Check the entered values and try again.',401:'Sign in again.',403:'You do not have permission for this operation.',
      404:'The resource is unavailable or no longer assigned.',409:'Work or stock changed, or this action is no longer allowed. Refresh before retrying.',
      500:'The server could not complete the operation. Retry with the same form.'} as Record<number,string>)[e.status] ?? 'Connection failed. Retry with the same form.';
  }
  private pages<T>(url: string): Observable<T[]> {
    const get = (pageNumber: number) => this.http.get<{items:T[]; totalCount:number}>(url, {params:{pageNumber,pageSize:100}});
    return get(1).pipe(expand((page, index) => (index + 1) * 100 < page.totalCount ? get(index + 2) : EMPTY),
      reduce((items: T[], page) => items.concat(page.items), []),
      takeUntil(this.stop), takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy));
  }
  private clearOptions() { this.technicians.set(null); this.estimates.set([]); this.orders.set([]); this.reservations.set([]); }
  list(page = 1) { this.stop.next(); this.detail.set(null); this.history.set([]); this.action.set(null); this.loads.next({id:'',page}); }
  open(id: string) { this.stop.next(); this.action.set(null); this.loads.next({id,page:1}); }
  refresh() { const id = this.detail()?.execution.id; if (id) this.open(id); else this.list(this.page()?.pageNumber ?? 1); }
  begin(action: WorkAction | 'create') {
    this.stop.next(); this.search.setValue(''); this.clearOptions(); this.error.set(''); this.notice.set('');
    this.form.reset({method:'Phone',kind:'note'}); this.retryKey = ''; this.fingerprint = ''; this.action.set(action);
    if (action === 'assign') this.findTech();
    if (action === 'authorize') {
      this.pages<Estimate>('/api/v1/estimates').pipe(takeUntil(this.stop),
        takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy)).subscribe({
        next: v => this.estimates.set(v.filter(e => e.repairOrderId === this.detail()?.execution.orderId && e.status === 'Approved')),
        error: e => this.error.set(this.message(e)) });
    }
    if (action === 'create' && this.auth.can('repair-orders.read')) {
      this.pages<Order>('/api/v1/repair-orders').pipe(takeUntil(this.stop),takeUntil(this.auth.workspaceChanged),takeUntilDestroyed(this.destroy))
        .subscribe({next:v => this.orders.set(v), error:e => this.error.set(this.message(e))});
    }
    if (['issue','return','release'].includes(action) && this.auth.can('inventory.reserve')) {
      this.pages<Reservation>('/api/v1/inventory/reservations')
        .pipe(takeUntil(this.stop),takeUntil(this.auth.workspaceChanged),takeUntilDestroyed(this.destroy))
        .subscribe({next:v => this.reservations.set(v.filter(r => r.orderId === this.detail()?.execution.orderId)),
          error:e => this.error.set(this.message(e))});
    }
  }
  findTech(page = 1) { this.lookup.next({search:this.search.value,page}); }
  closeForm() { if (!this.busy()) { this.stop.next(); this.action.set(null); this.error.set(''); } }
  submit() {
    const action = this.action(); if (!action || this.busy() || this.form.invalid) return;
    const f = this.form.getRawValue(), row = this.detail()?.execution;
    const required: Record<string, boolean> = {
      create: !!f.orderId, assign: !!f.technicianId && !!f.reason.trim(),
      authorize: !!f.revisionId && !!f.reference && !!f.verifiedAt,
      revoke: !!f.reason.trim(), pause: !!f.reason.trim(), correct: !!f.originalId && !!f.reason.trim(),
      'request-correction': !!f.originalId && !!f.reason.trim(), cancel: !!f.reason.trim(), close: !!f.reason.trim(),
      'inspect-reject': !!f.reason.trim(), task: !!f.text.trim() && f.estimateLineIndex !== null,
      'complete-task': !!f.taskId, record: !!f.text.trim() && (!['labor','odometer'].includes(f.kind) || f.quantity !== null),
      issue: !!f.taskId && !!f.reservationId && !!f.quantity && f.quantity > 0,
      return: !!f.issueId && !!f.reservationId && !!f.quantity && f.quantity > 0,
      release: !!f.reservationId && !!f.quantity && f.quantity > 0,
    };
    if (required[action] === false || (action !== 'create' && !row)) { this.error.set('Complete the required fields.'); return; }
    const body: WorkBody = {version:row?.version ?? ''};
    if (action === 'assign') Object.assign(body,{technicianId:f.technicianId,reason:f.reason});
    if (action === 'authorize') {
      const d = new Date(f.verifiedAt); if (isNaN(d.getTime())) { this.error.set('Enter a valid verification time.'); return; }
      Object.assign(body,{revisionId:f.revisionId,reference:f.reference,method:f.method,verifiedAtUtc:d.toISOString()});
    }
    if (['revoke','pause','correct','request-correction','cancel','close','inspect-reject'].includes(action)) body.reason = f.reason;
    if (['correct','request-correction'].includes(action)) body.originalId = f.originalId;
    if (action === 'task') { body.text = f.text; body.estimateLineIndex = f.estimateLineIndex!; if (f.partId) body.partId = f.partId; }
    if (action === 'record') { body.text = f.text; body.kind = f.kind; if (['labor','odometer'].includes(f.kind)) body.quantity = f.quantity!; }
    if (action === 'complete-task' || action === 'issue') body.taskId = f.taskId;
    if (['issue','return','release'].includes(action)) { body.reservationId = f.reservationId; body.quantity = f.quantity!; }
    if (action === 'return') body.issueId = f.issueId;
    if (!['record','task','start','resume','complete-task','request-completion'].includes(action) &&
        !window.confirm('Confirm this work execution action?')) return;
    const fp = JSON.stringify([action,row?.id,f.orderId,body]);
    if (fp !== this.fingerprint) { this.fingerprint = fp; this.retryKey = crypto.randomUUID(); }
    this.busy.set(true); this.error.set('');
    const request = action === 'create' ? this.api.create(f.orderId,this.retryKey)
      : this.api.command(row!.id,action,body,this.retryKey);
    request.pipe(takeUntil(this.stop),takeUntilDestroyed(this.destroy),finalize(() => this.busy.set(false))).subscribe({
      next: v => { this.detail.set(v); this.action.set(null); this.notice.set('Action completed.'); this.loads.next({id:v.execution.id,page:1}); },
      error: e => this.error.set(this.message(e)),
    });
  }
}
