import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { DeliveryService } from './delivery.service';

describe('DeliveryService', () => {
  const changed = new Subject<void>();
  let api: DeliveryService, http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(),
      { provide: AuthService, useValue: { workspaceChanged: changed } }] });
    api = TestBed.inject(DeliveryService); http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());
  it('uses relative paginated reads and cancels on identity change', () => {
    api.eligible(2).subscribe();
    const req = http.expectOne('/api/v1/vehicle-deliveries/eligible?pageNumber=2&pageSize=10');
    expect(req.request.method).toBe('GET'); changed.next(); expect(req.cancelled).toBe(true);
    api.list(1).subscribe(); http.expectOne('/api/v1/vehicle-deliveries?pageNumber=1&pageSize=10').flush({});
    api.get('id').subscribe(); http.expectOne('/api/v1/vehicle-deliveries/id').flush({});
  });
  it('bootstraps CSRF and preserves exact prepare and cancel payloads', () => {
    api.prepare('order', 'source', null, 'key').subscribe();
    http.expectOne('/api/v1/auth/csrf').flush(null);
    const p = http.expectOne('/api/v1/vehicle-deliveries');
    expect(p.request.method).toBe('POST'); expect(p.request.headers.get('Idempotency-Key')).toBe('key');
    expect(p.request.body).toEqual({ orderId: 'order', sourceVersion: 'source', plannedPickupUtc: null }); p.flush({});
    api.cancel('id', 'version', 'reason', 'key2').subscribe();
    http.expectOne('/api/v1/auth/csrf').flush(null);
    const c = http.expectOne('/api/v1/vehicle-deliveries/id/cancel');
    expect(c.request.body).toEqual({ version: 'version', reason: 'reason' }); c.flush({});
  });
  it('propagates completion conflicts without automatic retry', () => {
    let status = 0;
    const handover = { category: 'Customer', method: 'Phone', reference: 'SYNTH', verifiedAtUtc: '2026-01-01T00:00:00Z',
      odometer: 42, unit: 'Km', condition: 'Good', items: ['Keys'] } as const;
    api.complete('id', 'version', { ...handover, items: [...handover.items] }, 'key').subscribe({ error: e => status = e.status });
    http.expectOne('/api/v1/auth/csrf').flush(null);
    const req = http.expectOne('/api/v1/vehicle-deliveries/id/complete');
    expect(req.request.body).toEqual({ version: 'version', handover });
    req.flush({}, { status: 409, statusText: 'Conflict' }); expect(status).toBe(409);
  });
});