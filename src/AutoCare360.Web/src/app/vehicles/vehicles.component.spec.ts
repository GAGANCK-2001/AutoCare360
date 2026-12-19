import { AuthService } from '../auth/auth.service';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { CustomerPickerComponent } from '../customers/customer-picker.component';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { Vehicle, VehiclePage } from './vehicle.models';
import { VehiclesComponent } from './vehicles.component';

const url = '/api/v1/vehicles';
const owner = '00000000-0000-4000-8000-000000000001';
const details = { registrationNumber: 'QA-101', make: 'Toyota', model: 'Corolla', year: 2024 };
const vehicle: Vehicle = {
  ...details, id: 'id-1', customerId: owner, customerName: 'Ada Lane',
  createdAtUtc: '2026-01-01T00:00:00Z', updatedAtUtc: null,
};

function page(items: Vehicle[] = [], totalCount = items.length, pageNumber = 1): VehiclePage {
  const totalPages = Math.ceil(totalCount / 10);
  return { items, totalCount, pageNumber, pageSize: 10, totalPages,
    hasNextPage: pageNumber < totalPages, hasPreviousPage: pageNumber > 1 && totalPages > 0 };
}

describe('VehiclesComponent', () => {
  let fixture: ComponentFixture<VehiclesComponent>;
  let component: VehiclesComponent;
  let http: HttpTestingController;
  let params: BehaviorSubject<ReturnType<typeof convertToParamMap>>;
  let root: HTMLElement;

  function list(expected: Record<string, string | null> = {}) {
    return http.expectOne(req => req.url === url && req.method === 'GET' &&
      Object.entries(expected).every(([key, value]) => req.params.get(key) === value));
  }

  function render() {
    fixture.detectChanges();
    return root.textContent;
  }

  function open() {
    list().flush(page());
    component.openEditor();
    render();
    const picker = fixture.debugElement.queryAll(By.directive(CustomerPickerComponent)).find(element => element.nativeElement.closest('dialog'));
    expect(picker).toBeDefined();
    (picker!.componentInstance as CustomerPickerComponent).choose({
      id: owner, firstName: 'Ada', lastName: 'Lane', email: 'ada@example.test', phoneNumber: '555-0101',
    });
    component.form.patchValue(details);
  }

  beforeEach(() => {
    params = new BehaviorSubject(convertToParamMap({}));
    TestBed.configureTestingModule({
      imports: [VehiclesComponent],
      providers: [{ provide: AuthService, useValue: { can: () => true } }, provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { queryParamMap: params, snapshot: { queryParamMap: params.value } } }],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(VehiclesComponent);
    component = fixture.componentInstance;
    root = fixture.nativeElement;
    fixture.detectChanges();
    // Native modal behavior is covered by Playwright. jsdom only needs the open state.
    for (const dialog of root.querySelectorAll('dialog')) {
      dialog.showModal = () => dialog.setAttribute('open', '');
      dialog.close = () => dialog.removeAttribute('open');
    }
  });

  afterEach(() => {
    vi.useRealTimers();
    http.verify();
  });

  it('loads defaults, then renders an empty result', () => {
    expect(render()).toContain('Loading vehicles');
    list({ pageNumber: '1', pageSize: '10', sortBy: 'createdAtUtc', sortDirection: 'desc' }).flush(page());
    expect(render()).toContain('No vehicles match these filters.');
  });

  it.each([500, 0])('renders and recovers from list failure %s', status => {
    const request = list();
    if (status === 0) request.error(new ProgressEvent('error'));
    else request.flush({}, { status, statusText: 'Server error' });

    expect(render()).toContain(status === 0 ? 'Could not reach AutoCare360' : 'Could not load vehicles');
    component.load(undefined, false, true);
    list().flush(page([vehicle]));
    expect(render()).toContain(vehicle.registrationNumber);
  });

  it('debounces search and unsubscribes from the older HTTP request', async () => {
    vi.useFakeTimers();
    list().flush(page());
    component.filters.controls.search.setValue('To');
    await vi.advanceTimersByTimeAsync(200);
    component.filters.controls.search.setValue('Toy');
    await vi.advanceTimersByTimeAsync(299);
    http.expectNone(req => req.url === url);
    await vi.advanceTimersByTimeAsync(1);
    const older = list({ search: 'Toy' });
    component.filters.controls.search.setValue(' Toyota ');
    expect(older.cancelled).toBe(true);
    await vi.advanceTimersByTimeAsync(300);
    list({ search: 'Toyota' }).flush(page([vehicle]));
    expect(component.page()?.items).toEqual([vehicle]);
    component.filters.controls.search.setValue('Toyota');
    await vi.advanceTimersByTimeAsync(300);
    http.expectNone(req => req.url === url);
  });

  const filters = [
    ['search', 'QA', null], ['make', 'Toyota', null], ['model', 'Corolla', null],
    ['year', 2024, null], ['sortBy', 'year', 'createdAtUtc'],
    ['sortDirection', 'asc', 'desc'], ['pageSize', 5, '10'],
  ] as const;

  it.each(filters)('resets and reapplies %s without duplicate requests', async (key, value, defaultValue) => {
    vi.useFakeTimers();
    list().flush(page());
    const apply = async () => {
      component.filters.patchValue({ [key]: value });
      await vi.advanceTimersByTimeAsync(300);
      list({ [key]: String(value), pageNumber: '1' }).flush(page([vehicle]));
    };
    await apply();
    component.resetFilters();
    list({ [key]: defaultValue, pageNumber: '1' }).flush(page());
    component.resetFilters();
    http.expectNone(req => req.url === url);
    await apply();
  });

  it('replaces and clears the URL owner and restarts on page one', () => {
    list().flush(page());
    params.next(convertToParamMap({ customerId: owner.toUpperCase() }));
    list({ customerId: owner, pageNumber: '1' }).flush(page([vehicle]));
    const other = '00000000-0000-4000-8000-000000000002';
    params.next(convertToParamMap({ customerId: other }));
    list({ customerId: other, pageNumber: '1' }).flush(page());
    params.next(convertToParamMap({ customerId: 'invalid' }));
    list({ customerId: null, pageNumber: '1' }).flush(page());
    expect(component.customerId()).toBe('');
  });

  it('rejects required, overlength and fractional or out-of-range values before writing', () => {
    list().flush(page());
    component.openEditor();
    component.save();
    expect(component.fieldError('customerId')).toContain('Select an existing customer');
    expect(component.fieldError('registrationNumber')).toContain('required');
    expect(component.fieldError('year')).toContain('required');

    component.form.setValue({
      ...details, customerId: owner, registrationNumber: 'x'.repeat(21), make: 'x'.repeat(101), model: '  ', year: 2024.5,
    });
    expect(component.fieldError('registrationNumber')).toContain('at most 20');
    expect(component.fieldError('make')).toContain('at most 100');
    expect(component.fieldError('model')).toContain('required');
    expect(component.fieldError('year')).toContain('whole year');
    component.form.controls.year.setValue(component.maximumYear + 1);
    expect(component.form.controls.year.invalid).toBe(true);
    component.save();
    http.expectNone(req => req.method === 'POST');
  });

  it('normalizes registration, submits once, and reloads after success', () => {
    open();
    component.form.patchValue({ registrationNumber: ' qa-101 ', make: ' Toyota ', model: ' Corolla ' });
    component.save();
    component.save();
    const request = http.expectOne({ method: 'POST', url });
    expect(request.request.body).toEqual({ ...details, customerId: owner });
    expect(component.saving()).toBe(true);
    request.flush(vehicle);
    list({ pageNumber: '1' }).flush(page([vehicle]));
    expect(render()).toContain('Vehicle registered.');
  });

  it.each([
    [400, 'Check the entered values'], [404, 'selected customer no longer exists'],
    [409, 'registration number already exists'], [500, 'Could not register the vehicle'],
    [0, 'Could not reach AutoCare360'],
  ])('keeps form values after failed create %s', (status, message) => {
    open();
    const values = component.form.getRawValue();
    component.save();
    const request = http.expectOne({ method: 'POST', url });
    if (status === 0) request.error(new ProgressEvent('error'));
    else request.flush({ errors: { 'request.REGISTRATIONnumber': ['Internal diagnostic'] } },
      { status, statusText: 'Test failure' });
    expect(component.form.getRawValue()).toEqual(values);
    expect(component.formError()).toContain(message);
    expect(component.saving()).toBe(false);
    expect(root.querySelector('dialog')?.open).toBe(true);
    if (status === 400) expect(component.fieldError('registrationNumber')).toContain('Check this field');
  });

  it('loads the current owner for edit and does not send ownership in PUT', () => {
    list().flush(page([vehicle]));
    component.openEditor(vehicle);
    expect(component.editReady()).toBe(false);
    http.expectOne({ method: 'GET', url: url + '/id-1' }).flush({ ...vehicle, customerName: 'Current Owner' });
    expect(render()).toContain('Current Owner');
    expect(root.querySelector('dialog app-customer-picker')).toBeNull();
    component.form.controls.model.setValue('Corolla Hybrid');
    component.save();
    const request = http.expectOne({ method: 'PUT', url: url + '/id-1' });
    expect(request.request.body).toEqual({ ...details, model: 'Corolla Hybrid' });
    request.flush(vehicle);
    list().flush(page([vehicle]));
    expect(render()).toContain('Vehicle updated.');
  });

  it('cancels an outstanding edit on close and disables stale edits', () => {
    list().flush(page([vehicle]));
    component.openEditor(vehicle);
    const pending = http.expectOne({ method: 'GET', url: url + '/id-1' });
    component.closeEditor();
    expect(pending.cancelled).toBe(true);
    component.openEditor(vehicle);
    http.expectOne({ method: 'GET', url: url + '/id-1' }).flush({}, { status: 404, statusText: 'Not Found' });
    expect(component.editReady()).toBe(false);
    expect(render()).toContain('This vehicle no longer exists.');
  });

  it('retains the row on failed deletion and returns from an empty later page after success', () => {
    list().flush(page([vehicle], 11));
    component.load(2);
    list({ pageNumber: '2' }).flush(page([vehicle], 11, 2));
    expect(render()).toContain('Showing 11–11 of 11 vehicles');
    component.confirmDelete(vehicle);
    component.closeDelete();
    http.expectNone(req => req.method === 'DELETE');
    component.confirmDelete(vehicle);
    component.deleteVehicle();
    http.expectOne({ method: 'DELETE', url: url + '/id-1' }).flush({}, { status: 500, statusText: 'Error' });
    expect(component.page()?.items).toEqual([vehicle]);
    expect(render()).toContain('Could not delete the vehicle.');
    component.deleteVehicle();
    http.expectOne({ method: 'DELETE', url: url + '/id-1' }).flush(null, { status: 204, statusText: 'No Content' });
    list({ pageNumber: '2' }).flush(page([], 10, 2));
    list({ pageNumber: '1' }).flush(page([{ ...vehicle, id: 'remaining' }], 10));
    expect(component.page()?.pageNumber).toBe(1);
  });
});
