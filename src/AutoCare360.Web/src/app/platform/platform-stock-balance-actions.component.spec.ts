import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { PlatformStockBalanceActionsComponent } from './platform-stock-balance-actions.component';
describe('PlatformStockBalanceActionsComponent', () => {
  let http: HttpTestingController;
  beforeEach(() => { TestBed.configureTestingModule({ imports: [PlatformStockBalanceActionsComponent], providers: [provideHttpClient(), provideHttpClientTesting()] }); http = TestBed.inject(HttpTestingController); });
  afterEach(() => http.verify());
  it('looks up orders and sends versioned reservation with the same key on retry', () => {
    const fixture = TestBed.createComponent(PlatformStockBalanceActionsComponent); fixture.componentRef.setInput('id', 'balance'); fixture.componentRef.setInput('locationId', 'location'); fixture.componentRef.setInput('version', 'version'); fixture.detectChanges();
    const component = fixture.componentInstance; component.open('reserve');
    http.expectOne(r => r.url.endsWith('/inventory/orders')).flush({ items: [{ id: 'order', orderNumber: 'RO-1' }], pageNumber: 1, pageSize: 10, totalCount: 1 });
    component.orderId = 'order'; component.quantity = 2; component.save(); http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const first = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/inventory/balances/balance/reservations' });
    expect(first.request.body).toEqual({ locationId: 'location', version: 'version', quantity: 2, orderId: 'order' });
    const key = first.request.headers.get('Idempotency-Key'); expect(key).toBeTruthy(); first.flush(null, { status: 503, statusText: 'Unavailable' });
    component.save(); http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const retry = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/inventory/balances/balance/reservations' }); expect(retry.request.headers.get('Idempotency-Key')).toBe(key); retry.flush({});
  });
  it('rejects an adjustment with no reason', () => {
    const fixture = TestBed.createComponent(PlatformStockBalanceActionsComponent); fixture.componentRef.setInput('id', 'balance'); fixture.componentRef.setInput('locationId', 'location'); fixture.componentRef.setInput('version', 'version'); fixture.detectChanges();
    fixture.componentInstance.open('adjust'); fixture.componentInstance.quantity = -1; fixture.componentInstance.save();
    http.expectNone('/api/v1/auth/platform/csrf'); expect(fixture.componentInstance.error()).toContain('valid quantity');
  });
});
