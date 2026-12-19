import { provideHttpClient, withXsrfConfiguration } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { RepairOrderService } from './repair-order.service';

describe('RepairOrderService', () => {
  let api: RepairOrderService;
  let http: HttpTestingController;
  let changes: Subject<void>;
  beforeEach(() => {
    changes = new Subject<void>();
    TestBed.configureTestingModule({ providers: [
      provideHttpClient(withXsrfConfiguration({ cookieName: 'XSRF-TOKEN', headerName: 'X-XSRF-TOKEN' })),
      provideHttpClientTesting(), { provide: AuthService, useValue: { workspaceChanged: changes } },
    ] });
    api = TestBed.inject(RepairOrderService); http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); document.cookie = 'XSRF-TOKEN=; Path=/; Max-Age=0'; TestBed.resetTestingModule(); });
  it('lists using the supported page parameters and returns the response', () => {
    const page = { items: [], pageNumber: 2, pageSize: 5, totalCount: 6, totalPages: 2, hasPreviousPage: true, hasNextPage: false };
    let result: unknown;
    api.list(2, 5).subscribe(x => result = x);
    const req = http.expectOne(r => r.url === '/api/v1/repair-orders');
    expect(req.request.method).toBe('GET');
    expect(req.request.params.keys().sort()).toEqual(['pageNumber', 'pageSize']);
    expect(req.request.params.get('pageNumber')).toBe('2');
    expect(req.request.params.get('pageSize')).toBe('5');
    req.flush(page); expect(result).toEqual(page);
  });
  it('encodes the detail ID and propagates HTTP errors', () => {
    let status = 0;
    api.get('a/b?#').subscribe({ error: e => status = e.status });
    http.expectOne({ method: 'GET', url: '/api/v1/repair-orders/a%2Fb%3F%23' })
      .flush({ title: 'Not found' }, { status: 404, statusText: 'Not Found' });
    expect(status).toBe(404);
  });
  it('bootstraps CSRF and sends the version and caller key on conversion', () => {
    document.cookie = 'XSRF-TOKEN=synthetic; Path=/';
    let result: unknown;
    api.convert('source/id', 'version-1', 'synthetic-key').subscribe(x => result = x);
    http.expectNone(r => r.method === 'POST');
    http.expectOne({ method: 'GET', url: '/api/v1/auth/csrf' }).flush(null, { status: 204, statusText: 'No Content' });
    const req = http.expectOne({ method: 'POST', url: '/api/v1/service-requests/source%2Fid/convert' });
    expect(req.request.body).toEqual({ version: 'version-1' });
    expect(req.request.headers.get('Idempotency-Key')).toBe('synthetic-key');
    expect(req.request.headers.get('X-XSRF-TOKEN')).toBe('synthetic');
    req.flush({ orderNumber: 'RO-00000001' }, { status: 201, statusText: 'Created' });
    expect(result).toEqual({ orderNumber: 'RO-00000001' });
  });
  it('does not write if CSRF fails and preserves mutation errors', () => {
    const errors: number[] = [];
    api.convert('id', 'v1', 'key').subscribe({ error: e => errors.push(e.status) });
    http.expectOne('/api/v1/auth/csrf').flush({}, { status: 503, statusText: 'Unavailable' });
    http.expectNone(r => r.method === 'POST');
    api.convert('id', 'v1', 'key').subscribe({ error: e => errors.push(e.status) });
    http.expectOne('/api/v1/auth/csrf').flush(null);
    http.expectOne('/api/v1/service-requests/id/convert').flush({}, { status: 409, statusText: 'Conflict' });
    expect(errors).toEqual([503, 409]);
  });
  it.each(['bootstrap', 'mutation'])('cancels %s on identity change', stage => {
    api.convert('id', 'v1', 'key').subscribe();
    let req = http.expectOne('/api/v1/auth/csrf');
    if (stage === 'mutation') {
      req.flush(null);
      req = http.expectOne('/api/v1/service-requests/id/convert');
    }
    changes.next(); expect(req.cancelled).toBe(true);
  });
});
