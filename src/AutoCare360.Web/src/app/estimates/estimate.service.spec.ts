import { provideHttpClient, withXsrfConfiguration } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { EstimateService } from './estimate.service';
import { EstimateDraft } from './estimate.models';

describe('EstimateService', () => {
  let api: EstimateService, http: HttpTestingController, changes: Subject<void>;
  const draft: EstimateDraft = { lines: [{ type: 'Part', description: 'Synthetic', quantity: 2, unitRate: 10, discountRate: .1 }] };
  beforeEach(() => {
    changes = new Subject<void>();
    TestBed.configureTestingModule({ providers: [
      provideHttpClient(withXsrfConfiguration({ cookieName: 'XSRF-TOKEN', headerName: 'X-XSRF-TOKEN' })),
      provideHttpClientTesting(), { provide: AuthService, useValue: { workspaceChanged: changes } },
    ] });
    api = TestBed.inject(EstimateService); http = TestBed.inject(HttpTestingController);
    document.cookie = 'XSRF-TOKEN=synthetic; Path=/';
  });
  afterEach(() => { http.verify(); document.cookie = 'XSRF-TOKEN=; Path=/; Max-Age=0'; TestBed.resetTestingModule(); });
  const csrf = () => http.expectOne({ method: 'GET', url: '/api/v1/auth/csrf' }).flush(null, { status: 204, statusText: 'No Content' });
  it('lists with pagination and encodes detail IDs', () => {
    api.list(2, 25).subscribe();
    const list = http.expectOne(r => r.url === '/api/v1/estimates');
    expect(list.request.method).toBe('GET');
    expect(list.request.params.get('pageNumber')).toBe('2'); expect(list.request.params.get('pageSize')).toBe('25');
    list.flush({ items: [] });
    let status = 0; api.get('a/b').subscribe({ error: e => status = e.status });
    http.expectOne('/api/v1/estimates/a%2Fb').flush({}, { status: 404, statusText: 'Not Found' });
    expect(status).toBe(404);
  });
  it('creates only after CSRF with the caller idempotency key', () => {
    api.create('order/id', draft, 'synthetic-key').subscribe();
    http.expectNone(r => r.method === 'POST'); csrf();
    const req = http.expectOne('/api/v1/repair-orders/order%2Fid/estimates');
    expect(req.request.method).toBe('POST'); expect(req.request.body).toEqual(draft);
    expect(req.request.headers.get('Idempotency-Key')).toBe('synthetic-key');
    expect(req.request.headers.get('X-XSRF-TOKEN')).toBe('synthetic'); req.flush({});
  });
  it.each(['draft', 'revise', 'submit', 'approve', 'decline'] as const)('sends %s with the exact version and body', action => {
    const evidence = { reference: 'synthetic', method: 'Phone' as const, verifiedAtUtc: '2030-01-01T00:00:00Z' };
    const request = action === 'draft' ? api.draft('id', 'v1', draft) :
      action === 'revise' ? api.revise('id', 'v1', draft, 'key') :
      action === 'submit' ? api.submit('id', 'v1') :
      api.decide('id', action, 'v1', 'revision', evidence, action === 'decline' ? 'Synthetic reason' : undefined);
    let status = 0; request.subscribe({ error: e => status = e.status }); csrf();
    const req = http.expectOne('/api/v1/estimates/id/' + action);
    expect(req.request.method).toBe(action === 'draft' ? 'PUT' : 'POST');
    expect(req.request.body).toEqual(action === 'draft' || action === 'revise' ? { version: 'v1', draft } :
      action === 'submit' ? { version: 'v1' } :
      { version: 'v1', revisionId: 'revision', evidence, ...(action === 'decline' ? { reason: 'Synthetic reason' } : {}) });
    if (action === 'revise') expect(req.request.headers.get('Idempotency-Key')).toBe('key');
    req.flush({}, { status: 409, statusText: 'Conflict' }); expect(status).toBe(409);
  });
  it('does not mutate after CSRF failure or identity change', () => {
    let status = 0; api.submit('id', 'v1').subscribe({ error: e => status = e.status });
    http.expectOne('/api/v1/auth/csrf').flush({}, { status: 503, statusText: 'Unavailable' });
    expect(status).toBe(503);
    api.submit('id', 'v1').subscribe(); const bootstrap = http.expectOne('/api/v1/auth/csrf');
    changes.next(); expect(bootstrap.cancelled).toBe(true); http.expectNone(r => r.method === 'POST');
  });
});
