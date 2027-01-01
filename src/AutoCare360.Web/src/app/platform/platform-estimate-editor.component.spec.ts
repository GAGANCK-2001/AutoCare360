import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { PlatformEstimateEditorComponent } from './platform-estimate-editor.component';
describe('PlatformEstimateEditorComponent', () => {
  let http: HttpTestingController;
  beforeEach(() => { TestBed.configureTestingModule({ imports: [PlatformEstimateEditorComponent], providers: [provideHttpClient(), provideHttpClientTesting()] }); http = TestBed.inject(HttpTestingController); });
  afterEach(() => http.verify());
  const line = { type: 'Labor' as const, description: 'Inspection', quantity: 2, unitRate: 30, discountRate: 0 };
  it('loads the current lines and version before editing a draft', () => {
    const fixture = TestBed.createComponent(PlatformEstimateEditorComponent); fixture.componentRef.setInput('estimateId', 'estimate'); fixture.componentRef.setInput('status', 'Draft');
    fixture.componentInstance.open('draft');
    http.expectOne('/api/v1/platform/workspace/estimates/estimate').flush({ id: 'estimate', version: 'fresh-version', status: 'Draft', currentRevision: { pricing: { lines: [{ ...line, total: 60 }] } } });
    expect(fixture.componentInstance.lines).toEqual([line]);
    fixture.componentInstance.lines[0].quantity = 3; fixture.componentInstance.save();
    http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const save = http.expectOne({ method: 'PUT', url: '/api/v1/platform/workspace/estimates/estimate/draft' });
    expect(save.request.body).toEqual({ version: 'fresh-version', draft: { lines: [{ ...line, quantity: 3 }] } }); save.flush({});
  });
  it('retains a creation request key across an unchanged retry', () => {
    const fixture = TestBed.createComponent(PlatformEstimateEditorComponent); fixture.componentRef.setInput('orderId', 'order');
    fixture.componentInstance.open('create'); fixture.componentInstance.lines = [{ ...line }]; fixture.componentInstance.save();
    http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const first = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/repair-orders/order/estimates' });
    const key = first.request.headers.get('Idempotency-Key'); expect(key).toBeTruthy(); first.flush(null, { status: 503, statusText: 'Unavailable' });
    fixture.componentInstance.save(); http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const retry = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/repair-orders/order/estimates' }); expect(retry.request.headers.get('Idempotency-Key')).toBe(key); retry.flush({});
  });
  it('creates a revision with the latest version and all existing lines', () => {
    const fixture = TestBed.createComponent(PlatformEstimateEditorComponent); fixture.componentRef.setInput('estimateId', 'estimate'); fixture.componentRef.setInput('status', 'Approved');
    fixture.componentInstance.open('revise'); http.expectOne('/api/v1/platform/workspace/estimates/estimate').flush({ id: 'estimate', version: 'v2', status: 'Approved', currentRevision: { pricing: { lines: [line, { ...line, type: 'Fee' }] } } });
    fixture.componentInstance.save(); http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const save = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/estimates/estimate/revise' }); expect(save.request.body.version).toBe('v2'); expect(save.request.body.draft.lines.length).toBe(2); expect(save.request.headers.has('Idempotency-Key')).toBe(true); save.flush({});
  });
  it('refuses to open a draft if it was submitted after the list loaded', () => {
    const fixture = TestBed.createComponent(PlatformEstimateEditorComponent); fixture.componentRef.setInput('estimateId', 'estimate'); fixture.componentRef.setInput('status', 'Draft');
    fixture.componentInstance.open('draft');
    http.expectOne('/api/v1/platform/workspace/estimates/estimate').flush({ id: 'estimate', version: 'new-version', status: 'Submitted', currentRevision: { pricing: { lines: [line] } } });
    expect(fixture.componentInstance.mode()).toBeNull(); fixture.componentInstance.save(); http.expectNone('/api/v1/auth/platform/csrf');
  });
});
