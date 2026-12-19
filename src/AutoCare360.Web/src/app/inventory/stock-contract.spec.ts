import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { StockService } from './stock.service';

describe('Inventory HTTP contract', () => {
  let api: StockService, http: HttpTestingController, changed: Subject<void>;
  beforeEach(() => {
    changed = new Subject();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(),
      { provide: AuthService, useValue: { workspaceChanged: changed } }] });
    api = TestBed.inject(StockService); http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());
  it.each(['parts','balances','orders','reservations','adjustments','movements'] as const)('reads %s with bounded pagination', name => {
    const reads: Record<string, () => void> = { parts: () => api.parts(3).subscribe(), balances: () => api.balances(3).subscribe(), orders: () => api.orders(3).subscribe(), reservations: () => api.reservations(3).subscribe(), adjustments: () => api.adjustments(3).subscribe(), movements: () => api.movements(3).subscribe() };
    reads[name]();
    const req = http.expectOne(r => r.url === '/api/v1/inventory/' + name);
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('pageNumber')).toBe('3'); expect(req.request.params.get('pageSize')).toBe('10');
    expect(req.request.params.has('search')).toBe(false); req.flush({ items: [] });
  });
  it('encodes search and reads the default location', () => {
    api.parts(1, ' filter ').subscribe(); const r = http.expectOne(r => r.url === '/api/v1/inventory/parts');
    expect(r.request.params.get('search')).toBe('filter'); r.flush({});
    api.location().subscribe(); http.expectOne('/api/v1/inventory/location').flush({});
  });
  it('sends every mutation with CSRF bootstrap, key and exact payload', () => {
    const cases = [
      { path: 'parts', body: { sku: 'A', description: 'Filter', unit: 'each' }, call: () => api.part({ sku: 'A', description: 'Filter', unit: 'each' }, 'key') },
      { path: 'receipts', body: { partId: 'p', locationId: 'l', quantity: 2, reference: 'D' }, call: () => api.receipt({ partId: 'p', locationId: 'l', quantity: 2, reference: 'D' }, 'key') },
      { path: 'balances/b/reservations', body: { orderId: 'o', locationId: 'l', quantity: 2, version: 'v' }, call: () => api.reserve('b', { orderId: 'o', locationId: 'l', quantity: 2, version: 'v' }, 'key') },
      { path: 'reservations/r/release', body: { locationId: 'l', version: 'v' }, call: () => api.release('r', { locationId: 'l', version: 'v' }, 'key') },
      { path: 'balances/b/adjustments', body: { locationId: 'l', quantity: -1, damaged: true, reason: 'count', version: 'v' }, call: () => api.adjust('b', { locationId: 'l', quantity: -1, damaged: true, reason: 'count', version: 'v' }, 'key') },
      { path: 'adjustments/a/approve', body: { locationId: 'l', version: 'v' }, call: () => api.approve('a', { locationId: 'l', version: 'v' }, 'key') }
    ];
    for (const c of cases) {
      c.call().subscribe(); http.expectOne('/api/v1/auth/csrf').flush(null);
      const r = http.expectOne('/api/v1/inventory/' + c.path);
      expect(r.request.method).toBe('POST'); expect(r.request.body).toEqual(c.body);
      expect(r.request.headers.get('Idempotency-Key')).toBe('key'); r.flush({});
    }
  });
  it('propagates errors and cancels pending mutations on identity change', () => {
    let status = 0;
    api.parts(1).subscribe({ error: e => status = e.status });
    http.expectOne(r => r.url === '/api/v1/inventory/parts').flush({}, { status: 403, statusText: 'Forbidden' });
    expect(status).toBe(403);
    api.receipt({ partId: 'p', locationId: 'l', quantity: 1, reference: 'D' }, 'key').subscribe();
    http.expectOne('/api/v1/auth/csrf').flush(null);
    const r = http.expectOne('/api/v1/inventory/receipts'); changed.next(); expect(r.cancelled).toBe(true);
  });
});
