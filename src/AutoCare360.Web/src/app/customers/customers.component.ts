import { AuthService } from '../auth/auth.service';
import { HttpErrorResponse } from '@angular/common/http';
import { AfterViewInit, ChangeDetectorRef, Component, DestroyRef, ElementRef, inject, ViewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, ValidatorFn } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  BehaviorSubject, catchError, finalize, map, Observable, of,
  Subject, switchMap, takeUntil, timer,
} from 'rxjs';
import { Customer, CustomerPage, CustomerQuery, CustomerRequest, ProblemDetails } from './customer.models';
import { CustomerService } from './customer.service';

type Field = keyof CustomerRequest;

const textRules = (limit: number, email = false): ValidatorFn => control => {
  const value = String(control.value ?? '').trim();
  if (!value) return { required: true };
  if (value.length > limit) return { maxlength: { requiredLength: limit } };
  return email && !/^[^\s@<>(),;:"\[\]\\]+@[^\s@<>(),;:"\[\]\\]+$/.test(value) ? { email: true } : null;
};

const defaults = {
  search: '', firstName: '', lastName: '', email: '',
  sortBy: 'createdAtUtc', sortDirection: 'desc', pageSize: 10,
} satisfies Omit<CustomerQuery, 'pageNumber'>;

@Component({
  selector: 'app-customers',
  imports: [ReactiveFormsModule, RouterLink],
  templateUrl: './customers.component.html',
  styleUrl: './customers.component.css',
})
export class CustomersComponent implements AfterViewInit {
  readonly auth = inject(AuthService);
  private readonly view = inject(ChangeDetectorRef);
  private readonly api = inject(CustomerService);
  private readonly fb = inject(FormBuilder).nonNullable;
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly editorClosed = new Subject<void>();
  private readonly listing = new BehaviorSubject({ pageNumber: 1, delay: 0 });

  @ViewChild('editor') private editor!: ElementRef<HTMLDialogElement>;
  @ViewChild('deleteDialog') private deleteDialog!: ElementRef<HTMLDialogElement>;
  @ViewChild('pageTitle') private pageTitle!: ElementRef<HTMLHeadingElement>;

  readonly fields: { key: Field; label: string; type: string; autocomplete: string }[] = [
    { key: 'firstName', label: 'First name', type: 'text', autocomplete: 'given-name' },
    { key: 'lastName', label: 'Last name', type: 'text', autocomplete: 'family-name' },
    { key: 'email', label: 'Email', type: 'email', autocomplete: 'email' },
    { key: 'phoneNumber', label: 'Phone number', type: 'tel', autocomplete: 'tel' },
  ];
  readonly filters = this.fb.group({
    ...defaults,
    sortBy: this.fb.control<CustomerQuery['sortBy']>('createdAtUtc'),
    sortDirection: this.fb.control<CustomerQuery['sortDirection']>('desc'),
  });
  private filterKey = this.currentFilterKey();
  readonly form = this.fb.group({
    firstName: ['', textRules(100)], lastName: ['', textRules(100)],
    email: ['', textRules(320, true)], phoneNumber: ['', textRules(30)],
  });

  page?: CustomerPage;
  loading = true;
  listError = '';
  notice = '';
  editingId?: string;
  editLoading = false;
  editReady = false;
  saving = false;
  deleting = false;
  pendingDelete?: Customer;
  formError = '';
  deleteError = '';

  constructor() {
    this.filters.controls.search.valueChanges.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.applyFilters(300));

    const { firstName, lastName, email, sortBy, sortDirection, pageSize } = this.filters.controls;
    const changes: Observable<string | number>[] = [
      firstName.valueChanges, lastName.valueChanges, email.valueChanges,
      sortBy.valueChanges, sortDirection.valueChanges, pageSize.valueChanges,
    ];
    for (const values of changes) {
      values.pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe(() => this.applyFilters());
    }

