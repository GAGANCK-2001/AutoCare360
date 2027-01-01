import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Subject, catchError, finalize, of, switchMap } from 'rxjs';

type Row = Record<string, string>;
interface Page { items: Row[]; pageNumber: number; pageSize: number; totalCount: number }
@Component({
  selector: 'app-platform-request-create', imports: [FormsModule],
  template: `
    <button type="button" [disabled]="disabled() || saving()" (click)="begin()">Add service request</button>
    @if (opened()) {
      <form (ngSubmit)="save()" #form="ngForm">
        <h4>New service request</h4>
        <fieldset [disabled]="disabled() || saving()">
        <label>Find customer <input name="search" [(ngModel)]="search"></label>
        <button type="button" (click)="loadCustomers(1)">Search customers</button>
        <label>Customer <select name="customer" required [(ngModel)]="customerId" (ngModelChange)="selectCustomer()">
          <option value="">Select customer</option>
          @for (customer of customers()?.items ?? []; track customer['id']) {
            <option [value]="customer['id']">{{ customer['firstName'] }} {{ customer['lastName'] }} ({{ customer['email'] }})</option>
          }
        </select></label>
        @if (customers(); as page) {
          <span>Customer page {{ page.pageNumber }}; {{ page.totalCount }} total</span>
          <button type="button" [disabled]="page.pageNumber <= 1" (click)="loadCustomers(page.pageNumber - 1)">Previous customers</button>
          <button type="button" [disabled]="page.pageNumber * page.pageSize >= page.totalCount" (click)="loadCustomers(page.pageNumber + 1)">Next customers</button>
        }
        <label>Vehicle <select name="vehicle" required [(ngModel)]="vehicleId">
          <option value="">Select vehicle</option>
          @for (vehicle of vehicles()?.items ?? []; track vehicle['id']) {
            <option [value]="vehicle['id']">{{ vehicle['registrationNumber'] }} — {{ vehicle['make'] }} {{ vehicle['model'] }}</option>
          }
        </select></label>
        @if (vehicles(); as page) {
          <span>Vehicle page {{ page.pageNumber }}; {{ page.totalCount }} total</span>
          <button type="button" [disabled]="page.pageNumber <= 1" (click)="loadVehicles(page.pageNumber - 1)">Previous vehicles</button>
          <button type="button" [disabled]="page.pageNumber * page.pageSize >= page.totalCount" (click)="loadVehicles(page.pageNumber + 1)">Next vehicles</button>
        }
        <label>Type <select name="type" [(ngModel)]="type"><option>Maintenance</option><option>MechanicalRepair</option><option>AccidentRepair</option><option>Diagnostic</option></select></label>
        <label>Source <select name="source" [(ngModel)]="source"><option>WalkIn</option><option>Telephone</option><option>Appointment</option></select></label>
        <label>Priority <select name="priority" [(ngModel)]="priority"><option>Normal</option><option>High</option><option>Urgent</option></select></label>
        <label>Reported concerns <textarea name="concerns" required maxlength="2000" [(ngModel)]="concerns"></textarea></label>
        <label>Notes <textarea name="notes" maxlength="2000" [(ngModel)]="notes"></textarea></label>
        <button type="submit" [disabled]="disabled() || saving() || form.invalid">Create request</button>
        <button type="button" [disabled]="saving()" (click)="close()">Cancel</button>
        </fieldset>
        @if (error()) { <p role="alert">{{ error() }}</p> }
      </form>
    }
  `,
})
export class PlatformRequestCreateComponent {
  private readonly http = inject(HttpClient);
  private readonly destroy = inject(DestroyRef);
  private readonly customerQuery = new Subject<{ page: number; search: string } | null>();
  private readonly vehicleQuery = new Subject<{ page: number; customerId: string } | null>();
  readonly completed = output<void>();
  readonly disabled = input(false);
  readonly savingChanged = output<boolean>();
  readonly opened = signal(false); readonly saving = signal(false); readonly error = signal('');
  readonly customers = signal<Page | null>(null); readonly vehicles = signal<Page | null>(null);
  search = ''; customerId = ''; vehicleId = ''; type = 'Maintenance'; source = 'WalkIn'; priority = 'Normal'; concerns = ''; notes = '';
  private fingerprint = ''; private key = '';
  constructor() {
    this.customerQuery.pipe(switchMap(q => q ? this.http.get<Page>('/api/v1/platform/workspace/customers',
      { params: { pageNumber: q.page, pageSize: 10, search: q.search } }).pipe(catchError(() => { this.error.set('Could not load customers.'); return of(null); })) : of(null)),
      takeUntilDestroyed(this.destroy)).subscribe(page => this.customers.set(page));
    this.vehicleQuery.pipe(switchMap(q => q ? this.http.get<Page>('/api/v1/platform/workspace/vehicles',
      { params: { pageNumber: q.page, pageSize: 10, customerId: q.customerId } }).pipe(catchError(() => { this.error.set('Could not load vehicles.'); return of(null); })) : of(null)),
      takeUntilDestroyed(this.destroy)).subscribe(page => this.vehicles.set(page));
  }
  begin(): void { this.opened.set(true); this.error.set(''); this.loadCustomers(1); }
  close(): void { if (!this.saving()) { this.opened.set(false); this.customerQuery.next(null); this.vehicleQuery.next(null); } }
  loadCustomers(page: number): void {
    this.customerId = ''; this.vehicleId = ''; this.customers.set(null); this.vehicles.set(null); this.vehicleQuery.next(null);
    this.customerQuery.next({ page, search: this.search.trim() });
  }
  selectCustomer(): void { this.vehicleId = ''; this.vehicles.set(null); if (this.customerId) this.loadVehicles(1); else this.vehicleQuery.next(null); }
  loadVehicles(page: number): void { this.vehicleId = ''; this.vehicles.set(null); this.vehicleQuery.next({ page, customerId: this.customerId }); }
  save(): void {
    if (this.disabled() || this.saving()) return;
    const body = { customerId: this.customerId, vehicleId: this.vehicleId, type: this.type, source: this.source, priority: this.priority,
      reportedConcerns: this.concerns.trim(), notes: this.notes.trim() || null, items: [], odometer: null, odometerUnit: null };
    if (!body.customerId || !body.vehicleId || !body.reportedConcerns) { this.error.set('Select a customer and vehicle and enter the concerns.'); return; }
    const fingerprint = JSON.stringify(body);
    if (this.fingerprint !== fingerprint) { this.fingerprint = fingerprint; this.key = crypto.randomUUID(); }
    this.error.set(''); this.saving.set(true); this.savingChanged.emit(true);
    this.http.get<void>('/api/v1/auth/platform/csrf').pipe(switchMap(() => this.http.post('/api/v1/platform/workspace/service-requests', body,
      { headers: { 'Idempotency-Key': this.key } })), finalize(() => { this.saving.set(false); this.savingChanged.emit(false); }),
      takeUntilDestroyed(this.destroy)).subscribe({
        next: () => { this.opened.set(false); this.fingerprint = ''; this.key = ''; this.completed.emit(); },
        error: () => this.error.set('The request could not be confirmed. Retry unchanged to use the same request key.'),
      });
  }
}
