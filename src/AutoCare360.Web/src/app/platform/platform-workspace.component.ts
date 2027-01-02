import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Subject, catchError, finalize, map, of, switchMap } from 'rxjs';
import { PlatformRequestCreateComponent } from './platform-request-create.component';
import { PlatformRequestActionsComponent } from './platform-request-actions.component';
import { PlatformStockEntryComponent } from './platform-stock-entry.component';
import { PlatformStockBalanceActionsComponent } from './platform-stock-balance-actions.component';
import { PlatformStockPendingComponent } from './platform-stock-pending.component';
import { PlatformEstimateActionsComponent } from './platform-estimate-actions.component';
import { PlatformEstimateEditorComponent } from './platform-estimate-editor.component';
import { PlatformClaimWorkflowComponent } from './platform-claim-workflow.component';
import { PlatformBillingWorkflowComponent } from './platform-billing-workflow.component';

type Row = Record<string, unknown>;
interface Page { items: Row[]; pageNumber: number; pageSize: number; totalCount: number }
interface Section { path: string; label: string; columns: { key: string; label: string }[]; detail: boolean }

@Component({
  selector: 'app-platform-workspace',
  imports: [FormsModule, PlatformRequestCreateComponent, PlatformRequestActionsComponent, PlatformStockEntryComponent, PlatformStockBalanceActionsComponent, PlatformStockPendingComponent, PlatformEstimateActionsComponent, PlatformEstimateEditorComponent, PlatformClaimWorkflowComponent, PlatformBillingWorkflowComponent],
  template: `
    <section aria-label="Garage workspace">
      <h2>Garage workspace</h2>
      <nav aria-label="Garage records">
        @for (item of sections; track item.path) {
          <button type="button" [disabled]="saving()" [attr.aria-pressed]="section().path === item.path" (click)="open(item)">{{ item.label }}</button>
        }
      </nav>
      <h3>{{ section().label }}</h3>
      @if (section().path === 'invoices') {
        <app-platform-billing-workflow [disabled]="saving()" (savingChanged)="setChildSaving($event)" (completed)="load(1)" />
      }
      @if (section().path === 'claims') {
        <app-platform-claim-workflow [disabled]="saving()" (savingChanged)="setChildSaving($event)" (completed)="load(1)" />
      }
      @if (section().path === 'service-requests') {
        <app-platform-request-create [disabled]="saving()" (savingChanged)="setChildSaving($event)" (completed)="load(1)" />
      }
      @if (section().path === 'inventory') {
        <app-platform-stock-entry [disabled]="saving()" (savingChanged)="setChildSaving($event)" (completed)="load(1)" />
        <app-platform-stock-pending [disabled]="saving()" (savingChanged)="setChildSaving($event)" (completed)="load(1)" />
      }
      @if (section().path === 'customers') {
        <button type="button" [disabled]="saving()" (click)="newCustomer()">Add customer</button>
        @if (editing()) {
          <form (ngSubmit)="saveCustomer()" #customerForm="ngForm">
            <h4>{{ customerId ? 'Edit customer' : 'Add customer' }}</h4>
            <label>First name <input name="firstName" required maxlength="100" [(ngModel)]="customer.firstName"></label>
            <label>Last name <input name="lastName" required maxlength="100" [(ngModel)]="customer.lastName"></label>
            <label>Email <input name="email" type="email" required maxlength="320" [(ngModel)]="customer.email"></label>
            <label>Phone number <input name="phoneNumber" required maxlength="30" [(ngModel)]="customer.phoneNumber"></label>
            <button type="submit" [disabled]="saving() || customerForm.invalid">Save customer</button>
            <button type="button" [disabled]="saving()" (click)="editing.set(false)">Cancel</button>
          </form>
        }
      }
      @if (section().path === 'vehicles') {
        <button type="button" [disabled]="saving()" (click)="newVehicle()">Add vehicle</button>
        @if (vehicleEditing()) {
          <form (ngSubmit)="saveVehicle()" #vehicleForm="ngForm">
            <h4>{{ vehicleId ? 'Edit vehicle' : 'Add vehicle' }}</h4>
            @if (!vehicleId) {
              <label>Find customer <input name="customerSearch" [(ngModel)]="customerSearch"></label>
              <button type="button" (click)="lookupCustomers(1)">Search</button>
              <label>Customer <select name="customerId" required [(ngModel)]="vehicle.customerId">
                <option value="">Select a customer</option>
                @for (item of customerOptions(); track item['id']) {
                  <option [value]="item['id']">{{ value(item['firstName']) }} {{ value(item['lastName']) }} ({{ value(item['email']) }})</option>
                }
              </select></label>
              @if (customerPage(); as customers) {
                <span>Page {{ customers.pageNumber }}; {{ customers.totalCount }} customers</span>
                <button type="button" [disabled]="customers.pageNumber <= 1" (click)="lookupCustomers(customers.pageNumber - 1)">Previous customers</button>
                <button type="button" [disabled]="customers.pageNumber * customers.pageSize >= customers.totalCount" (click)="lookupCustomers(customers.pageNumber + 1)">Next customers</button>
              }
            }
            <label>Registration <input name="registrationNumber" required maxlength="20" [(ngModel)]="vehicle.registrationNumber"></label>
            <label>Make <input name="make" required maxlength="100" [(ngModel)]="vehicle.make"></label>
            <label>Model <input name="model" required maxlength="100" [(ngModel)]="vehicle.model"></label>
            <label>Year <input name="year" type="number" required min="1900" [max]="latestYear" [(ngModel)]="vehicle.year"></label>
            <button type="submit" [disabled]="saving() || vehicleForm.invalid">Save vehicle</button>
            <button type="button" [disabled]="saving()" (click)="vehicleEditing.set(false)">Cancel</button>
          </form>
        }
      }
      @if (loading()) { <p>Loading…</p> }
      @if (error()) { <p role="alert">{{ error() }}</p> }
      @if (page(); as current) {
        @if (!current.items.length) { <p>No records found.</p> }
        @else {
          <table>
            <thead><tr>@for (column of section().columns; track column.key) { <th scope="col">{{ column.label }}</th> }<th scope="col">Details</th></tr></thead>
            <tbody>@for (row of current.items; track $index) {
              <tr>@for (column of section().columns; track column.key) { <td>{{ value(row[column.key]) }}</td> }
                <td>@if (section().detail && row['id']) { <button type="button" (click)="showDetail(row)">View</button> }
                  @if (section().path === 'customers') { <button type="button" [disabled]="saving()" (click)="editCustomer(row)">Edit</button> }
                  @if (section().path === 'vehicles') { <button type="button" [disabled]="saving()" (click)="editVehicle(row)">Edit</button> }
                  @if (section().path === 'vehicles' && row['id']) { <button type="button" (click)="showHistory(row)">Service history</button> }
                  @if ((section().path === 'customers' || section().path === 'vehicles') && row['id']) {
                    @if (deleteId() === row['id']) {
                      <span>Delete this record?</span>
                      <button type="button" [disabled]="saving()" (click)="deleteRecord()">Confirm delete</button>
                      <button type="button" [disabled]="saving()" (click)="deleteId.set('')">Keep record</button>
                    } @else { <button type="button" [disabled]="saving()" (click)="deleteId.set(value(row['id']))">Delete</button> }
                  }
                  @if (section().path === 'service-requests' && row['id'] && row['version'] && row['status']) {
                    <app-platform-request-actions [disabled]="saving()" [id]="value(row['id'])" [version]="value(row['version'])" [status]="value(row['status'])"
                      (savingChanged)="setChildSaving($event)" (completed)="load(1)" />
                  }
                  @if (section().path === 'inventory' && row['id'] && row['locationId'] && row['version']) {
                    <app-platform-stock-balance-actions [disabled]="saving()" [id]="value(row['id'])" [locationId]="value(row['locationId'])" [version]="value(row['version'])"
                      (savingChanged)="setChildSaving($event)" (completed)="load(1)" />
                  }
                  @if (section().path === 'estimates' && row['id'] && row['version'] && row['status']) {
                    <app-platform-estimate-editor [disabled]="saving()" [estimateId]="value(row['id'])" [status]="value(row['status'])"
                      (savingChanged)="setChildSaving($event)" (completed)="load(1)" />
                    <app-platform-estimate-actions [disabled]="saving()" [id]="value(row['id'])" [version]="value(row['version'])" [status]="value(row['status'])" [revisionId]="revisionId(row)"
                      (savingChanged)="setChildSaving($event)" (completed)="load(1)" />
                  }
                  @if (section().path === 'repair-orders' && row['id']) {
                    <app-platform-estimate-editor [disabled]="saving()" [orderId]="value(row['id'])"
                      (savingChanged)="setChildSaving($event)" (completed)="load(1)" />
                  }
                  @if (section().path === 'claims' && row['id'] && row['status']) {
                    <app-platform-claim-workflow [disabled]="saving()" [claimId]="value(row['id'])" [status]="value(row['status'])"
                      (savingChanged)="setChildSaving($event)" (completed)="load(1)" />
                  }
                  @if (section().path === 'invoices' && row['id']) {
                    <app-platform-billing-workflow [disabled]="saving()" [invoiceId]="value(row['id'])" [state]="invoiceState(row)"
                      (savingChanged)="setChildSaving($event)" (completed)="load(1)" />
                  }
                </td>
              </tr>
            }</tbody>
          </table>
        }
        <p>Page {{ current.pageNumber }}; {{ current.totalCount }} records total.</p>
        <button type="button" [disabled]="loading() || saving() || current.pageNumber <= 1" (click)="load(current.pageNumber - 1)">Previous</button>
        <button type="button" [disabled]="loading() || saving() || current.pageNumber * current.pageSize >= current.totalCount" (click)="load(current.pageNumber + 1)">Next</button>
      }
      @if (detail(); as record) {
        <h4>Record details</h4>
        <button type="button" (click)="detail.set(null)">Close details</button>
        <pre>{{ record }}</pre>
      }
      @if (history(); as record) {
        <h4>Vehicle service history</h4>
        <button type="button" (click)="closeHistory()">Close history</button>
        <pre>{{ record }}</pre>
        <button type="button" [disabled]="historyPage() <= 1" (click)="loadHistory(historyPage() - 1)">Previous history</button>
        <button type="button" [disabled]="historyPage() * 10 >= historyTotal()" (click)="loadHistory(historyPage() + 1)">Next history</button>
      }
    </section>
  `,
})
export class PlatformWorkspaceComponent {
  private readonly http = inject(HttpClient);
  private readonly destroy = inject(DestroyRef);
  private readonly requests = new Subject<{ section: Section; page: number }>();
  private readonly details = new Subject<{ section: Section; id: string } | null>();
  private readonly customerLookups = new Subject<{ page: number; search: string } | null>();
  private readonly historyRequests = new Subject<{ id: string; page: number } | null>();
  readonly sections: Section[] = [
    { path: 'customers', label: 'Customers', columns: [{ key: 'firstName', label: 'First name' }, { key: 'lastName', label: 'Last name' }, { key: 'email', label: 'Email' }], detail: true },
    { path: 'vehicles', label: 'Vehicles', columns: [{ key: 'registrationNumber', label: 'Registration' }, { key: 'make', label: 'Make' }, { key: 'model', label: 'Model' }, { key: 'customerName', label: 'Customer' }], detail: true },
    { path: 'service-requests', label: 'Service requests', columns: [{ key: 'requestNumber', label: 'Request' }, { key: 'status', label: 'Status' }], detail: true },
    { path: 'repair-orders', label: 'Repair orders', columns: [{ key: 'orderNumber', label: 'Order' }, { key: 'sourceRequestNumber', label: 'Request' }, { key: 'status', label: 'Status' }], detail: true },
    { path: 'estimates', label: 'Estimates', columns: [{ key: 'estimateNumber', label: 'Estimate' }, { key: 'status', label: 'Status' }], detail: true },
    { path: 'claims', label: 'Claims', columns: [{ key: 'claimNumber', label: 'Claim' }, { key: 'insurer', label: 'Insurer' }, { key: 'status', label: 'Status' }], detail: true },
    { path: 'work-executions', label: 'Work', columns: [{ key: 'orderNumber', label: 'Order' }, { key: 'state', label: 'State' }], detail: true },
    { path: 'inventory', label: 'Inventory', columns: [{ key: 'partId', label: 'Part ID' }, { key: 'locationId', label: 'Location ID' }, { key: 'available', label: 'Available' }], detail: false },
    { path: 'invoices', label: 'Invoices', columns: [{ key: 'number', label: 'Invoice' }, { key: 'state', label: 'State' }, { key: 'outstanding', label: 'Outstanding' }, { key: 'currency', label: 'Currency' }], detail: true },
    { path: 'deliveries', label: 'Deliveries', columns: [{ key: 'orderId', label: 'Order ID' }, { key: 'state', label: 'State' }, { key: 'plannedPickupUtc', label: 'Planned pickup' }], detail: true },
  ];
  readonly section = signal(this.sections[0]);
  readonly page = signal<Page | null>(null);
  readonly detail = signal<string | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly history = signal<string | null>(null);
  readonly historyPage = signal(1);
  readonly historyTotal = signal(0);
  private historyVehicleId = '';
  readonly editing = signal(false);
  readonly deleteId = signal('');
  readonly saving = signal(false);
  readonly savingChanged = output<boolean>();
  customerId = '';
  customer = { firstName: '', lastName: '', email: '', phoneNumber: '' };
  readonly vehicleEditing = signal(false);
  readonly customerPage = signal<Page | null>(null);
  readonly customerOptions = signal<Row[]>([]);
  readonly latestYear = new Date().getUTCFullYear() + 1;
  customerSearch = '';
  vehicleId = '';
  vehicle = { customerId: '', registrationNumber: '', make: '', model: '', year: this.latestYear - 1 };

