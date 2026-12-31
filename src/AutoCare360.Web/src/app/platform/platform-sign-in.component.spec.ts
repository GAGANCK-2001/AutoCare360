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
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Signing in does not itself grant platform access');
    expect(fixture.nativeElement.querySelector('a[href="/api/v1/auth/platform/sign-in-ui"]')).toBeNull();
  });

  it('reports unavailable when the local platform host is disabled', () => {
    const fixture = TestBed.createComponent(PlatformSignInComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/auth/platform/session').flush(null, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('unavailable on this host');
  });
});
