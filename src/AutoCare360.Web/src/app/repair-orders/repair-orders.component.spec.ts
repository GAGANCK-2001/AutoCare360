import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import { BehaviorSubject, Subject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { RepairOrder } from './repair-order.models';
import { RepairOrdersComponent } from './repair-orders.component';

const id = '00000000-0000-4003-8000-000000000001';
const otherId = '00000000-0000-4003-8000-000000000002';
const order: RepairOrder = { id, orderNumber: 'RO-00000001', sourceRequestId: 'source',
  sourceRequestNumber: 'SR-00000001', customerId: 'customer', vehicleId: 'vehicle', status: 'Open',
  intake: { type: 'Diagnostic', source: 'WalkIn', priority: 'High', reportedConcerns: 'Synthetic noise',
    items: ['Inspect'], notes: null, odometer: 42, odometerUnit: 'Km' },
  createdById: 'actor', createdAtUtc: '2030-01-01T00:00:00Z', version: 'v1' };
const page = (items: RepairOrder[] = [], number = 1, size = 10, count = items.length) => ({
  items, pageNumber: number, pageSize: size, totalCount: count, totalPages: Math.ceil(count / size),
  hasPreviousPage: number > 1 && count > 0, hasNextPage: number < Math.ceil(count / size),
});

describe('RepairOrdersComponent', () => {
  let fixture: ComponentFixture<RepairOrdersComponent>;
  let component: RepairOrdersComponent;
  let http: HttpTestingController;
  let params: BehaviorSubject<ReturnType<typeof convertToParamMap>>;
  function list(number = '1', size = '10') {
    return http.expectOne(r => r.url === '/api/v1/repair-orders' &&
      r.params.get('pageNumber') === number && r.params.get('pageSize') === size);
  }
  beforeEach(() => {
    params = new BehaviorSubject(convertToParamMap({}));
    TestBed.configureTestingModule({ imports: [RepairOrdersComponent], providers: [
      provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
      { provide: AuthService, useValue: { can: () => false, workspaceChanged: new Subject<void>() } },
      { provide: ActivatedRoute, useValue: { queryParamMap: params, get snapshot() { return { queryParamMap: params.value }; } } },
    ] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(RepairOrdersComponent); component = fixture.componentInstance;
    const dialog = fixture.nativeElement.querySelector('dialog') as HTMLDialogElement;
    dialog.showModal = () => dialog.setAttribute('open', '');
    dialog.close = () => dialog.removeAttribute('open');
    fixture.detectChanges();
  });
  afterEach(() => { http.verify(); TestBed.resetTestingModule(); });
  it('renders loading, empty, error and retry states', () => {
    expect(component.loading()).toBe(true);
    list().flush(page()); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No repair orders found');
    component.load(); list().flush({}, { status: 500, statusText: 'Error' }); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('temporarily unavailable');
    component.load(); list().flush(page([order]));
    expect(component.page()?.items).toEqual([order]); expect(component.error()).toBe('');
  });
  it('changes page size and cancels superseded page requests', () => {
    list().flush(page([order], 1, 10, 12));
    component.load(2); const old = list('2');
    component.size.setValue(5); expect(old.cancelled).toBe(true);
    list('1', '5').flush(page([order], 1, 5, 12));
    expect(component.page()?.totalPages).toBe(3);
  });
  it('opens a direct detail link, cancels stale details and clears on dismissal', () => {
    list().flush(page([order]));
    params.next(convertToParamMap({ orderId: id }));
    const old = http.expectOne('/api/v1/repair-orders/' + id);
    params.next(convertToParamMap({ orderId: otherId })); expect(old.cancelled).toBe(true);
    http.expectOne('/api/v1/repair-orders/' + otherId).flush({ ...order, id: otherId });
    expect(component.selected()?.id).toBe(otherId);
    expect(component.customer()).toBe('customer'); expect(component.vehicle()).toBe('vehicle');
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    component.dismiss();
    expect(navigate).toHaveBeenCalledWith([], expect.objectContaining({ queryParams: { orderId: null }, replaceUrl: true }));
    params.next(convertToParamMap({})); expect(component.selected()).toBeNull();
  });
  it.each([[403, 'permission'], [404, 'no longer available'], [0, 'connection'], [500, 'temporarily unavailable']])(
    'shows safe detail error %s and permits retry', (status, message) => {
      list().flush(page()); params.next(convertToParamMap({ orderId: id }));
      http.expectOne('/api/v1/repair-orders/' + id).flush({}, { status: Number(status), statusText: 'Failure' });
      expect(component.detailError()).toContain(String(message));
      component.retryDetail(); http.expectOne('/api/v1/repair-orders/' + id).flush(order);
      expect(component.selected()).toEqual(order);
    });
  it('ignores malformed detail IDs', () => {
    list().flush(page()); params.next(convertToParamMap({ orderId: '../invalid' }));
    http.expectNone(r => r.url.startsWith('/api/v1/repair-orders/')); expect(component.selected()).toBeNull();
  });
});
