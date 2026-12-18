import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, input, model, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, distinctUntilChanged, map, of, startWith, switchMap, timer } from 'rxjs';
import { Customer } from './customer.models';
import { CustomerService } from './customer.service';

@Component({
  selector: 'app-customer-picker',
  imports: [RouterLink],
  templateUrl: './customer-picker.component.html',
  styleUrl: './customer-picker.component.css',
})
export class CustomerPickerComponent {
  private readonly customers = inject(CustomerService);
  readonly label = input.required<string>();
  readonly invalid = input(false);
  readonly disabled = input(false);
  readonly customerId = model('');
  readonly query = signal('');
  readonly pageNumber = signal(1);
  private readonly retry = signal(0);
  private readonly chosen = signal<Customer | null>(null);

  private readonly lookup = computed(() => ({
    id: this.customerId(), chosen: this.chosen(), retry: this.retry(),
  }));

  readonly selection = toSignal(toObservable(this.lookup).pipe(
    switchMap(({ id, chosen }) => {
      if (!id) return of({ label: '', error: '' });
      if (chosen?.id === id) return of({ label: this.name(chosen), error: '' });
      return this.customers.get(id).pipe(
        map(customer => ({ label: this.name(customer), error: '' })),
        startWith({ label: 'Loading selected customer…', error: '' }),
        catchError((error: HttpErrorResponse) => of({
          label: '',
          error: error.status === 404 ? 'The selected customer no longer exists.' : 'Could not load the selected customer.',
        })),
      );
    }),
  ), { initialValue: { label: '', error: '' } });

  private readonly request = computed(() => ({ search: this.query().trim(), page: this.pageNumber(), retry: this.retry() }));
  readonly results = toSignal(toObservable(this.request).pipe(
    distinctUntilChanged((a, b) => a.search === b.search && a.page === b.page && a.retry === b.retry),
    switchMap(({ search, page }) => {
      if (!search) return of({ page: null, loading: false, error: '' });
      return timer(300).pipe(
        switchMap(() => this.customers.list({
          search, pageNumber: page, pageSize: 5, firstName: '', lastName: '', email: '',
          sortBy: 'firstName', sortDirection: 'asc',
        })),
        map(result => ({ page: result, loading: false, error: '' })),
        startWith({ page: null, loading: true, error: '' }),
        catchError(() => of({ page: null, loading: false, error: 'Could not search customers.' })),
      );
    }),
  ), { initialValue: { page: null, loading: false, error: '' } });

  search(value: string): void {
    if (value.trim() !== this.query().trim()) this.pageNumber.set(1);
    this.query.set(value);
  }

  choose(customer: Customer): void {
    this.chosen.set(customer);
    this.customerId.set(customer.id);
    this.search('');
  }

  clear(): void {
    this.customerId.set('');
    this.chosen.set(null);
    this.search('');
  }

  retryLookup(): void {
    this.retry.update(value => value + 1);
  }

  name(customer: Customer): string {
    return customer.firstName + ' ' + customer.lastName;
  }
}
