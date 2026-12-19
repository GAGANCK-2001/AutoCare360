import { HttpErrorResponse } from '@angular/common/http';
import { AfterViewInit, Component, DestroyRef, ElementRef, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { catchError, of, Subject, switchMap, takeUntil } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { CustomerService } from '../customers/customer.service';
import { VehicleService } from '../vehicles/vehicle.service';
import { RepairOrder, RepairOrderPage } from './repair-order.models';
import { RepairOrderService } from './repair-order.service';

@Component({
  selector: 'app-repair-orders',
  imports: [ReactiveFormsModule, RouterLink],
  templateUrl: './repair-orders.component.html',
  styleUrls: ['../customers/customers.component.css', './repair-orders.component.css'],
})
export class RepairOrdersComponent implements AfterViewInit {
  private readonly api = inject(RepairOrderService);
  private readonly customers = inject(CustomerService);
  private readonly vehicles = inject(VehicleService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  readonly auth = inject(AuthService);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');
  private readonly pages = new Subject<number>();
  private readonly details = new Subject<string>();
  private readonly close = new Subject<void>();
  readonly size = new FormControl(10, { nonNullable: true });
  readonly page = signal<RepairOrderPage | null>(null);
  readonly loading = signal(true);
  readonly error = signal('');
  readonly selected = signal<RepairOrder | null>(null);
  readonly detailLoading = signal(false);
  readonly detailError = signal('');
  readonly customer = signal('');
  readonly vehicle = signal('');

  constructor() {
    this.pages.pipe(switchMap(number => {
      this.loading.set(true); this.error.set('');
      return this.api.list(number, this.size.value).pipe(catchError(e => {
        this.error.set(orderError(e)); return of(null);
      }));
    }), takeUntilDestroyed()).subscribe(p => { this.page.set(p); this.loading.set(false); });
    this.details.pipe(switchMap(id => {
      this.selected.set(null); this.detailError.set(''); this.customer.set(''); this.vehicle.set('');
      if (!id) return of(null);
      this.detailLoading.set(true);
      return this.api.get(id).pipe(catchError(e => { this.detailError.set(orderError(e)); return of(null); }));
    }), takeUntilDestroyed()).subscribe(order => {
      this.selected.set(order); this.detailLoading.set(false);
      if (!order) return;
      if (this.auth.can('customers.read')) this.customers.get(order.customerId).pipe(takeUntil(this.close), takeUntilDestroyed(this.destroy))
        .subscribe({ next: c => this.customer.set(c.firstName + ' ' + c.lastName), error: () => this.customer.set('Customer unavailable') });
      else this.customer.set(order.customerId);
      if (this.auth.can('vehicles.read')) this.vehicles.get(order.vehicleId).pipe(takeUntil(this.close), takeUntilDestroyed(this.destroy))
        .subscribe({ next: v => this.vehicle.set(v.registrationNumber + ' · ' + v.make + ' ' + v.model), error: () => this.vehicle.set('Vehicle unavailable') });
      else this.vehicle.set(order.vehicleId);
    });
    this.size.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.load(1));
  }
  ngAfterViewInit(): void {
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroy)).subscribe(params => {
      const id = params.get('orderId');
      this.close.next();
      if (id && /^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i.test(id)) {
        if (!this.dialog().nativeElement.open) this.dialog().nativeElement.showModal();
        this.details.next(id);
      } else {
        this.details.next('');
        if (this.dialog().nativeElement.open) this.dialog().nativeElement.close();
      }
    });
    this.load(1);
  }
  private readonly destroy = inject(DestroyRef);
  load(number = this.page()?.pageNumber ?? 1) { this.pages.next(number); }
  open(id: string) { void this.router.navigate([], { relativeTo: this.route, queryParams: { orderId: id }, queryParamsHandling: 'merge' }); }
  dismiss() {
    this.close.next();
    void this.router.navigate([], { relativeTo: this.route, queryParams: { orderId: null }, queryParamsHandling: 'merge', replaceUrl: true });
  }
  retryDetail() { const id = this.route.snapshot.queryParamMap.get('orderId'); if (id) { this.close.next(); this.details.next(id); } }
}
export function orderError(e: unknown): string {
  const status = e instanceof HttpErrorResponse ? e.status : -1;
  if (status === 0) return 'Cannot reach AutoCare360. Check your connection and retry.';
  if (status === 403) return 'You do not have permission to view this order.';
  if (status === 404) return 'This repair order is no longer available in this workspace.';
  if (status === 400) return 'The requested page is invalid.';
  return 'Repair orders are temporarily unavailable. Try again.';
}
