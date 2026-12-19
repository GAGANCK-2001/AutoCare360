import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { catchError, finalize, from, map, merge, mergeMap, of, Subject, switchMap, takeUntil, timer, toArray } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { CustomerPickerComponent } from '../customers/customer-picker.component';
import { CustomerService } from '../customers/customer.service';
import { VehicleService } from '../vehicles/vehicle.service';
import { VehiclePage } from '../vehicles/vehicle.models';
import { appointmentLabel, CreateRequest, Intake, priorities, RequestStatus, ServiceRequest, ServiceRequestPage,
  ServiceRequestQuery, sources, statuses, types, units } from './service-request.models';
import { ServiceRequestService } from './service-request.service';

const defaults = { search: '', status: '', type: '', source: '', priority: '', sortBy: 'createdAtUtc',
  sortDirection: 'desc', pageSize: 10, appointmentFromUtc: '', appointmentToUtc: '' } as const;
const guid = /^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i;

@Component({
  selector: 'app-service-requests',
  imports: [ReactiveFormsModule, CustomerPickerComponent],
  templateUrl: './service-requests.component.html',
  styleUrls: ['../customers/customers.component.css', './service-requests.component.css'],
})
export class ServiceRequestsComponent {
  readonly auth = inject(AuthService);
  private readonly api = inject(ServiceRequestService);
  private readonly vehicles = inject(VehicleService);
  private readonly customers = inject(CustomerService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly fb = inject(FormBuilder).nonNullable;
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');
  readonly heading = viewChild.required<ElementRef<HTMLHeadingElement>>('heading');
  private readonly requests = new Subject<{ query: ServiceRequestQuery; delay: boolean }>();
  private readonly close = new Subject<void>();
  private readonly vehicleQueries = new Subject<string>();
  private readonly nameQueries = new Subject<ServiceRequest[]>();
  private readonly namesCache = new Map<string, { customer: string; vehicle: string }>();
  readonly names = signal<Record<string, { customer: string; vehicle: string }>>({});
  private last?: ServiceRequestQuery;
  readonly statuses = statuses; readonly types = types; readonly sources = sources;
  readonly priorities = priorities; readonly units = units; readonly appointmentLabel = appointmentLabel;
  readonly customerFilter = signal('');
  readonly vehicleFilter = signal('');
  readonly filters = this.fb.group({ ...defaults,
    search: this.fb.control<string>(''),
    status: this.fb.control<ServiceRequestQuery['status']>(''),
    type: this.fb.control<ServiceRequestQuery['type']>(''),
    source: this.fb.control<ServiceRequestQuery['source']>(''),
    priority: this.fb.control<ServiceRequestQuery['priority']>(''),
    sortBy: this.fb.control<ServiceRequestQuery['sortBy']>('createdAtUtc'),
    sortDirection: this.fb.control<'asc' | 'desc'>('desc'),
    pageSize: this.fb.control(10),
    appointmentFromUtc: this.fb.control('', { updateOn: 'blur' }),
    appointmentToUtc: this.fb.control('', { updateOn: 'blur' }),
  });
  readonly form = this.fb.group({
    customerId: ['', Validators.required], vehicleId: ['', Validators.required],
    type: this.fb.control<Intake['type']>('Diagnostic'), source: this.fb.control<Intake['source']>('WalkIn'),
    priority: this.fb.control<Intake['priority']>('Normal'),
    reportedConcerns: ['', [Validators.required, Validators.maxLength(2000), c => String(c.value).trim() ? null : { required: true }]],
    items: ['', Validators.maxLength(4200)], notes: ['', Validators.maxLength(2000)],
    odometer: this.fb.control<number | null>(null, [Validators.min(0), c => c.value === null || Number.isInteger(c.value) ? null : { integer: true }]),
    odometerUnit: this.fb.control<Intake['odometerUnit']>(null),
  });
  readonly command = this.fb.group({
    localAppointment: ['', Validators.required],
    reason: ['', [Validators.required, Validators.maxLength(500), c => String(c.value).trim() ? null : { required: true }]],
  });
  readonly page = signal<ServiceRequestPage | null>(null);
  readonly loading = signal(true); readonly listError = signal(''); readonly notice = signal('');
  readonly mode = signal<'create' | 'edit' | 'details' | 'schedule' | 'check-in' | 'cancel' | 'convert'>('create');
  readonly current = signal<ServiceRequest | null>(null);
  readonly saving = signal(false); readonly ready = signal(false); readonly error = signal('');
  readonly vehiclePage = signal<VehiclePage | null>(null);
  readonly vehicleLoading = signal(false); readonly vehicleError = signal('');
  readonly vehicleSearch = signal(''); readonly vehiclePageNumber = signal(1);
  readonly ownerName = signal(''); readonly vehicleName = signal('');
  readonly selectedVehicle = signal('');
  readonly conversionConflict = signal(false);
  private readonly customerConfirmed = signal(false);
  private readonly vehicleConfirmed = signal(false);
  readonly conversionContextReady = computed(() => this.customerConfirmed() && this.vehicleConfirmed());
  readonly checkedIn = computed(() => this.current()?.status === 'CheckedIn');
  readonly first = computed(() => { const p = this.page(); return p?.items.length ? (p.pageNumber - 1) * p.pageSize + 1 : 0; });
  private key = '';
  private fingerprint = '';
  private readonly conversionKeys = new Map<string, string>();

  constructor() {
    this.requests.pipe(switchMap(({ query, delay }) => {
      this.loading.set(true); this.listError.set('');
      return (delay ? timer(300) : of(0)).pipe(switchMap(() => this.api.list(query)),
        map(page => ({ page, error: '' })), catchError(e => of({ page: null, error: this.message(e) })));
    }), takeUntilDestroyed()).subscribe(({ page, error }) => {
      if (page && !page.items.length && page.pageNumber > Math.max(1, page.totalPages)) {
        this.load(Math.max(1, page.totalPages), false, true); return;
      }
      this.page.set(page); this.listError.set(error); this.loading.set(false);
      this.names.set({}); this.nameQueries.next(page?.items ?? []);
    });
    merge(this.filters.controls.search.valueChanges).pipe(takeUntilDestroyed()).subscribe(() => this.load(1, true));
    const c = this.filters.controls;
    merge(c.status.valueChanges, c.type.valueChanges, c.source.valueChanges, c.priority.valueChanges,
      c.sortBy.valueChanges, c.sortDirection.valueChanges, c.pageSize.valueChanges,
      c.appointmentFromUtc.valueChanges, c.appointmentToUtc.valueChanges)
      .pipe(takeUntilDestroyed()).subscribe(() => this.load(1));
    this.form.controls.customerId.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => {
      this.form.controls.vehicleId.setValue('');
      this.vehicleSearch.set(''); this.vehiclePageNumber.set(1); this.selectedVehicle.set(''); this.vehicleName.set('');
      this.loadVehicles();
    });
    this.nameQueries.pipe(switchMap(rows => from([...new Set(rows.map(row => row.vehicleId))]).pipe(
      mergeMap(id => {
        const cached = this.namesCache.get(id);
        if (cached) return of({ id, ...cached });
        if (!this.auth.can('vehicles.read')) return of({ id, customer: 'Customer reference', vehicle: 'Vehicle reference' });
        return this.vehicles.get(id).pipe(map(v => {
          const names = { customer: v.customerName, vehicle: v.registrationNumber + ' · ' + v.make + ' ' + v.model };
          this.namesCache.set(id, names); return { id, ...names };
        }), catchError(() => of({ id, customer: 'Customer unavailable', vehicle: 'Vehicle unavailable' })));
      }, 4), toArray(),
    )), takeUntilDestroyed()).subscribe(entries => this.names.set(Object.fromEntries(entries.map(e => [e.id, e]))));
    this.vehicleQueries.pipe(switchMap(owner => {
      this.vehiclePage.set(null); this.vehicleError.set('');
      if (!owner) { this.vehicleLoading.set(false); return of(null); }
      this.vehicleLoading.set(true);
      return timer(250).pipe(switchMap(() => this.vehicles.list({ customerId: owner, search: this.vehicleSearch().trim(),
        make: '', model: '', year: null, sortBy: 'registrationNumber', sortDirection: 'asc',
        pageNumber: this.vehiclePageNumber(), pageSize: 10 })),
        catchError(e => { this.vehicleError.set(this.message(e)); return of(null); }));
    }), takeUntilDestroyed()).subscribe(page => { this.vehiclePage.set(page); this.vehicleLoading.set(false); });
    this.route.queryParamMap.pipe(takeUntilDestroyed()).subscribe(params => {
      const customer = params.get('customerId') ?? ''; const vehicle = params.get('vehicleId') ?? '';
      this.customerFilter.set(guid.test(customer) ? customer : '');
      this.vehicleFilter.set(guid.test(vehicle) ? vehicle : '');
      this.load(1);
    });
  }

