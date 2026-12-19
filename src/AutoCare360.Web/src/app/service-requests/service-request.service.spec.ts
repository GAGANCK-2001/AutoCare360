import { HttpErrorResponse, provideHttpClient, withXsrfConfiguration } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { CreateRequest, ServiceRequestQuery } from './service-request.models';
import { ServiceRequestService } from './service-request.service';

const url = '/api/v1/service-requests';
const csrf = '/api/v1/auth/csrf';
const body: CreateRequest = { customerId: 'customer', vehicleId: 'vehicle', type: 'Diagnostic',
  source: 'WalkIn', priority: 'High', reportedConcerns: 'Synthetic warning', items: ['Inspect'],
  notes: null, odometer: 12, odometerUnit: 'Km' };
const query: ServiceRequestQuery = { pageNumber: 2, pageSize: 5, sortBy: 'priority', sortDirection: 'asc',
  search: ' warning ', status: 'Scheduled', type: 'Diagnostic', source: 'WalkIn', priority: 'High',
  customerId: 'customer', vehicleId: 'vehicle', appointmentFromUtc: '2030-01-01T00:00:00Z',
  appointmentToUtc: '2030-02-01T00:00:00Z' };

describe('ServiceRequestService', () => {
  let api: ServiceRequestService;
  let http: HttpTestingController;
  let changes: Subject<void>;
  beforeEach(() => {
    changes = new Subject<void>();
    TestBed.configureTestingModule({ providers: [
      provideHttpClient(withXsrfConfiguration({ cookieName: 'XSRF-TOKEN', headerName: 'X-XSRF-TOKEN' })),
      provideHttpClientTesting(), { provide: AuthService, useValue: { workspaceChanged: changes } },
    ] });
    api = TestBed.inject(ServiceRequestService);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); document.cookie = 'XSRF-TOKEN=; Path=/; Max-Age=0'; });
  function bootstrap() {
    document.cookie = 'XSRF-TOKEN=synthetic-token; Path=/';
    http.expectOne({ method: 'GET', url: csrf }).flush(null, { status: 204, statusText: 'No Content' });
  }

  it('lists with all supported parameters and omits empty filters', () => {
    api.list(query).subscribe();
    const req = http.expectOne(r => r.url === url && r.method === 'GET');
    expect(Object.fromEntries(req.request.params.keys().map(k => [k, req.request.params.get(k)])))
      .toEqual(Object.fromEntries(Object.entries({ ...query, search: 'warning' }).map(([k, v]) => [k, String(v)])));
    req.flush({});
    api.list({ pageNumber: 1, pageSize: 10, sortBy: 'createdAtUtc', sortDirection: 'desc', search: ' ', status: '' }).subscribe();
    const empty = http.expectOne(r => r.url === url);
    expect(empty.request.params.keys().sort()).toEqual(['pageNumber', 'pageSize', 'sortBy', 'sortDirection']);
    empty.flush({});
  });

  it('encodes IDs as a single path segment on GET', () => {
    api.get('a/b?#').subscribe();
    http.expectOne({ method: 'GET', url: url + '/a%2Fb%3F%23' }).flush({});
  });

  it('bootstraps CSRF before creating with the supplied idempotency key', () => {
    api.create(body, 'synthetic-key').subscribe();
    http.expectNone(r => r.url === url);
    bootstrap();
    const req = http.expectOne({ method: 'POST', url });
    expect(req.request.body).toEqual(body);
    expect(req.request.headers.get('Idempotency-Key')).toBe('synthetic-key');
    expect(req.request.headers.get('X-XSRF-TOKEN')).toBe('synthetic-token');
    req.flush({}, { status: 201, statusText: 'Created' });
  });

  it.each([
    ['PUT', '', { ...body, version: 'v1' }, (s: ServiceRequestService) => s.update('id', { ...body, version: 'v1' })],
    ['POST', '/schedule', { version: 'v1', localAppointment: '2030-06-01T10:30' }, (s: ServiceRequestService) => s.schedule('id', 'v1', '2030-06-01T10:30')],
    ['POST', '/check-in', { version: 'v1' }, (s: ServiceRequestService) => s.checkIn('id', 'v1')],
    ['POST', '/cancel', { version: 'v1', reason: 'Synthetic reason' }, (s: ServiceRequestService) => s.cancel('id', 'v1', 'Synthetic reason')],
  ] as const)('sends %s %s with the current version after CSRF', (method, suffix, expected, operation) => {
    operation(api).subscribe();
    bootstrap();
    const req = http.expectOne({ method, url: url + '/id' + suffix });
    expect(req.request.body).toEqual(expected);
    expect(req.request.headers.get('X-XSRF-TOKEN')).toBe('synthetic-token');
    req.flush({});
  });

  it('propagates bootstrap and mutation errors without sending an unprotected write', () => {
    let failure: HttpErrorResponse | undefined;
    api.create(body, 'key').subscribe({ error: e => failure = e });
    http.expectOne(csrf).flush({}, { status: 503, statusText: 'Unavailable' });
    expect(failure?.status).toBe(503);
    http.expectNone(r => r.method === 'POST');
    api.update('id', { ...body, version: 'v1' }).subscribe({ error: e => failure = e });
    bootstrap();
    http.expectOne(url + '/id').flush({ title: 'Conflict' }, { status: 409, statusText: 'Conflict' });
    expect(failure).toMatchObject({ status: 409, error: { title: 'Conflict' } });
  });

  it('cancels a pending write when the workspace identity changes', () => {
    api.create(body, 'key').subscribe();
    bootstrap();
    const req = http.expectOne(url);
    changes.next();
    expect(req.cancelled).toBe(true);
  });
});
