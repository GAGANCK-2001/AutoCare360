import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { PlatformClaimWorkflowComponent } from './platform-claim-workflow.component';
describe('PlatformClaimWorkflowComponent', () => {
  let http: HttpTestingController;
  beforeEach(() => { TestBed.configureTestingModule({ imports: [PlatformClaimWorkflowComponent], providers: [provideHttpClient(), provideHttpClientTesting()] }); http = TestBed.inject(HttpTestingController); });
  afterEach(() => http.verify());
  it('uses eligible order revisions and preserves creation keys on retry', () => {
    const fixture = TestBed.createComponent(PlatformClaimWorkflowComponent); const form = fixture.componentInstance; form.open('create');
    http.expectOne(r => r.url.endsWith('/claims/eligible-orders')).flush([{ repairOrderId: 'order', revisionId: 'revision' }]);
    form.orderId = 'order'; form.summary = 'Synthetic incident'; form.incidentDate = '2026-01-01'; form.insurer = 'INSURER'; form.save();
    http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const first = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/repair-orders/order/claims' }); expect(first.request.body.revisionId).toBe('revision'); const key = first.request.headers.get('Idempotency-Key'); expect(key).toBeTruthy();
    first.flush(null, { status: 503, statusText: 'Unavailable' }); form.save(); http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const retry = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/repair-orders/order/claims' }); expect(retry.request.headers.get('Idempotency-Key')).toBe(key); retry.flush({});
  });
  it('binds explicit consent to the server approved revision and insurer', () => {
    const fixture = TestBed.createComponent(PlatformClaimWorkflowComponent); fixture.componentRef.setInput('claimId', 'claim'); fixture.componentRef.setInput('status', 'Draft'); const form = fixture.componentInstance;
    form.open('submit'); http.expectOne('/api/v1/platform/workspace/claims/claim').flush({ id: 'claim', version: 'fresh', insurer: 'INSURER', summary: 'Incident', incidentDate: '2026-01-01', submissions: [] });
    http.expectOne('/api/v1/platform/workspace/claims/claim/approved-revision').flush({ revisionId: 'approved' });
    form.reference = 'CONSENT'; form.verified = '2026-12-01T12:00'; form.save(); http.expectNone('/api/v1/auth/platform/csrf');
    form.consentConfirmed = true; form.save(); http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const request = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/claims/claim/submit' }); expect(request.request.body.version).toBe('fresh'); expect(request.request.body.consent.recipient).toBe('INSURER'); expect(request.request.body.consent.revisionId).toBe('approved'); request.flush({});
  });
  it.each(['draft', 'review', 'decide', 'close'] as const)('uses the freshly loaded version for %s', mode => {
    const fixture = TestBed.createComponent(PlatformClaimWorkflowComponent); fixture.componentRef.setInput('claimId', 'claim'); const form = fixture.componentInstance;
    form.open(mode); http.expectOne('/api/v1/platform/workspace/claims/claim').flush({ id: 'claim', version: 'fresh-version', revisionId: 'revision', insurer: 'INSURER', summary: 'Incident', incidentDate: '2026-01-01', submissions: [{ id: 'submission' }] });
    form.reason = 'Reviewed reason'; form.reference = 'EVIDENCE'; form.submissionId = 'submission'; form.save();
    http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const request = http.expectOne({ method: mode === 'draft' ? 'PUT' : 'POST', url: '/api/v1/platform/workspace/claims/claim/' + (mode === 'decide' ? 'decisions' : mode) });
    expect(request.request.body.version).toBe('fresh-version');
    if (mode === 'draft') expect(request.request.body.intake.summary).toBe('Incident');
    if (mode === 'decide') expect(request.request.body.submissionId).toBe('submission');
    request.flush({});
  });
});
