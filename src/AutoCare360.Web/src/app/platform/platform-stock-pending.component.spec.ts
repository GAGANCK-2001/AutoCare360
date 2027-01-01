import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { PlatformStockPendingComponent } from './platform-stock-pending.component';
describe('PlatformStockPendingComponent', () => {
  let http: HttpTestingController;
  beforeEach(() => { TestBed.configureTestingModule({ imports: [PlatformStockPendingComponent], providers: [provideHttpClient(), provideHttpClientTesting()] }); http = TestBed.inject(HttpTestingController); });
  afterEach(() => http.verify());
  it('approves an adjustment using the current location, version and an idempotency key', () => {
    const fixture = TestBed.createComponent(PlatformStockPendingComponent); const component = fixture.componentInstance;
    component.open('adjustments'); http.expectOne(r => r.url.endsWith('/inventory/adjustments')).flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0 });
    component.execute({ id: 'adjustment', balanceId: 'balance', version: 'version' }, 'approve');
    http.expectOne('/api/v1/platform/workspace/inventory/location').flush({ id: 'location' }); http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const request = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/inventory/adjustments/adjustment/approve' });
    expect(request.request.body).toEqual({ locationId: 'location', version: 'version' }); expect(request.request.headers.get('Idempotency-Key')).toBeTruthy(); request.flush({});
    http.expectOne(r => r.url.endsWith('/inventory/adjustments')).flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0 });
  });
});
