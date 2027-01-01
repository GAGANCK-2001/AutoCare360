import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { finalize, of, switchMap } from 'rxjs';
import { Claim, EligibleOrder } from '../claims/claim.models';
type Mode = 'create' | 'draft' | 'submit' | 'amend' | 'review' | 'decide' | 'close';
@Component({ selector: 'app-platform-claim-workflow', imports: [FormsModule], template: `
  @if (!claimId()) { <button type="button" [disabled]="locked()" (click)="open('create')">Create claim</button> }
  @else {
    @if (status() === 'Draft') { <button type="button" [disabled]="locked()" (click)="open('draft')">Edit claim draft</button><button type="button" [disabled]="locked()" (click)="open('submit')">Submit claim</button> }
    @if (status() === 'Submitted') { <button type="button" [disabled]="locked()" (click)="open('review')">Review claim</button> }
    @if (status() === 'UnderReview') { <button type="button" [disabled]="locked()" (click)="open('decide')">Record decision</button> }
    @if (status() !== 'Draft' && status() !== 'Closed') { <button type="button" [disabled]="locked()" (click)="open('amend')">Amend submission</button> }
    @if (status() === 'Approved' || status() === 'Rejected') { <button type="button" [disabled]="locked()" (click)="open('close')">Close claim</button> }
  }
  @if (loading()) { <p>Loading claim references…</p> }
  @if (mode(); as current) {
    <form (ngSubmit)="save()" #form="ngForm"><fieldset [disabled]="locked()"><legend>{{ current }} claim</legend>
      @if (current === 'create') {
        <label>Approved repair order <select name="order" required [(ngModel)]="orderId"><option value="">Select order</option>
          @for (order of orders(); track order.repairOrderId) { <option [value]="order.repairOrderId">{{ order.orderNumber }} — {{ order.amount }} {{ order.currency }}</option> }
        </select></label>
        <span>Page {{ orderPage() }}</span><button type="button" [disabled]="orderPage() <= 1" (click)="loadOrders(orderPage() - 1)">Previous orders</button><button type="button" [disabled]="orders().length < 10" (click)="loadOrders(orderPage() + 1)">Next orders</button>
      }
      @if (current === 'create' || current === 'draft') {
        <label>Incident summary <textarea name="summary" required maxlength="500" [(ngModel)]="summary"></textarea></label>
        <label>Incident date <input name="incident" type="date" required [(ngModel)]="incidentDate"></label>
        <label>Insurer reference <input name="insurer" required maxlength="100" pattern="[A-Za-z0-9._-]+" [(ngModel)]="insurer"></label>
      }
      @if (current === 'submit' || current === 'amend') {
        <p>Consent recipient: {{ insurer }}. Disclosure scope: Estimate. Revision: {{ approved()?.revisionId }}.</p>
        <label><input name="confirmed" type="checkbox" required [(ngModel)]="consentConfirmed"> Confirm verified consent for this recipient and revision</label>
        <label>Consent reference <input name="reference" required maxlength="100" pattern="[A-Za-z0-9._-]+" [(ngModel)]="reference"></label>
        <label>Method <select name="method" [(ngModel)]="method"><option>InPerson</option><option>Phone</option><option>Written</option></select></label>
        <label>Verified at (local time) <input name="verified" type="datetime-local" required [(ngModel)]="verified"></label>
      }
      @if (current === 'review') { <p>Confirm review of the current submission. Platform self-review is separately audited.</p> }
      @if (current === 'decide') {
        <label>Submission <select name="submission" required [(ngModel)]="submissionId"><option value="">Select submission</option>
          @for (submission of claim()?.submissions ?? []; track submission.id) { <option [value]="submission.id">{{ submission.sequence }} — {{ submission.amount }} {{ submission.currency }}</option> }
        </select></label>
        <label>Outcome <select name="outcome" [(ngModel)]="outcome"><option>Approved</option><option>Rejected</option></select></label>
        <label>Decision evidence reference <input name="evidence" required maxlength="100" pattern="[A-Za-z0-9._-]+" [(ngModel)]="reference"></label>
      }
      @if (current === 'close' || (current === 'decide' && outcome === 'Rejected')) { <label>Reason <textarea name="reason" required maxlength="500" [(ngModel)]="reason"></textarea></label> }
      <button type="submit" [disabled]="form.invalid">Confirm</button><button type="button" (click)="mode.set(null)">Cancel</button>
    </fieldset></form>
  }
  @if (error()) { <p role="alert">{{ error() }}</p> }
` })
export class PlatformClaimWorkflowComponent {
  private readonly http = inject(HttpClient); private readonly destroy = inject(DestroyRef);
  readonly claimId = input(''); readonly status = input(''); readonly disabled = input(false);
  readonly savingChanged = output<boolean>(); readonly completed = output<void>();
  readonly loading = signal(false); readonly saving = signal(false); readonly mode = signal<Mode | null>(null); readonly error = signal('');
  readonly orders = signal<EligibleOrder[]>([]); readonly orderPage = signal(1); readonly claim = signal<Claim | null>(null); readonly approved = signal<EligibleOrder | null>(null);
  orderId = ''; summary = ''; incidentDate = ''; insurer = ''; reference = ''; method = 'InPerson'; verified = ''; reason = ''; submissionId = ''; outcome = 'Approved'; consentConfirmed = false;
  private fingerprint = ''; private key = '';
  locked(): boolean { return this.disabled() || this.loading() || this.saving(); }
  loadOrders(page: number): void {
    if (this.locked()) return;
    this.orderId = ''; this.orders.set([]); this.loading.set(true); this.savingChanged.emit(true);
    this.http.get<EligibleOrder[]>('/api/v1/platform/workspace/claims/eligible-orders', { params: { pageNumber: page, pageSize: 10 } }).pipe(
      finalize(() => { this.loading.set(false); this.savingChanged.emit(false); }), takeUntilDestroyed(this.destroy)).subscribe({
      next: orders => { this.orders.set(orders); this.orderPage.set(page); }, error: () => this.error.set('Could not load approved repair orders.'),
    });
  }
  open(mode: Mode): void {
    if (this.locked()) return;
    this.mode.set(null); this.error.set(''); this.consentConfirmed = false; this.reference = ''; this.verified = ''; this.reason = ''; this.submissionId = '';
    if (mode === 'create') { this.mode.set(mode); this.loadOrders(1); return; }
    this.loading.set(true); this.savingChanged.emit(true);
    this.http.get<Claim>(`/api/v1/platform/workspace/claims/${encodeURIComponent(this.claimId())}`).pipe(
      switchMap(claim => { this.claim.set(claim); return mode === 'submit' || mode === 'amend'
        ? this.http.get<EligibleOrder>(`/api/v1/platform/workspace/claims/${encodeURIComponent(this.claimId())}/approved-revision`) : of(null); }),
      finalize(() => { this.loading.set(false); this.savingChanged.emit(false); }), takeUntilDestroyed(this.destroy)).subscribe({
      next: approved => { const claim = this.claim()!; this.summary = claim.summary; this.insurer = claim.insurer; this.incidentDate = claim.incidentDate; this.approved.set(approved); this.mode.set(mode); },
      error: () => this.error.set('Could not load the current claim or approved revision.'),
    });
  }
  save(): void {
    const mode = this.mode(); if (!mode || this.locked()) return;
    const claim = this.claim(); const approved = this.approved(); let body: object; let path: string; let put = false;
    const base = `/api/v1/platform/workspace/claims/${encodeURIComponent(this.claimId())}`;
    if (mode === 'create' || mode === 'draft') {
      const revisionId = mode === 'create' ? this.orders().find(order => order.repairOrderId === this.orderId)?.revisionId : claim?.revisionId;
      if (!revisionId || !this.summary.trim() || !this.incidentDate || !this.insurer.trim()) { this.error.set('Complete the claim intake.'); return; }
      const intake = { revisionId, summary: this.summary.trim(), incidentDate: this.incidentDate, insurer: this.insurer.trim() };
      body = mode === 'create' ? intake : { version: claim?.version, intake }; path = mode === 'create' ? `/api/v1/platform/workspace/repair-orders/${encodeURIComponent(this.orderId)}/claims` : base + '/draft'; put = mode === 'draft';
    } else if (mode === 'submit' || mode === 'amend') {
      const date = new Date(this.verified);
      if (!approved || !this.consentConfirmed || !this.reference.trim() || !Number.isFinite(date.getTime()) || date.getTime() > Date.now()) { this.error.set('Provide verified disclosure consent.'); return; }
      body = { version: claim?.version, revisionId: approved.revisionId, consent: { recipient: claim?.insurer, scope: 'Estimate', revisionId: approved.revisionId, method: this.method, reference: this.reference.trim(), verifiedAtUtc: date.toISOString() } };
      path = base + (mode === 'amend' ? '/submissions' : '/submit');
    } else if (mode === 'decide') {
      if (!claim?.submissions.some(s => s.id === this.submissionId) || !this.reference.trim() || (this.outcome === 'Rejected' && !this.reason.trim())) { this.error.set('Select a submission and provide decision evidence.'); return; }
      body = { version: claim.version, submissionId: this.submissionId, outcome: this.outcome, evidenceReference: this.reference.trim(), reason: this.reason.trim() || null }; path = base + '/decisions';
    } else {
      if (mode === 'close' && !this.reason.trim()) { this.error.set('Provide a closure reason.'); return; }
      body = { version: claim?.version, reason: this.reason.trim() || null }; path = base + '/' + mode;
    }
    const fingerprint = JSON.stringify([path, body]); if (fingerprint !== this.fingerprint) { this.fingerprint = fingerprint; this.key = crypto.randomUUID(); }
    const headers: Record<string, string> = mode === 'create' || mode === 'amend' ? { 'Idempotency-Key': this.key } : {};
    this.error.set(''); this.saving.set(true); this.savingChanged.emit(true);
    this.http.get<void>('/api/v1/auth/platform/csrf').pipe(switchMap(() => put ? this.http.put(path, body) : this.http.post(path, body, { headers })),
      finalize(() => { this.saving.set(false); this.savingChanged.emit(false); }), takeUntilDestroyed(this.destroy)).subscribe({
      next: () => { this.mode.set(null); this.fingerprint = ''; this.key = ''; this.completed.emit(); }, error: () => this.error.set('Could not confirm the claim action. Your input is retained; refresh if the claim changed.'),
    });
  }
}
