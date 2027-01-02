import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { PlatformBillingWorkflowComponent } from './platform-billing-workflow.component';
describe('PlatformBillingWorkflowComponent', () => {
  let http: HttpTestingController;
  beforeEach(() => { TestBed.configureTestingModule({ imports: [PlatformBillingWorkflowComponent], providers: [provideHttpClient(), provideHttpClientTesting()] }); http = TestBed.inject(HttpTestingController); }); afterEach(() => http.verify());
  it('creates from server readiness versions and retains the key on retry', () => {
    const fixture = TestBed.createComponent(PlatformBillingWorkflowComponent); const form = fixture.componentInstance; form.open('create');
    http.expectOne(r => r.url.endsWith('/billing/eligible-orders')).flush({ items: [{ orderId: 'order', revisionId: 'revision', executionVersion: 'execution' }], pageNumber: 1, pageSize: 10, totalCount: 1 }); form.orderId = 'order'; form.save(); http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const first = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/repair-orders/order/invoices' }); expect(first.request.body).toEqual({ revisionId: 'revision', executionVersion: 'execution' }); const key = first.request.headers.get('Idempotency-Key'); first.flush(null, { status: 503, statusText: 'Unavailable' });
    form.save(); http.expectOne('/api/v1/auth/platform/csrf').flush(null); const retry = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/repair-orders/order/invoices' }); expect(retry.request.headers.get('Idempotency-Key')).toBe(key); retry.flush({});
  });
  it('uses current invoice currency and version for payment', () => {
    const fixture = TestBed.createComponent(PlatformBillingWorkflowComponent); fixture.componentRef.setInput('invoiceId', 'invoice'); const form = fixture.componentInstance; form.open('payment');
    http.expectOne('/api/v1/platform/workspace/invoices/invoice').flush({ id: 'invoice', currency: 'USD', version: 'fresh', state: 1 }); form.amount = 10; form.reference = 'PAYMENT'; form.received = '2026-01-01T12:00'; form.save(); http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const request = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/invoices/invoice/payments' }); expect(request.request.body.version).toBe('fresh'); expect(request.request.body.currency).toBe('USD'); expect(request.request.headers.has('Idempotency-Key')).toBe(true); request.flush({});
  });
  it('rejects a reversal for a payment absent from the server list', () => {
    const fixture = TestBed.createComponent(PlatformBillingWorkflowComponent); fixture.componentRef.setInput('invoiceId', 'invoice'); const form = fixture.componentInstance; form.open('reverse');
    http.expectOne('/api/v1/platform/workspace/invoices/invoice').flush({ id: 'invoice', version: 'fresh' }); http.expectOne('/api/v1/platform/workspace/invoices/invoice/payments').flush([]); form.paymentId = 'forged'; form.reason = 'Reason'; form.save(); http.expectNone('/api/v1/auth/platform/csrf');
  });
});
