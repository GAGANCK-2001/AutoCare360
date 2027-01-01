import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { PlatformStockEntryComponent } from './platform-stock-entry.component';
describe('PlatformStockEntryComponent', () => {
  let http: HttpTestingController;
  beforeEach(() => { TestBed.configureTestingModule({ imports: [PlatformStockEntryComponent], providers: [provideHttpClient(), provideHttpClientTesting()] }); http = TestBed.inject(HttpTestingController); });
  afterEach(() => http.verify());
  it('uses scoped part and location lookups and preserves the retry key', () => {
    const fixture = TestBed.createComponent(PlatformStockEntryComponent); const form = fixture.componentInstance;
    form.open('receipt');
    http.expectOne(r => r.url.endsWith('/inventory/parts')).flush({ items: [{ id: 'part-1', sku: 'P', description: 'Part', unit: 'each' }], pageNumber: 1, pageSize: 10, totalCount: 1 });
    http.expectOne('/api/v1/platform/workspace/inventory/location').flush({ id: 'location-1' });
    form.partId = 'part-1'; form.quantity = 2; form.reference = 'receipt-1'; form.save();
    http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const first = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/inventory/receipts' });
    expect(first.request.body.locationId).toBe('location-1'); const key = first.request.headers.get('Idempotency-Key'); expect(key).toBeTruthy();
    first.flush(null, { status: 503, statusText: 'Unavailable' }); form.save();
    http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const retry = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/inventory/receipts' });
    expect(retry.request.headers.get('Idempotency-Key')).toBe(key); retry.flush({}); expect(form.mode()).toBeNull();
  });
});
