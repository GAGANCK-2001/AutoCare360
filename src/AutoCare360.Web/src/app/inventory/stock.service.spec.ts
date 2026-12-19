import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { StockService } from './stock.service';

describe('StockService', () => {
  let api: StockService, http: HttpTestingController, changed: Subject<void>;
  beforeEach(() => {
    changed = new Subject();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(),
      { provide: AuthService, useValue: { workspaceChanged: changed } }] });
    api = TestBed.inject(StockService); http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());
  it('uses relative scoped reads with pagination and cancels on identity change', () => {
    api.parts(2, ' filter ').subscribe();
    const r = http.expectOne(x => x.url === '/api/v1/inventory/parts');
    expect(r.request.params.get('search')).toBe('filter');
    expect(r.request.params.get('pageNumber')).toBe('2'); r.flush({});
    api.orders(1).subscribe(); const pending = http.expectOne(x => x.url === '/api/v1/inventory/orders');
    changed.next(); expect(pending.cancelled).toBe(true);
  });
  it('bootstraps CSRF and retains the caller key and version', () => {
    api.reserve('balance', { orderId: 'order', locationId: 'location', quantity: 2, version: 'version' }, 'retry-key').subscribe();
    http.expectOne('/api/v1/auth/csrf').flush(null);
    const r = http.expectOne('/api/v1/inventory/balances/balance/reservations');
    expect(r.request.method).toBe('POST'); expect(r.request.headers.get('Idempotency-Key')).toBe('retry-key');
    expect(r.request.body.version).toBe('version'); r.flush({});
  });
});
