import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { PlatformRequestActionsComponent } from './platform-request-actions.component';

describe('PlatformRequestActionsComponent', () => {
  let http: HttpTestingController;
  beforeEach(() => { TestBed.configureTestingModule({ imports: [PlatformRequestActionsComponent], providers: [provideHttpClient(), provideHttpClientTesting()] }); http = TestBed.inject(HttpTestingController); });
  afterEach(() => http.verify());
  it('sends the version and preserves the conversion key across an uncertain retry', () => {
    const fixture = TestBed.createComponent(PlatformRequestActionsComponent);
    fixture.componentRef.setInput('id', 'request-1'); fixture.componentRef.setInput('version', 'version-1'); fixture.componentRef.setInput('status', 'CheckedIn'); fixture.detectChanges();
    fixture.componentInstance.run('convert');
    http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const first = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/service-requests/request-1/convert' });
    expect(first.request.body.version).toBe('version-1');
    const key = first.request.headers.get('Idempotency-Key'); expect(key).toBeTruthy();
    first.flush(null, { status: 503, statusText: 'Unavailable' });
    fixture.componentInstance.run('convert'); http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const retry = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/service-requests/request-1/convert' });
    expect(retry.request.headers.get('Idempotency-Key')).toBe(key); retry.flush({ id: 'order-1' });
  });
  it('sends an appointment as garage local time with the current version', () => {
    const fixture = TestBed.createComponent(PlatformRequestActionsComponent);
    fixture.componentRef.setInput('id', 'request-1'); fixture.componentRef.setInput('version', 'version-2'); fixture.componentRef.setInput('status', 'New'); fixture.detectChanges();
    fixture.componentInstance.appointment = '2027-02-01T14:30'; fixture.componentInstance.run('schedule');
    http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const request = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/service-requests/request-1/schedule' });
    expect(request.request.body).toEqual({ version: 'version-2', localAppointment: '2027-02-01T14:30' });
    request.flush({ id: 'request-1' });
  });
});
