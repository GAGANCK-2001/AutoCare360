import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import { BehaviorSubject, Subject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { ServiceRequest } from './service-request.models';
import { ServiceRequestsComponent } from './service-requests.component';

const url = '/api/v1/service-requests';
const row: ServiceRequest = { id: 'source', requestNumber: 'SR-00000001', customerId: 'customer', vehicleId: 'vehicle',
  details: { type: 'Diagnostic', source: 'WalkIn', priority: 'High', reportedConcerns: 'Synthetic noise',
    items: ['Inspect'], notes: null, odometer: 42, odometerUnit: 'Km' },
  status: 'CheckedIn', appointmentUtc: null, appointmentTimeZone: null, checkedInAtUtc: '2030-01-01',
  cancellationReason: null, createdById: 'actor', updatedById: 'actor', createdAtUtc: '2030-01-01',
  updatedAtUtc: null, version: 'v1', history: [] };

describe('Repair order conversion workspace', () => {
  let fixture: ComponentFixture<ServiceRequestsComponent>;
  let component: ServiceRequestsComponent;
  let http: HttpTestingController;
  let permissions: Set<string>;
  function open() {
    component.open('convert', row);
    http.expectOne(url + '/source').flush(row);
    http.expectOne('/api/v1/customers/customer').flush({ firstName: 'Synthetic', lastName: 'Owner' });
    http.expectOne('/api/v1/vehicles/vehicle').flush({ registrationNumber: 'TEST', make: 'Test', model: 'Car' });
  }
  function submit() {
    component.submit();
    http.expectOne('/api/v1/auth/csrf').flush(null, { status: 204, statusText: 'No Content' });
    return http.expectOne({ method: 'POST', url: url + '/source/convert' });
  }
  beforeEach(() => {
    permissions = new Set(['service-requests.read', 'repair-orders.convert', 'repair-orders.read', 'customers.read', 'vehicles.read']);
    const params = new BehaviorSubject(convertToParamMap({}));
    TestBed.configureTestingModule({ imports: [ServiceRequestsComponent], providers: [
      provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
      { provide: AuthService, useValue: { can: (p: string) => permissions.has(p), workspaceChanged: new Subject<void>() } },
      { provide: ActivatedRoute, useValue: { queryParamMap: params, snapshot: { queryParamMap: params.value } } },
    ] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ServiceRequestsComponent); component = fixture.componentInstance;
    const dialog = fixture.nativeElement.querySelector('dialog') as HTMLDialogElement;
    dialog.showModal = () => dialog.setAttribute('open', '');
    dialog.close = () => dialog.removeAttribute('open');
    fixture.detectChanges();
    http.expectOne(r => r.url === url).flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0, totalPages: 0, hasPreviousPage: false, hasNextPage: false });
  });
  afterEach(() => { http.verify(); TestBed.resetTestingModule(); });
  it('rejects ineligible or unauthorized actions before making a request', () => {
    component.open('convert', { ...row, status: 'New' });
    http.expectNone(url + '/source');
    permissions.delete('repair-orders.convert');
    component.open('convert', row); http.expectNone(url + '/source');
  });
  it('rechecks eligibility after loading the current source', () => {
    component.open('convert', row);
    http.expectOne(url + '/source').flush({ ...row, status: 'Converted' });
    expect(component.conversionConflict()).toBe(true);
    component.submit(); http.expectNone('/api/v1/auth/csrf');
  });
  it('reuses the key and version after uncertain outcomes and prevents duplicate submissions', () => {
    open(); expect(component.conversionContextReady()).toBe(true);
    const first = submit(), key = first.request.headers.get('Idempotency-Key');
    expect(key).toMatch(/^[a-f0-9-]{36}$/); expect(first.request.body).toEqual({ version: 'v1' });
    component.submit(); http.expectNone('/api/v1/auth/csrf');
    first.error(new ProgressEvent('error'));
    expect(component.error()).toContain('same key');
    const retry = submit(); expect(retry.request.headers.get('Idempotency-Key')).toBe(key);
    retry.flush({}, { status: 500, statusText: 'Error' });
    const final = submit(); expect(final.request.headers.get('Idempotency-Key')).toBe(key);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    final.flush({ id: 'order', orderNumber: 'RO-00000001' }, { status: 201, statusText: 'Created' });
    expect(component.notice()).toContain('RO-00000001');
    expect(navigate).toHaveBeenCalledWith(['/repair-orders'], { queryParams: { orderId: 'order' } });
    http.expectOne(r => r.url === url).flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0, totalPages: 0, hasPreviousPage: false, hasNextPage: false });
  });
  it.each([[400, 'validated'], [404, 'no longer available'], [409, 'already converted']])(
    'requires a refresh after %s without resubmitting', (status, message) => {
      open(); submit().flush({}, { status: Number(status), statusText: 'Failure' });
      expect(component.error()).toContain(String(message)); expect(component.conversionConflict()).toBe(true);
      component.submit(); http.expectNone('/api/v1/auth/csrf');
      component.refreshConversion(); http.expectOne(url + '/source').flush({ ...row, status: 'Converted' });
      expect(component.error()).toContain('Converted'); expect(component.conversionConflict()).toBe(true);
    });
  it('does not navigate to details without order read permission', () => {
    permissions.delete('repair-orders.read'); open();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    submit().flush({ id: 'order', orderNumber: 'RO-00000001' });
    expect(navigate).not.toHaveBeenCalled();
    http.expectOne(r => r.url === url).flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0, totalPages: 0, hasPreviousPage: false, hasNextPage: false });
  });
  it('requires confirmed ownership before submitting', () => {
    component.open('convert', row); http.expectOne(url + '/source').flush(row);
    http.expectOne('/api/v1/customers/customer').flush({}, { status: 404, statusText: 'Not Found' });
    http.expectOne('/api/v1/vehicles/vehicle').flush({ registrationNumber: 'TEST' });
    expect(component.conversionContextReady()).toBe(false); component.submit(); http.expectNone('/api/v1/auth/csrf');
  });
});
