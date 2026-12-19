import { AuthService } from '../auth/auth.service';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { Customer, CustomerPage, CustomerQuery } from './customer.models';
import { CustomersComponent } from './customers.component';

const endpoint = '/api/v1/customers';
const ada: Customer = { id: 'id-1', firstName: 'Ada', lastName: 'Test', email: 'ada@example.test', phoneNumber: '555-0100' };
const { id, ...body } = ada;

function page(items: Customer[], pageNumber = 1, totalCount = items.length): CustomerPage {
  const totalPages = Math.ceil(totalCount / 10);
  return {
    items, pageNumber, pageSize: 10, totalCount, totalPages,
    hasPreviousPage: pageNumber > 1, hasNextPage: pageNumber < totalPages,
  };
}

describe('CustomersComponent', () => {
  let fixture: ComponentFixture<CustomersComponent>;
  let component: CustomersComponent;
  let root: HTMLElement;
  let http: HttpTestingController;

  function list(params: Record<string, string> = {}, pageNumber = 1) {
    return http.expectOne(req => req.method === 'GET' && req.url === endpoint &&
      req.params.get('pageNumber') === String(pageNumber) &&
      Object.entries(params).every(([key, value]) => req.params.get(key) === value));
  }

  function text() {
    fixture.detectChanges();
    return root.textContent ?? '';
  }

  function click(label: string) {
    fixture.detectChanges();
    const button = Array.from(root.querySelectorAll('button')).find(
      item => item.textContent?.trim() === label || item.getAttribute('aria-label') === label,
    );
    expect(button, label).toBeDefined();
    button!.click();
    fixture.detectChanges();
  }

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [CustomersComponent],
      providers: [{ provide: AuthService, useValue: { can: () => true } }, provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(CustomersComponent);
    component = fixture.componentInstance;
    root = fixture.nativeElement;
    fixture.detectChanges();
    // jsdom has no native modal dialog behavior. Keyboard and focus are tested in Chromium.
    for (const dialog of root.querySelectorAll('dialog')) {
      dialog.showModal = () => dialog.setAttribute('open', '');
      dialog.close = () => dialog.removeAttribute('open');
    }
  });

  afterEach(() => {
    vi.useRealTimers();
    http.verify();
  });

  it('loads the default page and renders loading then empty state', () => {
    expect(text()).toContain('Loading customers');
    list({ sortBy: 'createdAtUtc', sortDirection: 'desc', pageSize: '10' }).flush(page([]));
    expect(text()).toContain('No customers match these filters.');
    expect(text()).toContain('0 results');
  });

  it('renders a list error and retries successfully', () => {
    list().flush({}, { status: 500, statusText: 'Failed' });
    expect(text()).toContain('Could not load customers');
    click('Try again');
    list().flush(page([ada]));
    expect(text()).toContain(ada.email);
  });

  it('rejects whitespace, invalid email and overlength input before posting', () => {
    list().flush(page([]));
    click('＋ Add Customer');
    component.form.setValue({ ...body, firstName: '   ', lastName: 'a'.repeat(101), email: 'bad' });
    component.save();
    expect(component.fieldError('firstName')).toBe('This field is required.');
    expect(component.fieldError('lastName')).toContain('at most 100');
    expect(component.fieldError('email')).toBe('Enter a valid email address.');
    http.expectNone(req => req.method === 'POST');
  });

  it('registers trimmed values, ignores a duplicate submission and reloads the list', () => {
    list().flush(page([]));
    click('＋ Add Customer');
    component.form.setValue({ ...body, firstName: ' Ada ' });
    component.save();
    component.save();
    const request = http.expectOne({ method: 'POST', url: endpoint });
    expect(request.request.body).toEqual(body);
    expect(component.saving).toBe(true);
    request.flush(ada);
    list().flush(page([ada]));
    expect(text()).toContain('Customer added.');
    expect(component.saving).toBe(false);
  });

  it('loads current edit details and updates the correct customer', () => {
    list().flush(page([ada]));
    click('Edit Ada Test');
    http.expectOne({ method: 'GET', url: endpoint + '/' + id }).flush(ada);
    expect(component.form.getRawValue()).toEqual(body);
    component.form.controls.lastName.setValue('Updated');
    click('Update customer');
    const request = http.expectOne({ method: 'PUT', url: endpoint + '/' + id });
    expect(request.request.body.lastName).toBe('Updated');
    request.flush({ ...ada, lastName: 'Updated' });
    list().flush(page([{ ...ada, lastName: 'Updated' }]));
    expect(text()).toContain('Customer updated.');
  });

  it('maps backend field errors and preserves the submitted values', () => {
    list().flush(page([]));
    click('＋ Add Customer');
    component.form.setValue(body);
    component.save();
    http.expectOne({ method: 'POST', url: endpoint }).flush({
      errors: { 'request.Email': ['Server-only diagnostic'], Unknown: ['Ignored'] },
    }, { status: 400, statusText: 'Bad Request' });
    expect(component.form.getRawValue()).toEqual(body);
    expect(text()).toContain('Check the email and try again.');
    expect(text()).not.toContain('Server-only diagnostic');
    expect(root.querySelector('dialog')?.open).toBe(true);
  });

  it('debounces search and cancels an in-flight request before starting the next one', async () => {
    vi.useFakeTimers();
    list().flush(page([]));
    component.filters.controls.search.setValue('A');
    await vi.advanceTimersByTimeAsync(200);
    component.filters.controls.search.setValue('Ad');
    await vi.advanceTimersByTimeAsync(299);
    http.expectNone(req => req.url === endpoint);
    await vi.advanceTimersByTimeAsync(1);
    const stale = list({ search: 'Ad' });
    component.filters.controls.search.setValue('Ada');
    expect(stale.cancelled).toBe(true);
    await vi.advanceTimersByTimeAsync(300);
    list({ search: 'Ada' }).flush(page([ada]));
    expect(text()).toContain(ada.email);
  });

  it('does not reload an already applied search after a whitespace-only edit', async () => {
    vi.useFakeTimers();
    list().flush(page([]));
    component.filters.controls.search.setValue('Ada');
    await vi.advanceTimersByTimeAsync(300);
    list({ search: 'Ada' }).flush(page([ada]));
    component.filters.controls.search.setValue(' Ada ');
    await vi.advanceTimersByTimeAsync(300);
    http.expectNone(req => req.url === endpoint);
    expect(component.page?.items).toEqual([ada]);
  });

  const filters = [
    ['search', 'Ada', ''],
    ['firstName', 'Ada', ''],
    ['lastName', 'Test', ''],
    ['email', ada.email, ''],
    ['sortBy', 'firstName', 'createdAtUtc'],
    ['sortDirection', 'asc', 'desc'],
    ['pageSize', 5, 10],
  ] as const;

  it.each(filters)('resets and reapplies %s without duplicate requests', async (key, value, defaultValue) => {
    vi.useFakeTimers();
    list().flush(page([]));
    const apply = async () => {
      component.filters.patchValue({ [key]: value } as Partial<CustomerQuery>);
      await vi.advanceTimersByTimeAsync(300);
      list({ [key]: String(value) }).flush(page([ada]));
    };
    await apply();
    component.resetFilters();
    list(key === 'sortBy' || key === 'sortDirection' || key === 'pageSize' ? { [key]: String(defaultValue) } : {})
      .flush(page([]));
    expect(component.filters.getRawValue()[key]).toBe(defaultValue);
    component.resetFilters();
    http.expectNone(req => req.url === endpoint);
    await apply();
    expect(component.page?.items).toEqual([ada]);
  });

  it('renders the current range and navigates using server pagination metadata', () => {
    list().flush(page([ada], 1, 11));
    expect(text()).toContain('Showing 1–1 of 11 customers');
    click('Next');
    list({}, 2).flush(page([ada], 2, 11));
    expect(text()).toContain('Showing 11–11 of 11 customers');
    click('Previous');
    list({}, 1).flush(page([ada], 1, 11));
  });

  it('cancels deletion without a request and preserves the row on relationship conflict', () => {
    list().flush(page([ada]));
    click('Delete Ada Test');
    component.closeDelete();
    http.expectNone(req => req.method === 'DELETE');
    click('Delete Ada Test');
    click('Delete permanently');
    http.expectOne({ method: 'DELETE', url: endpoint + '/' + id })
      .flush({}, { status: 409, statusText: 'Conflict' });
    expect(text()).toContain('while vehicles are associated');
    expect(component.page?.items).toEqual([ada]);
    expect(root.querySelectorAll('dialog')[1].open).toBe(true);
  });
});
