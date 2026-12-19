import { DatePipe, DecimalPipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { EMPTY, Observable, Subject, catchError, finalize, map, switchMap, takeUntil } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { Claim, ClaimIntake, ClaimPage, DisclosureConsent, EligibleOrder } from './claim.models';
import { ClaimService } from './claim.service';

type Mode = 'view' | 'create' | 'draft' | 'submit' | 'amend' | 'review' | 'approve' | 'reject' | 'close';
const reference = [Validators.required, Validators.maxLength(100), Validators.pattern(/^[A-Za-z0-9_.-]+$/),
  (control: import('@angular/forms').AbstractControl) => ['.', '..'].includes(control.value) ? { reference: true } : null];
const uuid = /^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i;

@Component({
  selector: 'app-claims-workspace',
  imports: [ReactiveFormsModule, DatePipe, DecimalPipe],
  templateUrl: './claims-workspace.component.html',
  styleUrls: ['../customers/customers.component.css', './claims-workspace.component.css'],
})
export class ClaimsWorkspaceComponent {
  readonly auth = inject(AuthService);
  private readonly api = inject(ClaimService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly destroy = inject(DestroyRef);
  private readonly loads = new Subject<{ id: string; page: number; eligible: boolean }>();
  private readonly stopWrite = new Subject<void>();
  private key = '';
  private fingerprint = '';
  private editVersion = '';
  readonly page = signal<ClaimPage | null>(null);
  readonly selected = signal<Claim | null>(null);
  readonly orders = signal<EligibleOrder[]>([]);
  readonly approved = signal<EligibleOrder | null>(null);
  readonly eligiblePage = signal(1);
  readonly order = signal<EligibleOrder | null>(null);
  readonly mode = signal<Mode>('view');
  readonly loading = signal(true);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly formError = signal('');
  readonly notice = signal('');
  readonly intake = new FormGroup({
    revisionId: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(uuid)] }),
    summary: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(500), Validators.pattern(/.*\S.*/s)] }),
    incidentDate: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
    insurer: new FormControl('', { nonNullable: true, validators: reference }),
  });
  readonly consent = new FormGroup({
    revisionId: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(uuid)] }),
    method: new FormControl<DisclosureConsent['method']>('InPerson', { nonNullable: true }),
    verifiedAt: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
    reference: new FormControl('', { nonNullable: true, validators: reference }),
    verified: new FormControl(false, { nonNullable: true, validators: [Validators.requiredTrue] }),
  });
  readonly decision = new FormGroup({
    reference: new FormControl('', { nonNullable: true, validators: reference }),
    reason: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(500)] }),
  });
  readonly today = new Date().toISOString().slice(0, 10);

  constructor() {
    this.loads.pipe(switchMap(({ id, page, eligible }) => {
      this.loading.set(true); this.error.set('');
      const request: Observable<unknown> = eligible ? this.api.eligible(page) : id ? this.api.get(id) : this.api.list(page);
      return request.pipe(catchError(e => { this.error.set(claimError(e)); return EMPTY; }),
        finalize(() => this.loading.set(false)), // switchMap cancels obsolete requests
        map(value => ({ value, id, page, eligible })));
    }), takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy)).subscribe(({ value, id, page, eligible }) => {
      if (eligible) { this.orders.set(value as EligibleOrder[]); this.eligiblePage.set(page); }
      else if (id) this.selected.set(value as Claim);
      else this.page.set(value as ClaimPage);
    });
    this.route.queryParamMap.pipe(takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy)).subscribe(params => {
      this.stopWrite.next(); this.busy.set(false); this.reset(); this.selected.set(null); this.page.set(null);
      this.orders.set([]); this.order.set(null); this.approved.set(null); this.mode.set('view'); this.notice.set('');
      const id = params.get('claimId') ?? '';
      this.loads.next({ id: uuid.test(id) ? id : '', page: 1, eligible: false });
    });
    this.auth.workspaceChanged.pipe(takeUntilDestroyed(this.destroy)).subscribe(() => {
      this.stopWrite.next(); this.selected.set(null); this.page.set(null); this.orders.set([]); this.order.set(null); this.approved.set(null);
      this.reset(); this.mode.set('view'); this.busy.set(false);
    });
  }
  private reset() {
    this.key = ''; this.fingerprint = ''; this.formError.set(''); this.error.set('');
    this.intake.reset(); this.consent.reset({ revisionId: '', method: 'InPerson', verifiedAt: '', reference: '', verified: false });
    this.decision.reset();
  }
  open(id: string) { void this.router.navigate(['/claims'], { queryParams: { claimId: id } }); }
  all() { void this.router.navigate(['/claims']); }
  listPage(page: number) { if (page > 0) this.loads.next({ id: '', page, eligible: false }); }
  refresh() {
    if (this.busy() || (this.mode() !== 'view' && !window.confirm('Discard this form and refresh?'))) return;
    const id = this.selected()?.id ?? this.route.snapshot.queryParamMap.get('claimId') ?? '';
    this.reset(); this.mode.set('view'); this.loads.next({ id, page: this.page()?.pageNumber ?? 1, eligible: false });
  }
  allowed(mode: Mode): boolean {
    const c = this.selected(), s = c?.status;
    switch (mode) {
      case 'create': return this.auth.can('claims.create');
      case 'draft': return s === 'Draft' && this.auth.can('claims.write');
      case 'submit': return s === 'Draft' && this.auth.can('claims.submit');
      case 'amend': return !!s && ['Submitted', 'UnderReview', 'Approved', 'Rejected'].includes(s) && this.auth.can('claims.amend');
      case 'review': return s === 'Submitted' && this.auth.can('claims.review') && c?.submittedById !== this.auth.employee()?.userId;
      case 'approve': case 'reject': return s === 'UnderReview' && this.auth.can('claims.decide');
      case 'close': return (s === 'Approved' || s === 'Rejected') && this.auth.can('claims.close');
      default: return true;
    }
  }
  start(mode: Mode) {
    if (this.busy() || !this.allowed(mode)) return;
    this.reset(); this.mode.set(mode); this.notice.set(''); this.editVersion = this.selected()?.version ?? '';
    const c = this.selected();
    if (mode === 'create') { this.order.set(null); this.eligiblePage.set(1); this.loads.next({ id: '', page: 1, eligible: true }); }
    if (mode === 'draft' && c) this.intake.reset({ revisionId: c.revisionId, summary: c.summary, incidentDate: c.incidentDate, insurer: c.insurer });
    if (mode === 'submit' && c) this.consent.controls.revisionId.setValue(c.revisionId);
    if ((mode === 'amend' || mode === 'draft') && c) {
      this.approved.set(null); this.loading.set(true);
      this.api.approvedRevision(c.id).pipe(takeUntil(this.stopWrite), takeUntil(this.auth.workspaceChanged),
        takeUntilDestroyed(this.destroy), finalize(() => this.loading.set(false))).subscribe({
        next: order => { this.approved.set(order); this.consent.controls.revisionId.setValue(order.revisionId); if (mode === 'draft') this.intake.controls.revisionId.setValue(order.revisionId); },
        error: e => this.formError.set(claimError(e)),
      });
    }
  }
  retryLoad() {
    if (this.mode() === 'create') this.eligibleNext(this.eligiblePage());
    else this.refresh();
  }
  eligibleNext(page: number) { if (page > 0) this.loads.next({ id: '', page, eligible: true }); }
  choose(order: EligibleOrder) { this.order.set(order); this.intake.controls.revisionId.setValue(order.revisionId); }
  cancel() {
    if (this.busy()) return;
    this.stopWrite.next(); this.reset(); this.mode.set('view'); this.order.set(null); this.approved.set(null);
    const c = this.selected();
    if (!c) this.listPage(this.page()?.pageNumber ?? 1);
  }
  private requestKey(value: unknown) {
    const fingerprint = JSON.stringify(value);
    if (fingerprint !== this.fingerprint) { this.fingerprint = fingerprint; this.key = crypto.randomUUID(); }
    return this.key;
  }
  save() {
    if (this.busy()) return;
    const mode = this.mode(), c = this.selected(); this.formError.set('');
    if (mode === 'create' || mode === 'draft') {
      if (mode === 'draft' && !this.approved()) { this.formError.set('Load the current approved revision before saving.'); return; }
      this.intake.markAllAsTouched();
      const v: ClaimIntake = this.intake.getRawValue();
      if (this.intake.invalid || v.incidentDate > this.today || (mode === 'create' && !this.order())) {
        this.formError.set('Select an eligible order and complete the required intake fields.'); return;
      }
      const intake = { ...v, summary: v.summary.trim() };
      if (mode === 'create' && this.order()) {
        const id = this.order()!.repairOrderId;
        this.send(this.api.create(id, intake, this.requestKey([id, intake])), true);
      } else if (c) this.send(this.api.draft(c.id, this.editVersion, intake));
      return;
    }
    if (!c) return;
    if (mode === 'submit' || mode === 'amend') {
      if (mode === 'amend' && (!this.approved() || this.approved()!.revisionId !== this.consent.controls.revisionId.value)) { this.formError.set('Load the current approved revision before submitting.'); return; }
      this.consent.markAllAsTouched();
      const v = this.consent.getRawValue(), time = new Date(v.verifiedAt);
      if (this.consent.invalid || !Number.isFinite(time.getTime()) || time.getTime() > Date.now()) {
        this.formError.set('Enter the independently verified consent details and confirm verification.'); return;
      }
      const consent: DisclosureConsent = { recipient: c.insurer, scope: 'Estimate', revisionId: v.revisionId,
        method: v.method, verifiedAtUtc: time.toISOString(), reference: v.reference };
      if (mode === 'submit') this.send(this.api.submit(c.id, this.editVersion, v.revisionId, consent));
      else this.send(this.api.amend(c.id, this.editVersion, v.revisionId, consent,
        this.requestKey([c.id, this.editVersion, v.revisionId, consent])));
    } else if (mode === 'review') this.send(this.api.review(c.id, this.editVersion));
    else if (mode === 'approve' || mode === 'reject' || mode === 'close') {
      const v = this.decision.getRawValue();
      this.decision.markAllAsTouched();
      if ((mode !== 'close' && this.decision.controls.reference.invalid) ||
          ((mode === 'reject' || mode === 'close') && !v.reason.trim())) {
        this.formError.set('Provide a controlled reference for decisions and a reason for rejection or closure.'); return;
      }
      const submission = c.submissions.at(-1);
      if (mode === 'close') this.send(this.api.close(c.id, this.editVersion, v.reason.trim()));
      else if (submission) this.send(this.api.decide(c.id, this.editVersion, submission.id,
        mode === 'approve' ? 'Approved' : 'Rejected', v.reference, mode === 'reject' ? v.reason.trim() : undefined));
    }
  }
  private send(request: Observable<Claim>, created = false) {
    this.busy.set(true);
    request.pipe(takeUntil(this.stopWrite), takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy),
      finalize(() => this.busy.set(false))).subscribe({
      next: c => {
        this.reset(); this.mode.set('view'); this.selected.set(c); this.notice.set(c.claimNumber + ' saved.');
        if (created) this.open(c.id);
      },
      error: e => this.formError.set(claimError(e)),
    });
  }
}

// Keep the request metadata alongside the response without changing the HTTP contract.

export function claimError(error: unknown): string {
  const e = error instanceof HttpErrorResponse ? error : null;
  if (!e || e.status === 0) return 'Connection unavailable. Your entries are retained. Retry the same submission or refresh to check its state.';
  if (e.status === 401) return 'Your session has ended. Sign in again.';
  if (e.status === 403) return 'You do not have permission for this action.';
  if (e.status === 404) return 'This claim or linked record is no longer available in this workspace.';
  if (e.status === 409) return 'The claim changed or this action conflicts with its current state. Refresh to review before retrying.';
  if (e.status === 400) {
    const errors = e.error?.errors;
    const messages = errors && typeof errors === 'object' ? Object.values(errors).flat().filter((v): v is string => typeof v === 'string') : [];
    return messages.length ? messages.join(' ') : 'Check the entered values and try again.';
  }
  return 'Claims are temporarily unavailable. Your entries are retained; try again.';
}
