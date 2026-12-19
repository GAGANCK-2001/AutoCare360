import { AuthService } from '../auth/auth.service';
import { HttpErrorResponse } from '@angular/common/http';
import { AfterViewInit, Component, DestroyRef, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, ValidatorFn } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { Subject, catchError, finalize, map, merge, of, switchMap, takeUntil, timer } from 'rxjs';
import { RouterLink } from '@angular/router';
import { CustomerPickerComponent } from '../customers/customer-picker.component';
import { ProblemDetails } from '../customers/customer.models';
import { Vehicle, VehiclePage, VehicleQuery } from './vehicle.models';
import { VehicleService } from './vehicle.service';

const defaults = {
  search: '', customerId: '', make: '', model: '', year: null,
  sortBy: 'createdAtUtc', sortDirection: 'desc', pageSize: 10,
} satisfies Omit<VehicleQuery, 'pageNumber'>;

const textRule = (max: number, uppercase = false): ValidatorFn => control => {
  const text = String(control.value ?? '').trim();
  return !text ? { required: true } : (uppercase ? text.toUpperCase() : text).length > max ? { maxlength: { max } } : null;
};
const guid = /^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i;

@Component({
  selector: 'app-vehicles',
  imports: [ReactiveFormsModule, CustomerPickerComponent, RouterLink],
  templateUrl: './vehicles.component.html',
  styleUrls: ['../customers/customers.component.css', './vehicles.component.css'],
})
export class VehiclesComponent implements AfterViewInit {
  readonly auth = inject(AuthService);
  private readonly api = inject(VehicleService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly fb = inject(FormBuilder).nonNullable;
  private readonly editor = viewChild.required<ElementRef<HTMLDialogElement>>('editor');
  private readonly confirmation = viewChild.required<ElementRef<HTMLDialogElement>>('confirmation');
  readonly heading = viewChild.required<ElementRef<HTMLHeadingElement>>('heading');
  private readonly editorClosed = new Subject<void>();
  private readonly queries = new Subject<{ query: VehicleQuery; debounce: boolean }>();
  private lastQuery?: VehicleQuery;
  private viewReady = false;

  readonly maximumYear = new Date().getUTCFullYear() + 1;
  readonly customerId = signal('');
  readonly filters = this.fb.group({
    search: '', make: '', model: '', year: this.fb.control<number | null>(null),
    sortBy: this.fb.control<VehicleQuery['sortBy']>(defaults.sortBy),
    sortDirection: this.fb.control<VehicleQuery['sortDirection']>(defaults.sortDirection),
    pageSize: defaults.pageSize,
  });
  readonly form = this.fb.group({
    customerId: ['', textRule(36)],
    registrationNumber: ['', textRule(20, true)],
    make: ['', textRule(100)],
    model: ['', textRule(100)],
    year: this.fb.control<number | null>(null, control => control.value === null ? { required: true } :
      this.validYear(control.value) ? null : { year: true }),
  });
  readonly textFields = [
    { key: 'registrationNumber', label: 'Registration number' },
    { key: 'make', label: 'Make' },
    { key: 'model', label: 'Model' },
  ] as const;
  readonly page = signal<VehiclePage | undefined>(undefined);
  readonly firstVisible = computed(() => {
    const page = this.page();
    return page?.items.length ? (page.pageNumber - 1) * page.pageSize + 1 : 0;
  });
  readonly lastVisible = computed(() => Math.max(0, this.firstVisible() + (this.page()?.items.length ?? 0) - 1));
  readonly loading = signal(true);
  readonly listError = signal('');
  readonly filterError = signal('');
  readonly notice = signal('');
  readonly editingId = signal('');
  readonly owner = signal('');
  readonly editReady = signal(false);
  readonly editLoading = signal(false);
  readonly saving = signal(false);
  readonly formError = signal('');
  readonly pendingDelete = signal<Vehicle | null>(null);
  readonly deleting = signal(false);
  readonly deleteError = signal('');

  constructor() {
    this.queries.pipe(
      switchMap(({ query, debounce }) => {
        this.listError.set('');
        if (query.year !== null && !this.validYear(query.year)) {
          this.filterError.set(this.yearMessage());
          this.loading.set(false);
          return of({ page: undefined, error: '' });
        }
        this.filterError.set('');
        this.loading.set(true);
        return (debounce ? timer(300) : of(0)).pipe(
          switchMap(() => this.api.list(query)),
          map(page => ({ page, error: '' })),
          catchError(error => of({ page: undefined, error: this.message(error, 'list') })),
        );
      }),
      takeUntilDestroyed(),
    ).subscribe(({ page, error }) => {
      if (page && !page.items.length && page.pageNumber > Math.max(1, page.totalPages)) {
        this.load(Math.max(1, page.totalPages));
        return;
      }
      this.page.set(page);
      this.listError.set(error);
      this.loading.set(false);
    });

    const { search, make, model, year, sortBy, sortDirection, pageSize } = this.filters.controls;
    merge(search.valueChanges, make.valueChanges, model.valueChanges, year.valueChanges)
      .pipe(takeUntilDestroyed()).subscribe(() => this.load(1, true));
    merge(sortBy.valueChanges, sortDirection.valueChanges, pageSize.valueChanges)
      .pipe(takeUntilDestroyed()).subscribe(() => this.load(1));
    this.route.queryParamMap.pipe(takeUntilDestroyed()).subscribe(params => {
      const id = params.get('customerId') ?? '';
      this.customerId.set(guid.test(id) && id !== '00000000-0000-0000-0000-000000000000' ? id.toLowerCase() : '');
      this.load(1);
      if (this.viewReady && params.has('add')) this.consumeAdd();
    });
  }

  ngAfterViewInit(): void {
    this.viewReady = true;
    if (this.route.snapshot.queryParamMap.has('add')) this.consumeAdd();
  }

  private consumeAdd(): void {
    queueMicrotask(() => {
      if (this.destroy.destroyed || !this.route.snapshot.queryParamMap.has('add')) return;
      if (!this.editor().nativeElement.open) this.openEditor();
      void this.router.navigate([], {
        relativeTo: this.route, queryParams: { add: null }, queryParamsHandling: 'merge', replaceUrl: true,
      });
    });
  }

  load(pageNumber = this.lastQuery?.pageNumber ?? 1, debounce = false, force = false): void {
    const raw = this.filters.getRawValue();
    const query: VehicleQuery = {
      ...raw, search: raw.search.trim(), make: raw.make.trim(), model: raw.model.trim(),
      customerId: this.customerId(), pageNumber,
    };
    if (!force && JSON.stringify(query) === JSON.stringify(this.lastQuery)) return;
    this.lastQuery = query;
    this.queries.next({ query, debounce });
  }

  selectCustomer(id: string): void {
    void this.router.navigate([], {
      relativeTo: this.route, queryParams: { customerId: id || null }, queryParamsHandling: 'merge',
    });
  }

  resetFilters(): void {
    const { customerId, ...filters } = defaults;
    this.filters.reset(filters, { emitEvent: false });
    if (this.customerId()) this.selectCustomer(customerId);
    else this.load(1);
  }

  yearMessage(): string {
    return 'Enter a whole year from 1900 to ' + this.maximumYear + '.';
  }

  private validYear(value: number): boolean {
    return Number.isInteger(value) && value >= 1900 && value <= this.maximumYear;
  }

  openEditor(vehicle?: Vehicle): void {
    if (!this.auth.can('vehicles.write') || !this.auth.can('customers.read')) return;
    this.editingId.set(vehicle?.id ?? '');
    this.owner.set(vehicle?.customerName ?? '');
    this.form.reset({ customerId: vehicle?.customerId ?? this.customerId() });
    this.formError.set('');
    this.editReady.set(!vehicle);
    this.editLoading.set(!!vehicle);
    this.editor().nativeElement.showModal();
    if (!vehicle) return;

    this.api.get(vehicle.id).pipe(
      takeUntil(this.editorClosed), takeUntilDestroyed(this.destroy),
      finalize(() => this.editLoading.set(false)),
    ).subscribe({
      next: current => {
        this.owner.set(current.customerName);
        this.form.reset(current);
        this.editReady.set(true);
      },
      error: error => this.formError.set(this.message(error, 'edit')),
    });
  }

  closeEditor(): void {
    if (this.saving()) return;
    this.editorClosed.next();
    this.editor().nativeElement.close();
  }

  save(): void {
    if (!this.auth.can('vehicles.write') || !this.auth.can('customers.read')) return;
    if (!this.editReady() || this.saving()) return;
    this.form.markAllAsTouched();
    const { customerId, registrationNumber, make, model, year } = this.form.getRawValue();
    if (this.form.invalid || year === null) return;

    const details = { registrationNumber: registrationNumber.trim().toUpperCase(), make: make.trim(), model: model.trim(), year };
    const id = this.editingId();
    this.formError.set('');
    this.saving.set(true);
    (id ? this.api.update(id, details) : this.api.create({ ...details, customerId })).pipe(
      takeUntilDestroyed(this.destroy), finalize(() => this.saving.set(false)),
    ).subscribe({
      next: () => {
        this.editor().nativeElement.close();
        this.notice.set(id ? 'Vehicle updated.' : 'Vehicle registered.');
        this.load(id ? undefined : 1, false, true);
      },
      error: error => {
        this.formError.set(this.message(error, id ? 'update' : 'create'));
        if (error instanceof HttpErrorResponse && error.status === 400) this.applyFieldErrors(error.error);
      },
    });
  }

  fieldError(key: keyof typeof this.form.controls): string {
    const control = this.form.controls[key];
    if (!control.touched || !control.errors) return '';
    if (control.hasError('server')) return 'Check this field and try again.';
    if (control.hasError('required')) return key === 'customerId' ? 'Select an existing customer.' : 'This field is required.';
    if (control.hasError('maxlength')) return 'Use at most ' + control.getError('maxlength').max + ' characters.';
    return this.yearMessage();
  }

  private applyFieldErrors(problem: ProblemDetails | null): void {
    for (const key of Object.keys(problem?.errors ?? {})) {
      const name = key.split('.').at(-1)?.toLowerCase();
      const field = (Object.keys(this.form.controls) as (keyof typeof this.form.controls)[])
        .find(candidate => candidate.toLowerCase() === name);
      if (!field) continue;
      const control = this.form.controls[field];
      control.setErrors({ ...control.errors, server: true });
    }
  }

  confirmDelete(vehicle: Vehicle): void {
    if (!this.auth.can('vehicles.delete')) return;
    this.pendingDelete.set(vehicle);
    this.deleteError.set('');
    this.confirmation().nativeElement.showModal();
  }

  closeDelete(): void {
    if (!this.deleting()) this.confirmation().nativeElement.close();
  }

  deleteVehicle(): void {
    if (!this.auth.can('vehicles.delete')) return;
    const vehicle = this.pendingDelete();
    if (!vehicle || this.deleting()) return;
    this.deleting.set(true);
    this.deleteError.set('');
    this.api.delete(vehicle.id).pipe(
      takeUntilDestroyed(this.destroy), finalize(() => this.deleting.set(false)),
    ).subscribe({
      next: () => {
        this.confirmation().nativeElement.close();
        this.heading().nativeElement.focus();
        this.notice.set('Vehicle deleted.');
        this.load(undefined, false, true);
      },
      error: error => this.deleteError.set(this.message(error, 'delete')),
    });
  }

  private message(error: unknown, action: 'list' | 'edit' | 'create' | 'update' | 'delete'): string {
    const status = error instanceof HttpErrorResponse ? error.status : -1;
    if (status === 0) return 'Could not reach AutoCare360. Check your connection and try again.';
    if (status === 403) return 'You do not have permission to perform this vehicle operation.';
    if (status === 429) return 'Too many requests. Try again later.';
    if (status === 503) return 'Vehicle service is temporarily unavailable. Try again later.';
    if (status === 400) return 'Check the entered values and try again.';
    if (status === 404 && action !== 'list') return action === 'create'
      ? 'The selected customer no longer exists. Select another customer.'
      : 'This vehicle no longer exists.';
    if (status === 409 && (action === 'create' || action === 'update'))
      return 'A vehicle with this registration number already exists.';
    return {
      list: 'Could not load vehicles. Try again.',
      edit: 'Could not load this vehicle. Close the form and try again.',
      create: 'Could not register the vehicle. Try again.',
      update: 'Could not update the vehicle. Try again.',
      delete: 'Could not delete the vehicle. Try again.',
    }[action];
  }
}
