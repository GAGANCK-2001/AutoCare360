import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { ClaimService } from './claim.service';
import { ClaimIntake, DisclosureConsent } from './claim.models';

describe('ClaimService', () => {
  let service: ClaimService, http: HttpTestingController, changed: Subject<void>;
  const intake: ClaimIntake = { revisionId: 'rev', summary: 'Synthetic', incidentDate: '2026-01-01', insurer: 'SYNTH' };
  const consent: DisclosureConsent = { recipient: 'SYNTH', scope: 'Estimate', revisionId: 'rev', method: 'Phone', verifiedAtUtc: '2026-01-02T00:00:00Z', reference: 'REF-1' };
  beforeEach(() => {
    changed = new Subject<void>();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(),
      { provide: AuthService, useValue: { workspaceChanged: changed } }] });
    service = TestBed.inject(ClaimService); http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());
  it('uses scoped relative reads and pagination', () => {
    service.list(2, 25).subscribe(); const list = http.expectOne(r => r.url === '/api/v1/claims');
    expect(list.request.params.get('pageNumber')).toBe('2'); expect(list.request.params.get('pageSize')).toBe('25'); list.flush({});
    service.eligible(3).subscribe(); const eligible = http.expectOne(r => r.url === '/api/v1/claims/eligible-orders');
    expect(eligible.request.params.get('pageNumber')).toBe('3'); eligible.flush([]);
    service.approvedRevision('claim').subscribe(); http.expectOne('/api/v1/claims/claim/approved-revision').flush({});
    service.get('claim').subscribe(); http.expectOne('/api/v1/claims/claim').flush({});
  });
  it.each([
    ['create', 'POST', '/api/v1/repair-orders/order/claims'],
    ['draft', 'PUT', '/api/v1/claims/claim/draft'],
    ['submit', 'POST', '/api/v1/claims/claim/submit'],
    ['amend', 'POST', '/api/v1/claims/claim/submissions'],
    ['review', 'POST', '/api/v1/claims/claim/review'],
    ['decide', 'POST', '/api/v1/claims/claim/decisions'],
    ['close', 'POST', '/api/v1/claims/claim/close']
  ] as const)('%s bootstraps CSRF and sends the contract', (action, method, url) => {
    const calls = {
      create: () => service.create('order', intake, 'key'), draft: () => service.draft('claim', 'v1', intake),
      submit: () => service.submit('claim', 'v1', 'rev', consent), amend: () => service.amend('claim', 'v1', 'rev', consent, 'key'),
      review: () => service.review('claim', 'v1'), decide: () => service.decide('claim', 'v1', 'sub', 'Rejected', 'REF', 'Reason'),
      close: () => service.close('claim', 'v1', 'Reason')
    };
    calls[action]().subscribe(); http.expectOne('/api/v1/auth/csrf').flush(null, { status: 204, statusText: 'No Content' });
    const req = http.expectOne(url); expect(req.request.method).toBe(method);
    expect(req.request.headers.get('Idempotency-Key')).toBe(['create', 'amend'].includes(action) ? 'key' : null);
    const expected = { create: intake, draft: { version: 'v1', intake }, submit: { version: 'v1', revisionId: 'rev', consent },
      amend: { version: 'v1', revisionId: 'rev', consent }, review: { version: 'v1' },
      decide: { version: 'v1', submissionId: 'sub', outcome: 'Rejected', evidenceReference: 'REF', reason: 'Reason' },
      close: { version: 'v1', reason: 'Reason' } };
    expect(req.request.body).toEqual(expected[action]); req.flush({});
  });
  it('propagates errors and cancels in-flight requests on identity change', () => {
    let status = 0;
    service.get('claim').subscribe({ error: e => status = e.status });
    http.expectOne('/api/v1/claims/claim').flush({}, { status: 409, statusText: 'Conflict' }); expect(status).toBe(409);
    service.get('claim').subscribe(); const pending = http.expectOne('/api/v1/claims/claim');
    changed.next(); expect(pending.cancelled).toBe(true);
  });
});
