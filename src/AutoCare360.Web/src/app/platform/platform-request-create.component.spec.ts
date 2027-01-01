import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { PlatformRequestCreateComponent } from './platform-request-create.component';

describe('PlatformRequestCreateComponent', () => {
  let http: HttpTestingController;
  beforeEach(() => { TestBed.configureTestingModule({ imports: [PlatformRequestCreateComponent], providers: [provideHttpClient(), provideHttpClientTesting()] }); http = TestBed.inject(HttpTestingController); });
  afterEach(() => http.verify());
  it('scopes vehicles to the selected customer and reuses a key for an unchanged retry', () => {
    const fixture = TestBed.createComponent(PlatformRequestCreateComponent);
    const form = fixture.componentInstance;
    form.begin();
    http.expectOne(r => r.url.endsWith('/workspace/customers')).flush({ items: [{ id: 'customer-1' }], pageNumber: 1, pageSize: 10, totalCount: 1 });
    form.customerId = 'customer-1'; form.selectCustomer();
    const lookup = http.expectOne(r => r.url.endsWith('/workspace/vehicles'));
    expect(lookup.request.params.get('customerId')).toBe('customer-1');
    lookup.flush({ items: [{ id: 'vehicle-1' }], pageNumber: 1, pageSize: 10, totalCount: 1 });
    form.vehicleId = 'vehicle-1'; form.concerns = 'Synthetic concern'; form.save();
    http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const first = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/service-requests' });
    const key = first.request.headers.get('Idempotency-Key');
    expect(key).toBeTruthy();
    first.flush(null, { status: 503, statusText: 'Unavailable' });
    form.save();
    http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const retry = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/service-requests' });
    expect(retry.request.headers.get('Idempotency-Key')).toBe(key);
    retry.flush({ id: 'request-1' });
    expect(form.opened()).toBe(false);
  });
});
