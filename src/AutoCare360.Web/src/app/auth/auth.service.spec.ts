import { HttpClient, provideHttpClient, withInterceptors, withXsrfConfiguration } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, provideRouter, Router, RouterStateSnapshot, UrlTree } from '@angular/router';
import { isObservable } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { requirePermission, safeReturnUrl } from './auth.guard';
import { authenticationInterceptor } from './auth.interceptor';
import { AuthService, Employee } from './auth.service';

const prefix = '/api/v1/auth/';
const employee: Employee = { userId: 'a', displayName: 'Synthetic', tenantId: 'north', tenantCode: 'NORTH',
  roles: ['technician', 'service-advisor'], permissions: ['workspace.read', 'customers.read', 'account.self'] };
const login = { tenantCode: 'NORTH', userLogin: 'synthetic', password: 'synthetic-test-only' };

describe('AuthService and HTTP integration', () => {
  let auth: AuthService;
  let http: HttpTestingController;
  let router: Router;
  const me = () => http.expectOne(prefix + 'me');
  const csrf = () => http.expectOne(prefix + 'csrf').flush(null);
  const restore = () => { auth.restore().subscribe(); me().flush(employee); };

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([]),
      provideHttpClient(withInterceptors([authenticationInterceptor]), withXsrfConfiguration({
        cookieName: 'XSRF-TOKEN', headerName: 'X-XSRF-TOKEN',
      })), provideHttpClientTesting()] });
    auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    vi.spyOn(router, 'navigate').mockResolvedValue(true);
    vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
  });

  afterEach(() => {
    http.verify();
    document.cookie = 'XSRF-TOKEN=; Path=/; Max-Age=0';
  });

  it('deduplicates bootstrap, restores the session and checks the permission union', () => {
    auth.restore().subscribe();
    auth.restore().subscribe();
    me().flush(employee);
    expect(auth.state().kind).toBe('authenticated');
    expect(auth.can('customers.read')).toBe(true);
    expect(auth.can('customers.delete')).toBe(false);
  });

  it('distinguishes anonymous and unavailable bootstrap states', () => {
    auth.restore().subscribe();
    me().flush(null, { status: 401, statusText: 'Unauthorized' });
    expect(auth.state().kind).toBe('anonymous');
    auth.restore(true).subscribe();
    me().flush(null, { status: 503, statusText: 'Unavailable' });
    expect(auth.state().kind).toBe('unavailable');
  });

  it('bootstraps antiforgery, sends the framework header and trusts the subsequent current user', () => {
    auth.login(login).subscribe();
    document.cookie = 'XSRF-TOKEN=synthetic-request; Path=/';
    csrf();
    const request = http.expectOne({ method: 'POST', url: prefix + 'login' });
    expect(request.request.body).toEqual(login);
    expect(request.request.headers.get('X-XSRF-TOKEN')).toBe('synthetic-request');
    request.flush(employee);
    expect(auth.employee()).toBeNull();
    me().flush(employee);
    expect(auth.employee()).toEqual(employee);
  });

  it('keeps invalid login local and does not retry', () => {
    const errors: number[] = [];
    auth.login(login).subscribe({ error: err => errors.push(err.status) });
    csrf();
    http.expectOne(prefix + 'login').flush(null, { status: 401, statusText: 'Unauthorized' });
    expect(errors).toEqual([401]);
    expect(auth.employee()).toBeNull();
    expect(router.navigate).not.toHaveBeenCalled();
  });

  it('cancels an earlier bootstrap and operational requests when logging out', () => {
    restore();
    const client = TestBed.inject(HttpClient);
    client.get('/api/v1/customers').subscribe();
    const list = http.expectOne('/api/v1/customers');
    auth.restore(true).subscribe();
    const stale = me();
    auth.logout();
    expect(stale.cancelled).toBe(true);
    expect(list.cancelled).toBe(true);
    expect(auth.employee()).toBeNull();
    csrf();
    http.expectOne(prefix + 'logout').flush(null, { status: 503, statusText: 'Unavailable' });
    expect(auth.notice()).toContain('could not be confirmed');
  });

  it('expires once for concurrent operational 401s and preserves the session on 403', () => {
    restore();
    const client = TestBed.inject(HttpClient);
    client.get('/api/v1/customers').subscribe({ error: () => {} });
    http.expectOne('/api/v1/customers').flush(null, { status: 403, statusText: 'Forbidden' });
    expect(auth.employee()).toEqual(employee);
    client.get('/api/v1/customers').subscribe({ error: () => {} });
    client.get('/api/v1/vehicles').subscribe({ error: () => {} });
    const other = http.expectOne('/api/v1/vehicles');
    http.expectOne('/api/v1/customers').flush(null, { status: 401, statusText: 'Unauthorized' });
    expect(other.cancelled).toBe(true);
    expect(auth.employee()).toBeNull();
    expect(router.navigate).toHaveBeenCalledTimes(1);
  });

  it('submits password changes once and clears identity after success', () => {
    restore();
    auth.changePassword({ currentPassword: 'synthetic', newPassword: 'synthetic-replacement' })
      .subscribe(() => auth.passwordChanged());
    csrf();
    http.expectOne({ method: 'POST', url: prefix + 'password/change' }).flush(null);
    expect(auth.employee()).toBeNull();
    expect(auth.notice()).toContain('Password updated');
  });

  it('locks when a refresh reports a different tenant or changed grants', () => {
    restore();
    auth.restore(true).subscribe();
    me().flush({ ...employee, tenantId: 'south' });
    expect(auth.employee()).toBeNull();
    expect(auth.notice()).toContain('account or permissions changed');
  });

  it('requires a verified session and returns an access-denied URL for missing permissions', () => {
    const guard = requirePermission('vehicles.read');
    const result = TestBed.runInInjectionContext(() =>
      guard({} as ActivatedRouteSnapshot, { url: '/vehicles' } as RouterStateSnapshot));
    if (!isObservable(result)) throw new Error('Expected the guard to await session restoration');
    const results: string[] = [];
    result.subscribe(value => { if (value instanceof UrlTree) results.push(router.serializeUrl(value)); });
    me().flush(employee);
    expect(results).toEqual(['/access-denied']);
  });

  it('restricts return URLs to known, internal destinations', () => {
    expect(safeReturnUrl('/vehicles?customerId=abc')).toBe('/vehicles?customerId=abc');
    for (const invalid of ['//example.test', 'https://example.test', '/customers/..', '/%2f%2fexample.test',
      '/unknown', '/vehicles?x=\\external', '/account#bad']) expect(safeReturnUrl(invalid)).toBe('/dashboard');
  });
});
