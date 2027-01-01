import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { PlatformWorkspaceComponent } from './platform-workspace.component';

describe('PlatformWorkspaceComponent', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [PlatformWorkspaceComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());
  it('cancels detail reads and clears records when changing sections', () => {
    const fixture = TestBed.createComponent(PlatformWorkspaceComponent);
    http.expectOne(request => request.url === '/api/v1/platform/workspace/customers').flush({ items: [{ id: 'customer-1', firstName: 'Synthetic' }], pageNumber: 1, pageSize: 10, totalCount: 1 });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Synthetic');
    fixture.componentInstance.showDetail({ id: 'customer-1' });
    const detail = http.expectOne('/api/v1/platform/workspace/customers/customer-1');
    fixture.componentInstance.open(fixture.componentInstance.sections[1]);
    expect(detail.cancelled).toBe(true);
    http.expectOne(request => request.url === '/api/v1/platform/workspace/vehicles').flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0 });
    expect(fixture.componentInstance.detail()).toBeNull();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).not.toContain('Synthetic');
  });
  it('clears old records when a list request fails', () => {
    const fixture = TestBed.createComponent(PlatformWorkspaceComponent);
    http.expectOne(request => request.url === '/api/v1/platform/workspace/customers').flush({ items: [{ firstName: 'Old' }], pageNumber: 1, pageSize: 10, totalCount: 1 });
    fixture.componentInstance.open(fixture.componentInstance.sections[2]);
    expect(fixture.componentInstance.page()).toBeNull();
    http.expectOne(request => request.url === '/api/v1/platform/workspace/service-requests').flush(null, { status: 403, statusText: 'Forbidden' });
    expect(fixture.componentInstance.page()).toBeNull();
    expect(fixture.componentInstance.error()).toContain('Could not load');
  });
  it('obtains platform antiforgery before saving and refreshes the customer list', () => {
    const fixture = TestBed.createComponent(PlatformWorkspaceComponent);
    http.expectOne(request => request.url === '/api/v1/platform/workspace/customers').flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0 });
    fixture.componentInstance.newCustomer();
    fixture.componentInstance.customer = { firstName: ' Synthetic ', lastName: 'Customer', email: 'customer@example.invalid', phoneNumber: '123' };
    fixture.componentInstance.saveCustomer();
    expect(fixture.componentInstance.saving()).toBe(true);
    http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const save = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/customers' });
    expect(save.request.body.firstName).toBe('Synthetic');
    save.flush({ id: 'new-customer' });
    http.expectOne(request => request.url === '/api/v1/platform/workspace/customers').flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0 });
    expect(fixture.componentInstance.saving()).toBe(false);
    expect(fixture.componentInstance.editing()).toBe(false);
  });
  it('uses selected-garage customer lookup and antiforgery to create a vehicle', () => {
    const fixture = TestBed.createComponent(PlatformWorkspaceComponent);
    http.expectOne(request => request.url === '/api/v1/platform/workspace/customers').flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0 });
    fixture.componentInstance.open(fixture.componentInstance.sections[1]);
    http.expectOne(request => request.url === '/api/v1/platform/workspace/vehicles').flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0 });
    fixture.componentInstance.newVehicle();
    http.expectOne(request => request.url === '/api/v1/platform/workspace/customers').flush({
      items: [{ id: 'customer-1', firstName: 'Synthetic', lastName: 'Customer' }], pageNumber: 1, pageSize: 10, totalCount: 1,
    });
    fixture.componentInstance.vehicle = { customerId: 'customer-1', registrationNumber: 'TEST-1', make: 'Test', model: 'Car', year: 2020 };
    fixture.componentInstance.saveVehicle();
    http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    const save = http.expectOne({ method: 'POST', url: '/api/v1/platform/workspace/vehicles' });
    expect(save.request.body.customerId).toBe('customer-1');
    save.flush({ id: 'vehicle-1' });
    http.expectOne(request => request.url === '/api/v1/platform/workspace/vehicles').flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0 });
    expect(fixture.componentInstance.saving()).toBe(false);
  });
  it('requires a selected record and fetches antiforgery before deletion', () => {
    const fixture = TestBed.createComponent(PlatformWorkspaceComponent);
    http.expectOne(request => request.url === '/api/v1/platform/workspace/customers').flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0 });
    fixture.componentInstance.deleteRecord();
    http.expectNone('/api/v1/auth/platform/csrf');
    fixture.componentInstance.deleteId.set('customer-1'); fixture.componentInstance.deleteRecord();
    http.expectOne('/api/v1/auth/platform/csrf').flush(null);
    http.expectOne({ method: 'DELETE', url: '/api/v1/platform/workspace/customers/customer-1' }).flush(null);
    http.expectOne(request => request.url === '/api/v1/platform/workspace/customers').flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0 });
    expect(fixture.componentInstance.deleteId()).toBe('');
  });
  it('cancels vehicle history when changing sections', () => {
    const fixture = TestBed.createComponent(PlatformWorkspaceComponent);
    http.expectOne(request => request.url === '/api/v1/platform/workspace/customers').flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0 });
    fixture.componentInstance.open(fixture.componentInstance.sections[1]);
    http.expectOne(request => request.url === '/api/v1/platform/workspace/vehicles').flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0 });
    fixture.componentInstance.showHistory({ id: 'vehicle-1' });
    const history = http.expectOne(request => request.url === '/api/v1/platform/workspace/vehicles/vehicle-1/service-history');
    fixture.componentInstance.open(fixture.componentInstance.sections[0]);
    expect(history.cancelled).toBe(true);
    http.expectOne(request => request.url === '/api/v1/platform/workspace/customers').flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0 });
    expect(fixture.componentInstance.history()).toBeNull();
  });
});
