import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import { BehaviorSubject, Subject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { ServiceRequest, ServiceRequestPage } from './service-request.models';
import { ServiceRequestsComponent } from './service-requests.component';

const url = '/api/v1/service-requests';
const customerId = '00000000-0000-4000-8000-000000000001';
const vehicleId = '00000000-0000-4000-8000-000000000002';
const row: ServiceRequest = { id: 'request-id', requestNumber: 'SR-00000001', customerId, vehicleId,
  details: { type: 'Diagnostic', source: 'WalkIn', priority: 'Normal', reportedConcerns: 'Warning',
    items: ['Inspect'], notes: null, odometer: null, odometerUnit: null },
  status: 'New', appointmentUtc: null, appointmentTimeZone: null, checkedInAtUtc: null,
  cancellationReason: null, createdById: 'actor', updatedById: 'actor', createdAtUtc: '2030-01-01T00:00:00Z',
  updatedAtUtc: null, version: 'v1', history: [{ previous: null, current: 'New', actorId: 'actor', atUtc: '2030-01-01', action: 'Created' }] };
const page = (items: ServiceRequest[] = [], pageNumber = 1, totalCount = items.length): ServiceRequestPage => ({
  items, pageNumber, pageSize: 10, totalCount, totalPages: Math.ceil(totalCount / 10),
  hasPreviousPage: pageNumber > 1, hasNextPage: pageNumber < Math.ceil(totalCount / 10),
});

describe('ServiceRequestsComponent', () => {
  let fixture: ComponentFixture<ServiceRequestsComponent>;
  let component: ServiceRequestsComponent;
  let http: HttpTestingController;
  let params: BehaviorSubject<ReturnType<typeof convertToParamMap>>;
  let permissions: Set<string>;
  function list(expected: Record<string, string | null> = {}) {
    return http.expectOne(r => r.url === url && r.method === 'GET' &&
      Object.entries(expected).every(([k, v]) => r.params.get(k) === v));
  }
  function bootstrap() { http.expectOne('/api/v1/auth/csrf').flush(null, { status: 204, statusText: 'No Content' }); }
  function details(status: ServiceRequest['status'] = 'New') {
    component.open('edit', row);
    http.expectOne(url + '/request-id').flush({ ...row, status });
    http.expectOne('/api/v1/customers/' + customerId).flush({ firstName: 'Synthetic', lastName: 'Owner' });
    http.expectOne('/api/v1/vehicles/' + vehicleId).flush({ registrationNumber: 'TEST-1', make: 'Test', model: 'Car' });
  }
  beforeEach(() => {
    permissions = new Set(['service-requests.read', 'service-requests.write', 'service-requests.schedule',
      'service-requests.check-in', 'service-requests.cancel', 'customers.read', 'vehicles.read']);
    params = new BehaviorSubject(convertToParamMap({}));
    TestBed.configureTestingModule({ imports: [ServiceRequestsComponent], providers: [
      provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
      { provide: AuthService, useValue: { can: (p: string) => permissions.has(p), workspaceChanged: new Subject<void>() } },
      { provide: ActivatedRoute, useValue: { queryParamMap: params } },
    ] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ServiceRequestsComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
    const dialog = fixture.nativeElement.querySelector('dialog') as HTMLDialogElement;
    dialog.showModal = () => dialog.setAttribute('open', '');
    dialog.close = () => dialog.removeAttribute('open');
  });
  afterEach(() => { try { http.verify(); } finally { vi.useRealTimers(); TestBed.resetTestingModule(); } });

  it('shows loading, empty, failure and retry states', () => {
    expect(fixture.nativeElement.textContent).toContain('Loading service requests');
    list().flush(page());
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No service requests');
    component.load(1, false, true);
    list().flush({}, { status: 500, statusText: 'Error' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('temporarily unavailable');
    component.load(undefined, false, true);
    list().flush(page([row]));
    http.expectOne('/api/v1/vehicles/' + vehicleId).flush({ customerName: 'Synthetic Owner', registrationNumber: 'TEST-1', make: 'Test', model: 'Car' });
    expect(component.page()?.items).toEqual([row]);
  });

  it('debounces search, cancels stale requests and reapplies after reset', async () => {
    vi.useFakeTimers(); list().flush(page());
    component.filters.controls.search.setValue('warn');
    await vi.advanceTimersByTimeAsync(299); http.expectNone(r => r.url === url);
    await vi.advanceTimersByTimeAsync(1); const old = list({ search: 'warn' });
    component.filters.controls.search.setValue('light');
    expect(old.cancelled).toBe(true);
    await vi.advanceTimersByTimeAsync(300); list({ search: 'light' }).flush(page());
    component.resetFilters(); list({ search: null }).flush(page());
    component.filters.controls.search.setValue('warn');
    await vi.advanceTimersByTimeAsync(300); list({ search: 'warn' }).flush(page());
    component.filters.controls.search.setValue('warn');
    await vi.advanceTimersByTimeAsync(300); http.expectNone(r => r.url === url);
  });

  it('sends combined filters, sorting and page size, then falls back from an empty later page', () => {
    list().flush(page());
    component.filters.controls.status.setValue('Scheduled'); list({ status: 'Scheduled' }).flush(page());
    component.filters.controls.priority.setValue('High'); list({ status: 'Scheduled', priority: 'High' }).flush(page());
    component.filters.controls.sortBy.setValue('appointmentUtc'); list({ sortBy: 'appointmentUtc' }).flush(page());
    component.filters.controls.sortDirection.setValue('asc'); list({ sortDirection: 'asc' }).flush(page());
    component.filters.controls.pageSize.setValue(5); list({ pageSize: '5' }).flush(page());
    component.load(3); list({ pageNumber: '3' }).flush(page([], 3, 8));
    list({ pageNumber: '1' }).flush(page());
    expect(component.page()?.pageNumber).toBe(1);
  });

  it('applies and clears URL ownership filters', () => {
    list().flush(page());
    params.next(convertToParamMap({ customerId, vehicleId }));
    list({ customerId, vehicleId, pageNumber: '1' }).flush(page());
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    component.resetFilters();
    expect(navigate).toHaveBeenCalledWith([], expect.objectContaining({ queryParams: { customerId: null, vehicleId: null } }));
    params.next(convertToParamMap({})); list({ customerId: null, vehicleId: null }).flush(page());
    params.next(convertToParamMap({ customerId: 'invalid' }));
    http.expectNone(r => r.url === url);
  });

  it('validates intake and retains the same idempotency key on failed retries', () => {
    list().flush(page()); component.open('create'); component.submit();
    expect(component.error()).toContain('required');
    http.expectNone('/api/v1/auth/csrf');
    component.form.patchValue({ customerId }); // changing owner clears the vehicle
    component.chooseVehicle(vehicleId, 'TEST-1');
    component.form.patchValue({ reportedConcerns: ' Warning ', notes: ' Keep ', odometer: 1 });
    component.submit(); expect(component.error()).toContain('odometer');
    component.form.controls.odometerUnit.setValue('Km');
    component.submit(); component.submit(); bootstrap();
    const first = http.expectOne({ method: 'POST', url });
    const key = first.request.headers.get('Idempotency-Key');
    expect(key).toBeTruthy();
    expect(first.request.body).toMatchObject({ customerId, vehicleId, reportedConcerns: 'Warning', notes: 'Keep' });
    first.flush({ errors: { reportedConcerns: ['Invalid'] } }, { status: 400, statusText: 'Bad Request' });
    expect(component.form.controls.reportedConcerns.hasError('server')).toBe(true);
    expect(component.form.controls.notes.value).toBe(' Keep ');
    // Clear the server error through the same edit a user makes, without changing the normalized payload.
    component.form.controls.reportedConcerns.setValue('Warning');
    component.submit(); bootstrap();
    const retry = http.expectOne({ method: 'POST', url });
    expect(retry.request.headers.get('Idempotency-Key')).toBe(key);
    retry.error(new ProgressEvent('error'));
    component.form.controls.reportedConcerns.setValue('Different warning');
    component.submit(); bootstrap();
    const changed = http.expectOne({ method: 'POST', url });
    expect(changed.request.headers.get('Idempotency-Key')).not.toBe(key);
    changed.flush(row, { status: 201, statusText: 'Created' });
    list().flush(page());
    expect(component.notice()).toContain('saved');
  });

  it('clears vehicle selection when the customer changes and scopes lookup to the owner', async () => {
    vi.useFakeTimers(); list().flush(page()); component.open('create');
    component.form.controls.customerId.setValue(customerId);
    fixture.detectChanges(); TestBed.tick();
    http.expectOne('/api/v1/customers/' + customerId).flush({ id: customerId, firstName: 'Synthetic', lastName: 'Owner' });
    await vi.advanceTimersByTimeAsync(250);
    const lookup = http.expectOne(r => r.url === '/api/v1/vehicles' && r.params.get('customerId') === customerId);
    lookup.flush({ items: [], pageNumber: 1, pageSize: 10, totalPages: 0, totalCount: 0 });
    component.chooseVehicle(vehicleId, 'TEST-1');
    component.form.controls.customerId.setValue('another');
    fixture.detectChanges(); TestBed.tick();
    http.expectOne('/api/v1/customers/another').flush({}, { status: 404, statusText: 'Not Found' });
    expect(component.form.controls.vehicleId.value).toBe('');
    expect(component.selectedVehicle()).toBe('');
    component.dismiss(); await vi.advanceTimersByTimeAsync(250);
    http.expectNone(r => r.url === '/api/v1/vehicles');
  });

  it('preserves edits on version conflict and rejects stale detail actions', () => {
    list().flush(page()); details('CheckedIn');
    expect(component.checkedIn()).toBe(true);
    component.form.controls.notes.setValue('Correction');
    component.submit(); bootstrap();
    const req = http.expectOne({ method: 'PUT', url: url + '/request-id' });
    expect(req.request.body).toMatchObject({ version: 'v1', notes: 'Correction' });
    req.flush({}, { status: 409, statusText: 'Conflict' });
    expect(component.error()).toContain('changed');
    expect(component.form.controls.notes.value).toBe('Correction');
    component.dismiss(); component.open('schedule', row);
    http.expectOne(url + '/request-id').flush({ ...row, status: 'Cancelled' });
    expect(component.ready()).toBe(false);
    expect(component.error()).toContain('no longer available');
  });

  it('uses workshop local time and version for scheduling; requires a cancellation reason', () => {
    list().flush(page()); component.open('schedule', row);
    http.expectOne(url + '/request-id').flush({ ...row, status: 'Scheduled',
      appointmentUtc: '2030-01-15T16:30:00Z', appointmentTimeZone: 'America/Chicago' });
    http.expectOne('/api/v1/customers/' + customerId).flush({});
    http.expectOne('/api/v1/vehicles/' + vehicleId).flush({});
    expect(component.command.controls.localAppointment.value).toBe('2030-01-15T10:30');
    component.dismiss(); component.open('cancel', row);
    http.expectOne(url + '/request-id').flush(row);
    http.expectOne('/api/v1/customers/' + customerId).flush({});
    http.expectOne('/api/v1/vehicles/' + vehicleId).flush({});
    component.command.controls.reason.setValue('  '); component.submit();
    http.expectNone('/api/v1/auth/csrf');
    component.command.controls.reason.setValue(' Synthetic reason '); component.submit(); bootstrap();
    const req = http.expectOne({ method: 'POST', url: url + '/request-id/cancel' });
    expect(req.request.body).toEqual({ version: 'v1', reason: 'Synthetic reason' });
    req.flush({ ...row, status: 'Cancelled' }); list().flush(page());
  });

  it('disables checked-in intake controls and restores them for the next create', () => {
    list().flush(page()); details('CheckedIn');
    fixture.detectChanges();
    expect(component.form.controls.type.disabled).toBe(true);
    expect(component.form.controls.source.disabled).toBe(true);
    expect(component.form.controls.priority.disabled).toBe(true);
    expect(component.form.getRawValue()).toMatchObject({ type: 'Diagnostic', source: 'WalkIn', priority: 'Normal' });
    expect(component.form.controls.notes.enabled).toBe(true);
    component.dismiss(); component.open('create');
    expect(component.form.controls.type.enabled).toBe(true);
    expect(component.form.controls.source.enabled).toBe(true);
    expect(component.form.controls.priority.enabled).toBe(true);
  });

  it('restricts actions by status and permission', () => {
    list().flush(page());
    expect(component.allowed('cancel', 'CheckedIn')).toBe(true);
    expect(component.allowed('schedule', 'CheckedIn')).toBe(false);
    for (const action of ['edit', 'schedule', 'check-in', 'cancel'] as const) expect(component.allowed(action, 'Cancelled')).toBe(false);
    permissions.delete('service-requests.cancel');
    expect(component.allowed('cancel', 'New')).toBe(false);
    component.open('cancel', row); http.expectNone(url + '/request-id');
  });
});