    this.listing.pipe(
      switchMap(({ pageNumber, delay }) => {
        this.loading = true;
        this.listError = '';
        this.view.markForCheck();
        const query = { ...this.filters.getRawValue(), pageNumber };
        // Switching before the delay also cancels a request already in flight.
        return (delay ? timer(delay) : of(0)).pipe(
          switchMap(() => this.api.list(query)),
          map(page => ({ page, error: '' })),
          catchError(error => of({ page: undefined, error: this.message(error, 'load') })),
        );
      }),
      takeUntilDestroyed(this.destroyRef),
    ).subscribe(({ page, error }) => {
      if (page && !page.items.length && page.pageNumber > Math.max(1, page.totalPages)) {
        this.load(Math.max(1, page.totalPages));
        return;
      }
      this.page = page;
      this.loading = false;
      this.listError = error;
      this.view.markForCheck();
    });
  }

  ngAfterViewInit(): void {
    if (this.route.snapshot.queryParamMap.has('add')) {
      // Open after the view check so the form state can update safely.
      queueMicrotask(() => {
        if (!this.destroyRef.destroyed) this.openEditor();
      });
      void this.router.navigate([], { relativeTo: this.route, queryParams: {}, replaceUrl: true });
    }
  }

  load(pageNumber = this.listing.value.pageNumber, delay = 0): void {
    this.listing.next({ pageNumber, delay });
  }

  resetFilters(): void {
    this.filters.reset(defaults, { emitEvent: false });
    this.applyFilters(0, this.listing.value.pageNumber !== 1);
  }

  get firstVisibleCustomer(): number {
    const page = this.page;
    return page?.items.length ? (page.pageNumber - 1) * page.pageSize + 1 : 0;
  }

  get lastVisibleCustomer(): number {
    const count = this.page?.items.length ?? 0;
    return count ? this.firstVisibleCustomer + count - 1 : 0;
  }

  private applyFilters(delay = 0, resetPage = false): void {
    // Compare the whole normalized form so silent resets also update the comparison baseline.
    const key = this.currentFilterKey();
    if (key === this.filterKey && !resetPage) return;
    this.filterKey = key;
    this.load(1, delay);
  }

  private currentFilterKey(): string {
    const { search, firstName, lastName, email, sortBy, sortDirection, pageSize } = this.filters.getRawValue();
    return JSON.stringify([search.trim(), firstName.trim(), lastName.trim(), email.trim(), sortBy, sortDirection, pageSize]);
  }

  openEditor(customer?: Customer): void {
    if (!this.auth.can('customers.write')) return;
    this.editingId = customer?.id;
    this.form.reset();
    this.form.enable();
    this.formError = '';
    this.editReady = !customer;
    this.editLoading = Boolean(customer);
    this.editor.nativeElement.showModal();
    this.view.markForCheck();
    if (!customer) return;
    this.form.disable();
    this.api.get(customer.id).pipe(
      takeUntil(this.editorClosed),
      takeUntilDestroyed(this.destroyRef),
      finalize(() => { this.editLoading = false; this.view.markForCheck(); }),
    ).subscribe({
      next: current => {
        this.form.reset(current);
        this.form.enable();
        this.editReady = true;
      },
      error: error => this.formError = this.message(error, 'edit'),
    });
  }

  closeEditor(): void {
    if (!this.saving) {
      this.editorClosed.next();
      this.editor.nativeElement.close();
    }
  }

  save(): void {
    if (!this.auth.can('customers.write')) return;
    if (!this.editReady || this.saving) return;
    this.form.markAllAsTouched();
    if (this.form.invalid) return;

    const raw = this.form.getRawValue();
    const request: CustomerRequest = {
      firstName: raw.firstName.trim(), lastName: raw.lastName.trim(),
      email: raw.email.trim(), phoneNumber: raw.phoneNumber.trim(),
    };
    const id = this.editingId;
    this.formError = '';
    this.saving = true;

    const operation: Observable<Customer> = id ? this.api.update(id, request) : this.api.create(request);
    operation.pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => { this.saving = false; this.view.markForCheck(); }),
    ).subscribe({
      next: () => {
        this.editor.nativeElement.close();
        this.notice = id ? 'Customer updated.' : 'Customer added.';
        this.load(id ? undefined : 1);
      },
      error: error => {
        this.formError = this.message(error, 'save');
        if (error instanceof HttpErrorResponse && error.status === 400) {
          this.applyFieldErrors(error.error);
        }
      },
    });
  }

  confirmDelete(customer: Customer): void {
    if (!this.auth.can('customers.delete')) return;
    this.pendingDelete = customer;
    this.deleteError = '';
    this.deleteDialog.nativeElement.showModal();
  }

  closeDelete(): void {
    if (!this.deleting) this.deleteDialog.nativeElement.close();
  }

  deleteCustomer(): void {
    if (!this.auth.can('customers.delete')) return;
    const customer = this.pendingDelete;
    if (!customer || this.deleting) return;
    this.deleteError = '';
    this.deleting = true;
    this.api.delete(customer.id).pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => { this.deleting = false; this.view.markForCheck(); }),
    ).subscribe({
      next: () => {
        this.deleteDialog.nativeElement.close();
        this.pageTitle.nativeElement.focus();
        this.notice = 'Customer deleted.';
        this.load();
      },
      error: error => this.deleteError = this.message(error, 'delete'),
    });
  }

  fieldError(key: Field): string {
    const control = this.form.controls[key];
    if (!control.touched || !control.errors) return '';
    if (control.hasError('server')) return control.getError('server');
    if (control.hasError('required')) return 'This field is required.';
    if (control.hasError('email')) return 'Enter a valid email address.';
    if (control.hasError('maxlength')) return `Use at most ${control.getError('maxlength').requiredLength} characters.`;
    return '';
  }

  private applyFieldErrors(problem: ProblemDetails | null): void {
    for (const key of Object.keys(problem?.errors ?? {})) {
      const name = key.split('.').at(-1)?.toLowerCase();
      const field = this.fields.find(item => item.key.toLowerCase() === name);
      if (!field) continue;
      const control = this.form.controls[field.key];
      control.setErrors({ ...control.errors, server: `Check the ${field.label.toLowerCase()} and try again.` });
      control.markAsTouched();
    }
  }

  private message(error: unknown, action: 'load' | 'edit' | 'save' | 'delete'): string {
    const status = error instanceof HttpErrorResponse ? error.status : -1;
    if (status === 0) return 'Could not reach AutoCare360. Check your connection and try again.';
    if (status === 403) return 'You do not have permission to perform this customer operation.';
    if (status === 429) return 'Too many requests. Try again later.';
    if (status === 503) return 'Customer service is temporarily unavailable. Try again later.';
    if (status === 404 && action !== 'load') return 'This customer no longer exists.';
    if (status === 409 && action === 'delete') return 'This customer cannot be deleted while vehicles are associated with them.';
    if (status === 409 && action === 'save') return 'A customer with this email address already exists.';
    if (status === 400) return 'Check the entered values and try again.';
    if (action === 'load') return 'Could not load customers. Try again.';
    if (action === 'edit') return 'Could not load this customer. Close the form and try again.';
    return action === 'save' ? 'Could not save the customer. Try again.' : 'Could not delete the customer. Try again.';
  }
}
