import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { PlatformSignInComponent } from './platform-sign-in.component';

describe('PlatformSignInComponent', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [PlatformSignInComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('offers only the fixed local platform sign-in when no platform session exists', () => {
    const fixture = TestBed.createComponent(PlatformSignInComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/auth/platform/session').flush(null, { status: 401, statusText: 'Unauthorized' });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('a[href="/api/v1/auth/platform/sign-in-ui"]')).not.toBeNull();
    expect(fixture.nativeElement.textContent).toContain('separate from your garage employee account');
  });

  it('does not claim an authenticated session grants access', () => {
    const fixture = TestBed.createComponent(PlatformSignInComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/auth/platform/session').flush({ authenticated: true });
    http.expectOne(request => request.url === '/api/v1/platform/garages').flush(null, { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Signing in does not itself grant platform access');
    expect(fixture.nativeElement.querySelector('a[href="/api/v1/auth/platform/sign-in-ui"]')).toBeNull();
  });

  it('paginates garages and confirms the server-side selection after antiforgery', () => {
    const fixture = TestBed.createComponent(PlatformSignInComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/auth/platform/session').flush({ authenticated: true });
    const first = http.expectOne(request => request.url === '/api/v1/platform/garages');
    expect(first.request.params.get('pageNumber')).toBe('1');
    first.flush({ items: [{ id: 'synthetic-id', code: 'N', name: 'Synthetic North', isActive: true }],
      pageNumber: 1, pageSize: 20, totalCount: 21 });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('21 garages total');
    fixture.componentInstance.select({ id: 'synthetic-id', code: 'N', name: 'Synthetic North', isActive: true });
    http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/garage/synthetic-id' }).flush(null);
    expect(fixture.componentInstance.selected()).toBe('');
    http.expectOne('/api/v1/platform/workspace/garage').flush({ garageId: 'synthetic-id' });
    expect(fixture.componentInstance.selected()).toBe('Synthetic North');
    fixture.componentInstance.loadPage(2);
    const second = http.expectOne(request => request.url === '/api/v1/platform/garages');
    expect(second.request.params.get('pageNumber')).toBe('2');
    second.flush({ items: [], pageNumber: 2, pageSize: 20, totalCount: 21 });
    expect(fixture.componentInstance.page()).toBe(2);
  });

  it('clears a selection if confirmation fails', () => {
    const fixture = TestBed.createComponent(PlatformSignInComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/auth/platform/session').flush({ authenticated: true });
    http.expectOne(request => request.url === '/api/v1/platform/garages').flush({
      items: [{ id: 'synthetic-id', code: 'N', name: 'Synthetic North', isActive: true }], pageNumber: 1, pageSize: 20, totalCount: 1,
    });
    fixture.componentInstance.select({ id: 'synthetic-id', code: 'N', name: 'Synthetic North', isActive: true });
    http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/garage/synthetic-id' }).flush(null);
    http.expectOne('/api/v1/platform/workspace/garage').flush({ garageId: 'different-id' });
    expect(fixture.componentInstance.selected()).toBe('');
    expect(fixture.componentInstance.message()).toContain('could not be verified');
  });

  it('reports unavailable when the local platform host is disabled', () => {
    const fixture = TestBed.createComponent(PlatformSignInComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/auth/platform/session').flush(null, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('unavailable on this host');
  });
});
