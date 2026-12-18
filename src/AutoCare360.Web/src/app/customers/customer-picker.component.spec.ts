import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { Customer } from './customer.models';
import { CustomerPickerComponent } from './customer-picker.component';

const url = '/api/v1/customers';
const ada: Customer = { id: 'ada', firstName: 'Ada', lastName: 'Lane', email: 'ada@example.test', phoneNumber: '555-0101' };
const bea: Customer = { ...ada, id: 'bea', firstName: 'Bea', email: 'bea@example.test' };

describe('CustomerPickerComponent', () => {
  let fixture: ComponentFixture<CustomerPickerComponent>;
  let picker: CustomerPickerComponent;
  let http: HttpTestingController;

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      imports: [CustomerPickerComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(CustomerPickerComponent);
    picker = fixture.componentInstance;
    fixture.componentRef.setInput('label', 'Customer filter');
    TestBed.tick();
  });

  afterEach(() => {
    vi.useRealTimers();
    http.verify();
  });

  function lookup(search: string, pageNumber = 1) {
    return http.expectOne(req => req.url === url && req.method === 'GET' &&
      req.params.get('search') === search && req.params.get('pageNumber') === String(pageNumber) &&
      req.params.get('pageSize') === '5');
  }

  async function advance(ms = 300) {
    TestBed.tick();
    await vi.advanceTimersByTimeAsync(ms);
  }

  function show(items: Customer[], pageNumber = 1, totalPages = 1) {
    return { items, pageNumber, pageSize: 5, totalPages, totalCount: items.length,
      hasPreviousPage: pageNumber > 1, hasNextPage: pageNumber < totalPages };
  }

  it('does not fetch the whole customer list at startup or for blank input', async () => {
    picker.search('   ');
    await advance();
    http.expectNone(req => req.url.startsWith(url));
  });

  it('debounces and cancels the older lookup before displaying the latest result', async () => {
    picker.search(' A ');
    await advance(299);
    expect(picker.results().loading).toBe(true);
    http.expectNone(req => req.url === url);
    await advance(1);
    const old = lookup('A');
    picker.search('bea@example.test');
    TestBed.tick();
    expect(old.cancelled).toBe(true);
    await advance();
    lookup('bea@example.test').flush(show([bea]));
    expect(picker.results().page?.items).toEqual([bea]);
  });

  it('pages a limited lookup and resets the page when the search changes', async () => {
    picker.search('Lane');
    await advance();
    lookup('Lane').flush(show([ada], 1, 2));
    picker.pageNumber.set(2);
    await advance();
    lookup('Lane', 2).flush(show([bea], 2, 2));
    picker.search('555-0101');
    await advance();
    lookup('555-0101').flush(show([ada]));
    expect(picker.pageNumber()).toBe(1);
  });

  it('emits selected and cleared IDs and cancels old external ID lookups', () => {
    const ids: string[] = [];
    picker.customerId.subscribe(id => ids.push(id));
    fixture.componentRef.setInput('customerId', 'old');
    TestBed.tick();
    const pending = http.expectOne(url + '/old');
    picker.choose(bea);
    TestBed.tick();
    expect(pending.cancelled).toBe(true);
    expect(picker.selection().label).toBe('Bea Lane');
    picker.clear();
    TestBed.tick();
    expect(picker.selection().label).toBe('');
    expect(ids).toEqual(['bea', '']);
    http.expectNone(url + '/bea');
  });

  it('reports a missing external selection and cancels its retry on destruction', () => {
    fixture.componentRef.setInput('customerId', 'missing');
    TestBed.tick();
    http.expectOne(url + '/missing').flush({}, { status: 404, statusText: 'Not Found' });
    expect(picker.selection().error).toBe('The selected customer no longer exists.');
    picker.retryLookup();
    TestBed.tick();
    const pending = http.expectOne(url + '/missing');
    fixture.destroy();
    expect(pending.cancelled).toBe(true);
  });

  it.each([500, 0])('retries search failure %s and offers customer registration on empty results', async status => {
    picker.search('Unknown');
    await advance();
    const request = lookup('Unknown');
    if (status === 0) request.error(new ProgressEvent('error'));
    else request.flush({}, { status, statusText: 'Server error' });
    expect(picker.results().error).toBe('Could not search customers.');
    picker.retryLookup();
    await advance();
    lookup('Unknown').flush(show([]));
    fixture.detectChanges();
    const link: HTMLAnchorElement = fixture.nativeElement.querySelector('a');
    expect(link.textContent).toContain('Register a customer');
    expect(link.getAttribute('href')).toBe('/customers?add=1');
  });
});
