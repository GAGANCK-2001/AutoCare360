import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { BillingService } from './billing.service';

describe('BillingService', () => {
  const changed = new Subject<void>();
  let api: BillingService;
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(),
      { provide: AuthService, useValue: { workspaceChanged: changed } }] });
    api = TestBed.inject(BillingService); http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());
  it('uses relative paginated reads and cancels on identity change', () => {
    const sub = api.eligible(2).subscribe();
    const req = http.expectOne('/api/v1/billing/eligible-orders?pageNumber=2&pageSize=10');
    expect(req.request.method).toBe('GET'); changed.next(); expect(req.cancelled).toBe(true); expect(sub.closed).toBe(true);
  });
  it('bootstraps CSRF and preserves write key and version', () => {
    api.create('order', 'revision', 'version', 'synthetic-key').subscribe();
    http.expectOne('/api/v1/auth/csrf').flush(null);
    const req = http.expectOne('/api/v1/repair-orders/order/invoices');
    expect(req.request.method).toBe('POST'); expect(req.request.headers.get('Idempotency-Key')).toBe('synthetic-key');
    expect(req.request.body).toEqual({ revisionId: 'revision', executionVersion: 'version' }); req.flush({});
  });
  it('propagates reversal failures without retrying automatically', () => {
    let status = 0;
    api.reverse('invoice', 'version', 'payment', 'reason', 'key').subscribe({ error: e => status = e.status });
    http.expectOne('/api/v1/auth/csrf').flush(null);
    const req = http.expectOne('/api/v1/invoices/invoice/payments/reverse');
    expect(req.request.body).toEqual({ version: 'version', paymentId: 'payment', reason: 'reason' });
    req.flush({}, { status: 409, statusText: 'Conflict' }); expect(status).toBe(409);
  });
});