  load(pageNumber = this.last?.pageNumber ?? 1, delay = false, force = false): void {
    const raw = this.filters.getRawValue();
    const query: ServiceRequestQuery = { ...raw, search: raw.search.trim(), pageNumber,
      customerId: this.customerFilter(), vehicleId: this.vehicleFilter() };
    if (!force && JSON.stringify(query) === JSON.stringify(this.last)) return;
    this.last = query; this.requests.next({ query, delay });
  }
  resetFilters(): void {
    this.filters.reset({ ...defaults, status: '', type: '', source: '', priority: '' }, { emitEvent: false });
    if (this.customerFilter() || this.vehicleFilter()) {
      void this.router.navigate([], { relativeTo: this.route, queryParams: { customerId: null, vehicleId: null }, queryParamsHandling: 'merge' });
    } else this.load(1);
  }
  private loadVehicles(): void { this.vehicleQueries.next(this.form.controls.customerId.value); }
  searchVehicles(value: string): void {
    this.vehicleSearch.set(value); this.vehiclePageNumber.set(1); this.loadVehicles();
  }
  vehiclePageMove(page: number): void { this.vehiclePageNumber.set(page); this.loadVehicles(); }
  chooseVehicle(id: string, label: string): void { this.form.controls.vehicleId.setValue(id); this.selectedVehicle.set(id); this.vehicleName.set(label); }
  clearVehicle(): void { this.form.controls.vehicleId.setValue(''); this.selectedVehicle.set(''); this.vehicleName.set(''); }
  open(mode: 'create' | 'edit' | 'details' | 'schedule' | 'check-in' | 'cancel' | 'convert', row?: ServiceRequest): void {
    const permission = mode === 'convert' ? '' : mode === 'create' || mode === 'edit' ? 'write' : mode;
    if (mode === 'convert' && (!this.auth.can('repair-orders.convert') || row?.status !== 'CheckedIn')) return;
    if (mode !== 'convert' && !this.auth.can('service-requests.' + (mode === 'details' ? 'read' : permission))) return;

    this.conversionConflict.set(false);
    this.close.next(); this.mode.set(mode); this.current.set(row ?? null); this.error.set('');
    this.ready.set(mode === 'create'); this.ownerName.set(''); this.vehicleName.set('');
    this.key = crypto.randomUUID(); this.fingerprint = '';
    this.command.reset();
    this.form.reset({ customerId: this.customerFilter(), vehicleId: '', type: 'Diagnostic', source: 'WalkIn',
      priority: 'Normal', reportedConcerns: '', items: '', notes: '', odometer: null, odometerUnit: null }, { emitEvent: false });
    for (const control of [this.form.controls.type, this.form.controls.source, this.form.controls.priority]) control.enable({ emitEvent: false });
    this.selectedVehicle.set(''); this.vehicleSearch.set(''); this.vehiclePageNumber.set(1);
    this.dialog().nativeElement.showModal();
    if (!row) { this.loadVehicles(); return; }
    this.api.get(row.id).pipe(takeUntil(this.close), takeUntilDestroyed(this.destroy)).subscribe({
      next: current => {
        this.current.set(current);
        if (mode === 'convert' && current.status !== 'CheckedIn') {
          this.conversionConflict.set(true);
          this.error.set('This request is no longer eligible for conversion. Close and reload the workspace.'); return;
        }
        if (mode !== 'details' && mode !== 'create' && mode !== 'convert' && !this.allowed(mode, current.status)) {
          this.error.set('This action is no longer available. Close and reload the request.'); return;
        }
        if (mode === 'convert') this.key = this.conversionKey(current);
        this.ready.set(true);
        this.form.reset({ ...current.details, customerId: current.customerId, vehicleId: current.vehicleId,
          items: current.details.items.join('\n'), notes: current.details.notes ?? '' }, { emitEvent: false });
        for (const control of [this.form.controls.type, this.form.controls.source, this.form.controls.priority]) {
          if (current.status === 'CheckedIn' && mode === 'edit') control.disable({ emitEvent: false });
          else control.enable({ emitEvent: false });
        }
        this.resolveNames(current);
        if (mode === 'schedule' && current.appointmentUtc && current.appointmentTimeZone)
          this.command.controls.localAppointment.setValue(this.localInput(current.appointmentUtc, current.appointmentTimeZone));
      },
      error: e => this.error.set(this.message(e)),
    });
  }
  private resolveNames(row: ServiceRequest): void {
    this.customerConfirmed.set(false); this.vehicleConfirmed.set(false);
    this.ownerName.set('Loading customer…'); this.vehicleName.set('Loading vehicle…');
    if (!this.auth.can('customers.read')) { this.ownerName.set(row.customerId); this.customerConfirmed.set(true); }
    else this.customers.get(row.customerId).pipe(takeUntil(this.close), takeUntilDestroyed(this.destroy)).subscribe({
      next: c => { this.ownerName.set(c.firstName + ' ' + c.lastName); this.customerConfirmed.set(true); }, error: () => this.ownerName.set('Customer unavailable'),
    });
    if (!this.auth.can('vehicles.read')) { this.vehicleName.set(row.vehicleId); this.vehicleConfirmed.set(true); }
    else this.vehicles.get(row.vehicleId).pipe(takeUntil(this.close), takeUntilDestroyed(this.destroy)).subscribe({
      next: v => { this.vehicleName.set(v.registrationNumber + ' · ' + v.make + ' ' + v.model); this.vehicleConfirmed.set(true); },
      error: () => this.vehicleName.set('Vehicle unavailable'),
    });
  }
  dismiss(): void {
    if (this.saving()) return;
    this.close.next(); this.vehicleQueries.next(''); this.dialog().nativeElement.close();
  }
  submit(): void {
    if (!this.ready() || this.saving()) return;
    const mode = this.mode(); const row = this.current(); const raw = this.form.getRawValue();
    const details: Intake = { type: raw.type, source: raw.source, priority: raw.priority,
      reportedConcerns: raw.reportedConcerns.trim(), items: raw.items.split('\n').map(x => x.trim()).filter(Boolean),
      notes: raw.notes.trim() || null, odometer: raw.odometer, odometerUnit: raw.odometerUnit };
    if (mode === 'create' || mode === 'edit') {
      this.form.markAllAsTouched();
      if (this.form.invalid || details.items.length > 20 || details.items.some(x => x.length > 200) ||
        (details.odometer === null) !== (details.odometerUnit === null)) {
        this.error.set('Check required fields, item lengths and odometer units.'); return;
      }
    } else {
      this.command.markAllAsTouched();
      if (mode === 'details' || mode === 'schedule' && !this.command.controls.localAppointment.value ||
        mode === 'cancel' && this.command.controls.reason.invalid) {
        this.error.set('Enter the required information.'); return;
      }
    }
    let operation;
    if (mode === 'create') {
      const body: CreateRequest = { ...details, customerId: raw.customerId, vehicleId: raw.vehicleId };
      const fingerprint = JSON.stringify(body);
      if (this.fingerprint && this.fingerprint !== fingerprint) this.key = crypto.randomUUID();
      this.fingerprint = fingerprint;
      operation = this.api.create(body, this.key);
    } else if (!row) return;
    else if (mode === 'edit') operation = this.api.update(row.id, { ...details, version: row.version });
    else if (mode === 'schedule') operation = this.api.schedule(row.id, row.version, this.command.controls.localAppointment.value);
    else if (mode === 'check-in') operation = this.api.checkIn(row.id, row.version);
    else if (mode === 'cancel') operation = this.api.cancel(row.id, row.version, this.command.controls.reason.value.trim());
    else if (mode === 'convert') {
      if (!this.conversionContextReady() || this.conversionConflict() || row.status !== 'CheckedIn' || !this.auth.can('repair-orders.convert')) return;
      this.convert(row); return;
    }
    else return;
    this.saving.set(true); this.error.set('');
    operation.pipe(takeUntilDestroyed(this.destroy), finalize(() => this.saving.set(false))).subscribe({
      next: () => {
        this.close.next(); this.dialog().nativeElement.close(); this.notice.set('Service request saved.');
        this.load(mode === 'create' ? 1 : undefined, false, true);
      },
      error: e => {
        this.error.set(this.message(e));
        if (e instanceof HttpErrorResponse && e.status === 400) {
          for (const name of Object.keys(e.error?.errors ?? {})) {
            const key = name.split('.').at(-1)?.toLowerCase();
            const control = Object.entries(this.form.controls).find(([k]) => k.toLowerCase() === key)?.[1];
            if (control) { control.setErrors({ server: true }); control.markAsTouched(); }
          }
        }
      },
    });
  }
  private conversionKey(row: ServiceRequest): string {
    const fingerprint = row.id + ':' + row.version;
    let key = this.conversionKeys.get(fingerprint);
    if (!key) { key = crypto.randomUUID(); this.conversionKeys.set(fingerprint, key); }
    return key;
  }
  private convert(row: ServiceRequest): void {
    this.saving.set(true); this.error.set('');
    this.api.convert(row.id, row.version, this.key).pipe(takeUntil(this.close), takeUntilDestroyed(this.destroy),
      finalize(() => this.saving.set(false))).subscribe({
      next: order => {
        this.conversionKeys.delete(row.id + ':' + row.version);
        this.close.next(); this.dialog().nativeElement.close();
        this.notice.set('Repair order ' + order.orderNumber + ' created.');
        this.load(undefined, false, true);
        if (this.auth.can('repair-orders.read')) void this.router.navigate(['/repair-orders'], { queryParams: { orderId: order.id } });
      },
      error: e => {
        const status = e instanceof HttpErrorResponse ? e.status : -1;
        if (status === 409 || status === 404) {
          this.conversionConflict.set(true);
          this.error.set(status === 409 ? 'The request changed or was already converted. Refresh its state before taking further action.'
            : 'This request is no longer available in this workspace.');
        } else if (status === 400) {
          this.conversionConflict.set(true);
          this.error.set('Conversion could not be validated. Refresh the request before retrying.');
        }
        else if (status === 403) this.error.set('You do not have permission to convert this request.');
        else this.error.set('The outcome could not be confirmed. Retry this same conversion safely with the same key.');
      },
    });
  }
  refreshConversion(): void {
    const row = this.current();
    if (!row || this.saving()) return;
    this.saving.set(true);
    this.api.get(row.id).pipe(takeUntil(this.close), takeUntilDestroyed(this.destroy), finalize(() => this.saving.set(false))).subscribe({
      next: current => {
        this.current.set(current);
        if (current.status === 'CheckedIn') {
          this.key = this.conversionKey(current); this.conversionConflict.set(false);
          this.error.set('The request was refreshed. Review it before confirming conversion.');
        } else {
          this.conversionConflict.set(true);
          this.error.set('This request is now ' + current.status + '. No new conversion can be submitted.');
        }
      },
      error: e => this.error.set(this.message(e)),
    });
  }
  allowed(mode: 'edit' | 'schedule' | 'check-in' | 'cancel', status: RequestStatus): boolean {
    if (!this.auth.can('service-requests.' + (mode === 'edit' ? 'write' : mode))) return false;
    if (status === 'Cancelled' || status === 'Converted') return false;
    return mode === 'schedule' || mode === 'check-in' ? status === 'New' || status === 'Scheduled' : true;
  }
  private localInput(utc: string, zone: string): string {
    try {
      const date = new Date(/[zZ]|[+-]\d\d:\d\d$/.test(utc) ? utc : utc + 'Z');
      const parts = new Intl.DateTimeFormat('sv-SE', { timeZone: zone, year: 'numeric', month: '2-digit', day: '2-digit',
        hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }).format(date);
      return parts.replace(' ', 'T');
    } catch { return ''; }
  }
  private message(error: unknown): string {
    const status = error instanceof HttpErrorResponse ? error.status : -1;
    if (status === 0) return 'Cannot reach AutoCare360. Check your connection and retry.';
    if (status === 400) return 'Check the entered values. Appointment times must be valid in the workshop time zone.';
    if (status === 403) return 'You do not have permission for this operation.';
    if (status === 404) return 'The request or selected reference is no longer available in this workspace.';
    if (status === 409) return 'The request changed or this action is no longer valid. Close and reload before retrying. Your input remains here.';
    return 'Service requests are temporarily unavailable. Try again.';
  }
}
