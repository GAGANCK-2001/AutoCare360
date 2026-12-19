import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable, switchMap, takeUntil } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { Claim, ClaimIntake, ClaimPage, DisclosureConsent, EligibleOrder } from './claim.models';

@Injectable({ providedIn: 'root' })
export class ClaimService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly url = '/api/v1/claims';
  private path(id: string) { return this.url + '/' + encodeURIComponent(id); }
  private params(page: number, size: number) { return new HttpParams().set('pageNumber', page).set('pageSize', size); }
  private write<T>(send: () => Observable<T>): Observable<T> {
    return this.http.get<void>('/api/v1/auth/csrf').pipe(switchMap(send), takeUntil(this.auth.workspaceChanged));
  }
  list(page: number, size = 10) {
    return this.http.get<ClaimPage>(this.url, { params: this.params(page, size) }).pipe(takeUntil(this.auth.workspaceChanged));
  }
  eligible(page: number, size = 10) {
    return this.http.get<EligibleOrder[]>(this.url + '/eligible-orders', { params: this.params(page, size) }).pipe(takeUntil(this.auth.workspaceChanged));
  }
  approvedRevision(id: string) { return this.http.get<EligibleOrder>(this.path(id) + '/approved-revision').pipe(takeUntil(this.auth.workspaceChanged)); }
  get(id: string) { return this.http.get<Claim>(this.path(id)).pipe(takeUntil(this.auth.workspaceChanged)); }
  create(order: string, intake: ClaimIntake, key: string) {
    return this.write(() => this.http.post<Claim>('/api/v1/repair-orders/' + encodeURIComponent(order) + '/claims', intake,
      { headers: { 'Idempotency-Key': key } }));
  }
  draft(id: string, version: string, intake: ClaimIntake) {
    return this.write(() => this.http.put<Claim>(this.path(id) + '/draft', { version, intake }));
  }
  submit(id: string, version: string, revisionId: string, consent: DisclosureConsent) {
    return this.write(() => this.http.post<Claim>(this.path(id) + '/submit', { version, revisionId, consent }));
  }
  amend(id: string, version: string, revisionId: string, consent: DisclosureConsent, key: string) {
    return this.write(() => this.http.post<Claim>(this.path(id) + '/submissions', { version, revisionId, consent },
      { headers: { 'Idempotency-Key': key } }));
  }
  review(id: string, version: string) { return this.write(() => this.http.post<Claim>(this.path(id) + '/review', { version })); }
  decide(id: string, version: string, submissionId: string, outcome: 'Approved' | 'Rejected', evidenceReference: string, reason?: string) {
    return this.write(() => this.http.post<Claim>(this.path(id) + '/decisions', { version, submissionId, outcome, evidenceReference, reason }));
  }
  close(id: string, version: string, reason: string) {
    return this.write(() => this.http.post<Claim>(this.path(id) + '/close', { version, reason }));
  }
}
