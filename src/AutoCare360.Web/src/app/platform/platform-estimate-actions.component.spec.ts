import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { PlatformEstimateActionsComponent } from './platform-estimate-actions.component';
describe('PlatformEstimateActionsComponent', () => {
  let http: HttpTestingController;
  beforeEach(() => { TestBed.configureTestingModule({ imports: [PlatformEstimateActionsComponent], providers: [provideHttpClient(), provideHttpClientTesting()] }); http = TestBed.inject(HttpTestingController); });
  afterEach(() => http.verify());
  it('sends a revision-bound approval with evidence and current version', () => {
    const fixture = TestBed.createComponent(PlatformEstimateActionsComponent);
    fixture.componentRef.setInput('id', 'estimate'); fixture.componentRef.setInput('version', 'version'); fixture.componentRef.setInput('status', 'Submitted'); fixture.componentRef.setInput('revisionId', 'revision'); fixture.detectChanges();
    const component = fixture.componentInstance; component.reference = 'REF-1'; component.method = 'Phone'; component.verified = '2026-12-01T12:00'; component.run('approve');
    http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const request = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/estimates/estimate/approve' });
    expect(request.request.body.version).toBe('version'); expect(request.request.body.revisionId).toBe('revision');
    expect(request.request.body.evidence.reference).toBe('REF-1'); expect(request.request.body.evidence.verifiedAtUtc).toMatch(/Z$/); request.flush({});
  });
  it('does not submit a decision without evidence', () => {
    const fixture = TestBed.createComponent(PlatformEstimateActionsComponent);
    fixture.componentRef.setInput('id', 'estimate'); fixture.componentRef.setInput('version', 'version'); fixture.componentRef.setInput('status', 'Submitted'); fixture.componentRef.setInput('revisionId', 'revision'); fixture.detectChanges();
    fixture.componentInstance.run('approve'); http.expectNone('/api/v1/auth/platform/csrf');
  });
  it('rejects future evidence before issuing a request', () => {
    const fixture = TestBed.createComponent(PlatformEstimateActionsComponent);
    fixture.componentRef.setInput('id', 'estimate'); fixture.componentRef.setInput('version', 'version'); fixture.componentRef.setInput('status', 'Submitted'); fixture.componentRef.setInput('revisionId', 'revision'); fixture.detectChanges();
    fixture.componentInstance.reference = 'REF-1'; fixture.componentInstance.verified = '2999-01-01T12:00'; fixture.componentInstance.run('approve');
    http.expectNone('/api/v1/auth/platform/csrf'); expect(fixture.componentInstance.error()).toContain('verification time');
  });
});
