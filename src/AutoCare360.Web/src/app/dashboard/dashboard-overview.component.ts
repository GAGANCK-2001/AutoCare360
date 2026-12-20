import { DatePipe } from '@angular/common';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, forkJoin, map, of, Subject, takeUntil } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { Customer, CustomerPage } from '../customers/customer.models';
import { CustomerService } from '../customers/customer.service';
import { Vehicle, VehiclePage } from '../vehicles/vehicle.models';
import { VehicleService } from '../vehicles/vehicle.service';
import { RepairOrder } from '../repair-orders/repair-order.models';
import { RepairOrderService } from '../repair-orders/repair-order.service';
import { ServiceRequestPage } from '../service-requests/service-request.models';
import { ServiceRequestService } from '../service-requests/service-request.service';

type OrderRow = { order: RepairOrder; customer: Customer | null; vehicle: Vehicle | null };

@Component({
  selector: 'app-dashboard-overview',
  imports: [DatePipe, RouterLink],
  templateUrl: './dashboard-overview.component.html',
  styleUrl: './dashboard-overview.component.css',
})
export class DashboardOverviewComponent {
  readonly auth = inject(AuthService);
  private readonly destroy = inject(DestroyRef);
  private readonly customers = inject(CustomerService);
  private readonly vehicles = inject(VehicleService);
  private readonly requests = inject(ServiceRequestService);
  private readonly orders = inject(RepairOrderService);
  private readonly refreshing = new Subject<void>();

  readonly customerPage = signal<CustomerPage | null>(null);
  readonly vehiclePage = signal<VehiclePage | null>(null);
  readonly requestPage = signal<ServiceRequestPage | null>(null);
  readonly orderRows = signal<OrderRow[] | null>(null);
  readonly orderTotal = signal<number | null>(null);
  readonly errors = signal<string[]>([]);
  readonly loading = signal(false);

  constructor() { this.refresh(); }

  refresh(): void {
    this.refreshing.next();
    this.loading.set(true);
    this.errors.set([]);
    this.customerPage.set(null); this.vehiclePage.set(null); this.requestPage.set(null);
    this.orderRows.set(null); this.orderTotal.set(null);
    const safe = <T>(name: string, source: import('rxjs').Observable<T>) => source.pipe(
      catchError(() => { this.errors.update(errors => [...errors, name]); return of(null); }),
    );
    const customers = this.auth.can('customers.read') ? safe('customers', this.customers.list({
      pageNumber: 1, pageSize: 5, search: '', firstName: '', lastName: '', email: '', sortBy: 'createdAtUtc', sortDirection: 'desc',
    })) : of(null);
    const vehicles = this.auth.can('vehicles.read') ? safe('vehicles', this.vehicles.list({
      pageNumber: 1, pageSize: 5, search: '', customerId: '', make: '', model: '', year: null, sortBy: 'createdAtUtc', sortDirection: 'desc',
    })) : of(null);
    const requests = this.auth.can('service-requests.read') ? safe('service requests', this.requests.list({
      pageNumber: 1, pageSize: 5, sortBy: 'createdAtUtc', sortDirection: 'desc',
    })) : of(null);
    const orders = this.auth.can('repair-orders.read') ? safe('repair orders', this.orders.list(1, 5)) : of(null);
    forkJoin({ customers, vehicles, requests, orders }).pipe(
      takeUntil(this.refreshing), takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy),
    ).subscribe(result => {
      this.customerPage.set(result.customers); this.vehiclePage.set(result.vehicles); this.requestPage.set(result.requests);
      this.orderTotal.set(result.orders?.totalCount ?? null);
      const items = result.orders?.items ?? [];
      if (!items.length) { this.orderRows.set(result.orders ? [] : null); this.loading.set(false); return; }
      forkJoin(items.map(order => forkJoin({
        customer: this.auth.can('customers.read') ? this.customers.get(order.customerId).pipe(catchError(() => of(null))) : of(null),
        vehicle: this.auth.can('vehicles.read') ? this.vehicles.get(order.vehicleId).pipe(catchError(() => of(null))) : of(null),
      }).pipe(map(details => ({ order, ...details }))))).pipe(
        takeUntil(this.refreshing), takeUntil(this.auth.workspaceChanged), takeUntilDestroyed(this.destroy),
      ).subscribe(rows => { this.orderRows.set(rows); this.loading.set(false); });
    });
  }
}
