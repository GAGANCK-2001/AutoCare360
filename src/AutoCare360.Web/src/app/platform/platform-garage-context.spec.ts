import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, describe, expect, it } from 'vitest';
import { PlatformGarageContext, platformGarageInterceptor } from './platform-garage-context';
import { HttpClient } from '@angular/common/http';

describe('platform garage context', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());
  it('binds workspace operations to the displayed selection without affecting selection or employee routes', () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withInterceptors([platformGarageInterceptor])), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpClient); const mock = TestBed.inject(HttpTestingController);
    TestBed.inject(PlatformGarageContext).garageId.set('bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb');
    http.get('/api/v1/platform/workspace/customers').subscribe();
    const request = mock.expectOne('/api/v1/platform/workspace/customers');
    expect(request.request.headers.get('X-Platform-Garage')).toBe('bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb'); request.flush({});
    http.post('/api/v1/platform/workspace/garage/one', null).subscribe();
    const select = mock.expectOne('/api/v1/platform/workspace/garage/one'); expect(select.request.headers.has('X-Platform-Garage')).toBe(false); select.flush(null);
    http.get('/api/v1/customers').subscribe();
    const employee = mock.expectOne('/api/v1/customers'); expect(employee.request.headers.has('X-Platform-Garage')).toBe(false); employee.flush({});
  });
});
