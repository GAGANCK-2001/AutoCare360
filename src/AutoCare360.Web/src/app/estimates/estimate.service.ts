import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable, switchMap, takeUntil } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { ConsentEvidence, Estimate, EstimateDraft, EstimatePage } from './estimate.models';

@Injectable({ providedIn: 'root' })
export class EstimateService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly url = '/api/v1/estimates';
  private path(id: string) { return this.url + '/' + encodeURIComponent(id); }
  private write<T>(send: () => Observable<T>): Observable<T> {
    return this.http.get<void>('/api/v1/auth/csrf').pipe(switchMap(send), takeUntil(this.auth.workspaceChanged));
  }
  list(pageNumber: number, pageSize = 10) {
    return this.http.get<EstimatePage>(this.url, { params: new HttpParams().set('pageNumber', pageNumber).set('pageSize', pageSize) })
      .pipe(takeUntil(this.auth.workspaceChanged));
  }
  get(id: string) { return this.http.get<Estimate>(this.path(id)).pipe(takeUntil(this.auth.workspaceChanged)); }
  create(orderId: string, draft: EstimateDraft, key: string) {
    return this.write(() => this.http.post<Estimate>('/api/v1/repair-orders/' + encodeURIComponent(orderId) + '/estimates', draft, { headers: { 'Idempotency-Key': key } }));
  }
  draft(id: string, version: string, draft: EstimateDraft) {
    return this.write(() => this.http.put<Estimate>(this.path(id) + '/draft', { version, draft }));
  }
  revise(id: string, version: string, draft: EstimateDraft, key: string) {
    return this.write(() => this.http.post<Estimate>(this.path(id) + '/revise', { version, draft }, { headers: { 'Idempotency-Key': key } }));
  }
  submit(id: string, version: string) {
    return this.write(() => this.http.post<Estimate>(this.path(id) + '/submit', { version }));
  }
  decide(id: string, decision: 'approve' | 'decline', version: string, revisionId: string, evidence: ConsentEvidence, reason?: string) {
    return this.write(() => this.http.post<Estimate>(this.path(id) + '/' + decision, { version, revisionId, evidence, ...(reason ? { reason } : {}) }));
  }
}