  constructor() {
    this.requests.pipe(switchMap(({ section, page }) => this.http.get<Page>(`/api/v1/platform/workspace/${section.path}`,
      { params: { pageNumber: page, pageSize: 10 } }).pipe(map(result => ({ result, error: '' })),
      catchError(() => of({ result: null, error: 'Could not load these records. Check your access and try again.' })))),
      takeUntilDestroyed(this.destroy)).subscribe(({ result, error }) => {
        this.page.set(result); this.error.set(error); this.loading.set(false);
      });
    this.details.pipe(switchMap(request => request ? this.http.get<Row>(`/api/v1/platform/workspace/${request.section.path}/${encodeURIComponent(request.id)}`)
      .pipe(map(result => JSON.stringify(result, null, 2)), catchError(() => { this.error.set('Could not load this record.'); return of(null); })) : of(null)),
      takeUntilDestroyed(this.destroy)).subscribe(result => this.detail.set(result));
    this.customerLookups.pipe(switchMap(request => request ? this.http.get<Page>('/api/v1/platform/workspace/customers',
      { params: { pageNumber: request.page, pageSize: 10, search: request.search } }).pipe(
        catchError(() => { this.error.set('Could not find customers.'); return of(null); })) : of(null)),
      takeUntilDestroyed(this.destroy)).subscribe(page => { this.customerPage.set(page); this.customerOptions.set(page?.items ?? []); });
    this.historyRequests.pipe(switchMap(request => request ? this.http.get<Page>(
      `/api/v1/platform/workspace/vehicles/${encodeURIComponent(request.id)}/service-history`,
      { params: { pageNumber: request.page, pageSize: 10 } }).pipe(
        catchError(() => { this.error.set('Could not load service history.'); return of(null); })) : of(null)),
      takeUntilDestroyed(this.destroy)).subscribe(page => {
        this.history.set(page ? JSON.stringify(page.items, null, 2) : null);
        this.historyPage.set(page?.pageNumber ?? 1); this.historyTotal.set(page?.totalCount ?? 0);
      });
    this.load(1);
  }
  open(section: Section): void { if (this.saving()) return; this.editing.set(false); this.vehicleEditing.set(false); this.deleteId.set(''); this.customerLookups.next(null); this.section.set(section); this.load(1); }
  load(page: number): void {
    this.details.next(null); this.closeHistory(); this.page.set(null); this.error.set(''); this.loading.set(true);
    this.requests.next({ section: this.section(), page });
  }
  showDetail(row: Row): void {
    if (typeof row['id'] !== 'string') return;
    this.error.set(''); this.detail.set(null); this.details.next({ section: this.section(), id: row['id'] });
  }
  value(value: unknown): string { return value == null ? '—' : String(value); }
  invoiceState(row: Row): number { return typeof row['state'] === 'number' ? row['state'] : -1; }
  revisionId(row: Row): string {
    const revision = row['currentRevision'];
    return revision && typeof revision === 'object' && 'id' in revision && typeof revision.id === 'string' ? revision.id : '';
  }
  showHistory(row: Row): void {
    if (typeof row['id'] !== 'string') return;
    this.historyVehicleId = row['id']; this.loadHistory(1);
  }
  loadHistory(page: number): void {
    if (!this.historyVehicleId || page < 1) return;
    this.error.set(''); this.history.set(null); this.historyRequests.next({ id: this.historyVehicleId, page });
  }
  closeHistory(): void { this.historyVehicleId = ''; this.historyRequests.next(null); }
  setChildSaving(saving: boolean): void { this.saving.set(saving); this.savingChanged.emit(saving); }
  deleteRecord(): void {
    const id = this.deleteId(); const section = this.section().path;
    if (this.saving() || !id || (section !== 'customers' && section !== 'vehicles')) return;
    this.error.set(''); this.saving.set(true); this.savingChanged.emit(true);
    this.http.get<void>('/api/v1/auth/platform/csrf').pipe(
      switchMap(() => this.http.delete(`/api/v1/platform/workspace/${section}/${encodeURIComponent(id)}`)),
      finalize(() => { this.saving.set(false); this.savingChanged.emit(false); }), takeUntilDestroyed(this.destroy),
    ).subscribe({ next: () => { this.deleteId.set(''); this.load(1); },
      error: () => this.error.set('Could not confirm deletion. Refresh the list before trying again.') });
  }
  newCustomer(): void {
    this.customerId = ''; this.customer = { firstName: '', lastName: '', email: '', phoneNumber: '' }; this.editing.set(true);
  }
  editCustomer(row: Row): void {
    if (typeof row['id'] !== 'string') return;
    this.customerId = row['id'];
    this.customer = { firstName: String(row['firstName'] ?? ''), lastName: String(row['lastName'] ?? ''),
      email: String(row['email'] ?? ''), phoneNumber: String(row['phoneNumber'] ?? '') };
    this.editing.set(true);
  }
  saveCustomer(): void {
    if (this.saving()) return;
    const body = { firstName: this.customer.firstName.trim(), lastName: this.customer.lastName.trim(),
      email: this.customer.email.trim(), phoneNumber: this.customer.phoneNumber.trim() };
    if (Object.values(body).some(value => !value)) { this.error.set('Complete all customer fields.'); return; }
    const id = this.customerId;
    this.error.set(''); this.saving.set(true); this.savingChanged.emit(true);
    this.http.get<void>('/api/v1/auth/platform/csrf').pipe(
      switchMap(() => id ? this.http.put(`/api/v1/platform/workspace/customers/${encodeURIComponent(id)}`, body)
        : this.http.post('/api/v1/platform/workspace/customers', body)),
      finalize(() => { this.saving.set(false); this.savingChanged.emit(false); }),
      takeUntilDestroyed(this.destroy),
    ).subscribe({
      next: () => { this.editing.set(false); this.load(1); },
      error: () => this.error.set('Could not confirm the customer was saved. Refresh the list before trying again.'),
    });
  }
  newVehicle(): void {
    this.vehicleId = ''; this.vehicle = { customerId: '', registrationNumber: '', make: '', model: '', year: this.latestYear - 1 };
    this.customerSearch = ''; this.vehicleEditing.set(true); this.lookupCustomers(1);
  }
  editVehicle(row: Row): void {
    if (typeof row['id'] !== 'string') return;
    this.customerLookups.next(null); this.vehicleId = row['id'];
    this.vehicle = { customerId: String(row['customerId'] ?? ''), registrationNumber: String(row['registrationNumber'] ?? ''),
      make: String(row['make'] ?? ''), model: String(row['model'] ?? ''), year: Number(row['year']) };
    this.vehicleEditing.set(true);
  }
  lookupCustomers(page: number): void {
    this.vehicle.customerId = ''; this.customerPage.set(null); this.customerOptions.set([]);
    this.customerLookups.next({ page, search: this.customerSearch.trim() });
  }
  saveVehicle(): void {
    if (this.saving()) return;
    const body = { registrationNumber: this.vehicle.registrationNumber.trim(), make: this.vehicle.make.trim(),
      model: this.vehicle.model.trim(), year: Number(this.vehicle.year) };
    if (!body.registrationNumber || !body.make || !body.model || !Number.isInteger(body.year) || body.year < 1900 || body.year > this.latestYear ||
      (!this.vehicleId && !this.vehicle.customerId)) { this.error.set('Complete all vehicle fields.'); return; }
    const id = this.vehicleId;
    this.error.set(''); this.saving.set(true); this.savingChanged.emit(true);
    this.http.get<void>('/api/v1/auth/platform/csrf').pipe(
      switchMap(() => id ? this.http.put(`/api/v1/platform/workspace/vehicles/${encodeURIComponent(id)}`, body)
        : this.http.post('/api/v1/platform/workspace/vehicles', { ...body, customerId: this.vehicle.customerId })),
      finalize(() => { this.saving.set(false); this.savingChanged.emit(false); }), takeUntilDestroyed(this.destroy),
    ).subscribe({ next: () => { this.vehicleEditing.set(false); this.load(1); },
      error: () => this.error.set('Could not confirm the vehicle was saved. Refresh the list before trying again.') });
  }
}
