import { DatePipe, DecimalPipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormArray, FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { EMPTY, catchError, expand, finalize, map, of, Subject, switchMap, takeUntil, toArray } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { Estimate, EstimateDraft, EstimatePage, EstimateRevision, LineType, ConsentEvidence } from './estimate.models';
import { EstimateService } from './estimate.service';

function lineForm(line?: EstimateDraft['lines'][number]) {
  return new FormGroup({
    type: new FormControl<LineType>(line?.type ?? 'Labor', { nonNullable: true }),
    description: new FormControl(line?.description ?? '', { nonNullable: true, validators: [Validators.required, Validators.maxLength(200), Validators.pattern(/.*\S.*/)] }),
    quantity: new FormControl<number | null>(line?.quantity ?? 1, [Validators.required, Validators.min(0.0001), Validators.max(100000)]),
    unitRate: new FormControl<number | null>(line?.unitRate ?? null, [Validators.required, Validators.min(0), Validators.max(1000000)]),
    discountRate: new FormControl<number | null>(line?.discountRate ?? 0, [Validators.required, Validators.min(0), Validators.max(1)]),
  });
}
type LineForm = ReturnType<typeof lineForm>;
type Mode = 'view' | 'create' | 'draft' | 'revise' | 'approve' | 'decline';

@Component({
  selector: 'app-estimate-workspace',
  imports: [ReactiveFormsModule, RouterLink, DatePipe, DecimalPipe],
  templateUrl: './estimate-workspace.component.html',
  styleUrls: ['../customers/customers.component.css', './estimate-workspace.component.css'],
})
export class EstimateWorkspaceComponent {
  readonly auth = inject(AuthService);
  private readonly api = inject(EstimateService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly loads = new Subject<{ page: number; order: string; id: string }>();
  private readonly stopWrite = new Subject<void>();
  private key = '';
  private fingerprint = '';
  private editVersion = '';
  readonly orderId = signal('');
  readonly page = signal<EstimatePage | null>(null);
  readonly selected = signal<Estimate | null>(null);
  readonly revision = signal<EstimateRevision | null>(null);
  readonly loading = signal(true);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly formError = signal('');
  readonly notice = signal('');
  readonly mode = signal<Mode>('view');
  readonly lines = new FormArray<LineForm>([lineForm()]);
  readonly evidence = new FormGroup({
    reference: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(100), Validators.pattern(/^[a-zA-Z0-9_.-]+$/)] }),
    method: new FormControl<ConsentEvidence['method']>('InPerson', { nonNullable: true }),
    verifiedAt: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
    reason: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(500)] }),
  });

  constructor() {
    this.loads.pipe(switchMap(({ page, order, id }) => {
      this.loading.set(true); this.error.set('');
      if (id) return this.api.get(id).pipe(map(e => ({ page: null, selected: e })), catchError(e => this.loadFailure(e)));
      if (order) {
        // The list contract has no order filter. Scan pages without issuing parallel requests.
        return this.api.list(1, 100).pipe(
          expand(p => p.pageNumber < p.totalPages && !p.items.some(e => e.repairOrderId === order)
            ? this.api.list(p.pageNumber + 1, 100) : EMPTY),
          map(p => p.items.find(e => e.repairOrderId === order) ?? null),
          toArray(), map(found => ({ page: null, selected: found.find(e => e !== null) ?? null })),
          catchError(e => this.loadFailure(e)));
      }
      return this.api.list(page).pipe(map(p => ({ page: p, selected: null })), catchError(e => this.loadFailure(e)));
    }), takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy)).subscribe(result => {
      this.page.set(result.page); this.selected.set(result.selected); this.revision.set(result.selected?.currentRevision ?? null);
      this.loading.set(false);
    });
    this.route.queryParamMap.pipe(takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy)).subscribe(params => {
      this.stopWrite.next(); this.busy.set(false); this.mode.set('view'); this.formError.set(''); this.notice.set('');
      this.selected.set(null); this.revision.set(null); this.page.set(null); this.resetKey();
      const order = validId(params.get('orderId')) ? params.get('orderId')! : '';
      const id = validId(params.get('estimateId')) ? params.get('estimateId')! : '';
      this.orderId.set(order); this.loads.next({ page: 1, order, id });
    });
    this.auth.workspaceChanged.pipe(takeUntilDestroyed(this.destroy)).subscribe(() => {
      this.stopWrite.next(); this.selected.set(null); this.revision.set(null); this.page.set(null);
      this.lines.clear(); this.evidence.reset(); this.mode.set('view');
    });
  }

  private loadFailure(error: unknown) {
    this.error.set(estimateError(error)); return of({ page: null, selected: null });
  }
  navigate(id: string) {
    void this.router.navigate(['/estimates'], { queryParams: { ...(this.orderId() ? { orderId: this.orderId() } : {}), estimateId: id } });
  }
  all() { void this.router.navigate(['/estimates']); }
  backToOrder() {
    if (this.orderId()) void this.router.navigate(['/estimates'], { queryParams: { orderId: this.orderId() } });
    else this.all();
  }
  loadPage(page: number) { if (page > 0) this.loads.next({ page, order: '', id: '' }); }
  reload() {
    if (this.mode() !== 'view') {
      if (!window.confirm('Discard the current form and refresh the estimate?')) return;
      this.close();
    }
    this.loads.next({ page: this.page()?.pageNumber ?? 1, order: this.orderId(), id: this.route.snapshot.queryParamMap.get('estimateId') ?? '' });
  }
  selectRevision(id: string) {
    this.revision.set(this.selected()?.revisions.find(r => r.id === id) ?? null);
    this.mode.set('view'); this.formError.set(''); this.resetKey();
  }
  start(mode: Exclude<Mode, 'view'>) {
    const e = this.selected();
    if ((mode === 'create' && (!this.orderId() || e || !this.auth.can('estimates.draft'))) ||
        (mode === 'draft' && (!e || e.status !== 'Draft' || !this.auth.can('estimates.draft'))) ||
        (mode === 'revise' && (!e || e.status === 'Draft' || e.status === 'Cancelled' || !this.auth.can('estimates.draft'))) ||
        ((mode === 'approve' || mode === 'decline') && (!e || e.status !== 'Submitted' || !this.auth.can('estimates.decide')))) return;
    this.formError.set(''); this.notice.set(''); this.mode.set(mode); this.resetKey();
    if (e) { this.revision.set(e.currentRevision); this.editVersion = e.version; }
    if (mode === 'create' || mode === 'draft' || mode === 'revise') {
      this.lines.clear();
      const source = e?.currentRevision.pricing.lines ?? [];
      if (source.length) for (const line of source) this.lines.push(lineForm(line));
      else this.lines.push(lineForm());
    } else {
      this.evidence.reset({ reference: '', method: 'InPerson', verifiedAt: '', reason: '' });
      this.evidence.controls.reason.setValidators(mode === 'decline' ? [Validators.required, Validators.maxLength(500), Validators.pattern(/.*\S.*/)] : [Validators.maxLength(500)]);
      this.evidence.controls.reason.updateValueAndValidity();
    }
  }
  close() { if (!this.busy()) { this.mode.set('view'); this.formError.set(''); this.resetKey(); } }
  addLine() { if (this.lines.length < 100) this.lines.push(lineForm()); }
  removeLine(index: number) { if (this.lines.length > 1) this.lines.removeAt(index); }

  save() {
    if (this.busy()) return;
    const mode = this.mode(), e = this.selected();
    this.formError.set('');
    if (mode === 'view') return;
    if (mode === 'create' || mode === 'draft' || mode === 'revise') {
      this.lines.markAllAsTouched();
      if (this.lines.invalid || !this.lines.length) { this.formError.set('Complete each line with valid values.'); return; }
      const draft: EstimateDraft = { lines: this.lines.getRawValue().map(l => ({
        type: l.type, description: l.description.trim(), quantity: l.quantity!, unitRate: l.unitRate!, discountRate: l.discountRate!,
      })) };
      const key = this.requestKey(JSON.stringify([mode, this.orderId(), e?.id, this.editVersion, draft]));
      if (mode === 'create' && this.orderId()) this.send(this.api.create(this.orderId(), draft, key), true);
      else if (e && mode === 'draft') this.send(this.api.draft(e.id, this.editVersion, draft));
      else if (e && mode === 'revise') this.send(this.api.revise(e.id, this.editVersion, draft, key));
      return;
    }
    if (!e || (mode !== 'approve' && mode !== 'decline')) return;
    this.evidence.markAllAsTouched();
    const v = this.evidence.getRawValue(), date = new Date(v.verifiedAt);
    if (this.evidence.invalid || !v.verifiedAt || !Number.isFinite(date.getTime()) || date.getTime() > Date.now() ||
        (e.currentRevision.submittedAtUtc && date < new Date(e.currentRevision.submittedAtUtc))) {
      this.formError.set('Provide a valid controlled reference and verification time between submission and now. A decline also requires a reason.'); return;
    }
    this.send(this.api.decide(e.id, mode, this.editVersion, e.currentRevision.id,
      { reference: v.reference, method: v.method, verifiedAtUtc: date.toISOString() }, mode === 'decline' ? v.reason.trim() : undefined));
  }
  submit() {
    const e = this.selected();
    if (!e || this.busy() || e.status !== 'Draft' || !this.auth.can('estimates.submit')) return;
    this.formError.set(''); this.send(this.api.submit(e.id, e.version));
  }
  private send(request: import('rxjs').Observable<Estimate>, created = false) {
    this.busy.set(true);
    request.pipe(takeUntil(this.stopWrite), takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy),
      finalize(() => this.busy.set(false))).subscribe({
      next: e => {
        this.selected.set(e); this.revision.set(e.currentRevision); this.mode.set('view'); this.resetKey();
        this.evidence.reset(); this.notice.set('Estimate ' + e.estimateNumber + ' saved.');
        if (created) this.navigate(e.id);
      },
      error: e => this.formError.set(estimateError(e)),
    });
  }
  private requestKey(fingerprint: string) {
    if (fingerprint !== this.fingerprint) { this.fingerprint = fingerprint; this.key = crypto.randomUUID(); }
    return this.key;
  }
  private resetKey() { this.key = ''; this.fingerprint = ''; }
}

function validId(id: string | null): boolean { return !!id && /^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i.test(id); }
export function estimateError(error: unknown): string {
  const e = error instanceof HttpErrorResponse ? error : null;
  if (!e || e.status === 0) return 'Connection unavailable. Your changes are retained. Retry the same submission if needed.';
  if (e.status === 401) return 'Your session has ended. Sign in again.';
  if (e.status === 403) return 'You do not have permission for this action.';
  if (e.status === 404) return 'This estimate or repair order is no longer available in this workspace.';
  if (e.status === 409) return 'The estimate changed or this action conflicts with its current state. Refresh to review before retrying.';
  if (e.status === 503) return 'Tenant estimate pricing is not configured or is unavailable. Contact your administrator.';
  if (e.status === 400) {
    const errors = e.error?.errors;
    const messages = errors && typeof errors === 'object' ? Object.values(errors).flat().filter((v): v is string => typeof v === 'string') : [];
    return messages.length ? messages.join(' ') : 'Check the entered values and try again.';
  }
  return 'Estimates are temporarily unavailable. Your changes are retained; try again.';
}
