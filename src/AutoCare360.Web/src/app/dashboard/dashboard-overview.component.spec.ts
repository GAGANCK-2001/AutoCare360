import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Subject } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { DashboardOverviewComponent } from './dashboard-overview.component';

describe('DashboardOverviewComponent', () => {
  let http: HttpTestingController;
  let changes: Subject<void>;
  let grants: Set<string>;
  const customer = { id: 'customer-id', firstName: 'Synthetic', lastName: 'Customer', email: 'customer@example.test', phoneNumber: '555-0100' };
  const vehicle = { id: 'vehicle-id', customerId: customer.id, customerName: 'Synthetic Customer', registrationNumber: 'TEST-1', make: 'Example', model: 'Car', year: 2024, createdAtUtc: '2026-01-01T00:00:00Z', updatedAtUtc: null };
  const order = { id: 'order-id', orderNumber: 'RO-00000001', sourceRequestId: 'request-id', sourceRequestNumber: 'SR-00000001', customerId: customer.id, vehicleId: vehicle.id, status: 'Open', createdAtUtc: '2026-01-01T00:00:00Z', intake: { priority: 'High' } };
  const page = (items: unknown[], totalCount = items.length) => ({ items, totalCount, pageNumber: 1, pageSize: 5, totalPages: 1, hasPreviousPage: false, hasNextPage: false });

  beforeEach(() => {
    changes = new Subject<void>();
    grants = new Set(['customers.read', 'vehicles.read', 'service-requests.read', 'repair-orders.read']);
    TestBed.configureTestingModule({ imports: [DashboardOverviewComponent], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
      { provide: AuthService, useValue: { can: (permission: string) => grants.has(permission), workspaceChanged: changes } }] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('shows tenant API data and links to the related workspaces', () => {
    const fixture = TestBed.createComponent(DashboardOverviewComponent);
    fixture.detectChanges();
    http.expectOne(r => r.url === '/api/v1/customers' && r.params.get('pageSize') === '5').flush(page([customer], 3));
    http.expectOne(r => r.url === '/api/v1/vehicles').flush(page([vehicle], 2));
    http.expectOne(r => r.url === '/api/v1/service-requests').flush(page([], 1));
    http.expectOne(r => r.url === '/api/v1/repair-orders').flush(page([order]));
    http.expectOne('/api/v1/customers/customer-id').flush(customer);
    http.expectOne('/api/v1/vehicles/vehicle-id').flush(vehicle);
    fixture.detectChanges();
    const text: string = fixture.nativeElement.textContent;
    expect(text).toContain('Synthetic Customer'); expect(text).toContain('TEST-1');
    expect(text).toContain('RO-00000001'); expect(text).toContain('SR-00000001'); expect(text).toContain('High');
    const orderLink = fixture.nativeElement.querySelector('a[href*="orderId"]') as HTMLAnchorElement;
    expect(orderLink.getAttribute('href')).toContain('orderId=order-id');
    expect(fixture.nativeElement.querySelector('a[href^="/customers"]')).toBeTruthy();
    expect(fixture.nativeElement.querySelector('a[href^="/vehicles"]')).toBeTruthy();
  });

  it('does not request unauthorized data and shows an error with retry', () => {
    grants = new Set(['customers.read']);
    const fixture = TestBed.createComponent(DashboardOverviewComponent);
    fixture.detectChanges();
    http.expectOne(r => r.url === '/api/v1/customers').flush({}, { status: 500, statusText: 'Error' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Could not load customers');
    http.expectNone('/api/v1/vehicles'); http.expectNone('/api/v1/repair-orders');
    fixture.componentInstance.refresh();
    http.expectOne(r => r.url === '/api/v1/customers').flush(page([]));
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No customers yet.');
  });

  it('cancels pending requests when the identity changes', () => {
    const fixture = TestBed.createComponent(DashboardOverviewComponent);
    fixture.detectChanges();
    const pending = http.match(() => true);
    expect(pending.length).toBe(4);
    changes.next();
    expect(pending.every(request => request.cancelled)).toBe(true);
  });
});
