import { DatePipe } from '@angular/common';
import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { catchError, EMPTY, finalize, map, Subject, switchMap, takeUntil } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { VehicleService } from '../vehicles/vehicle.service';
import { Vehicle } from '../vehicles/vehicle.models';
import { HistoryPage, HistoryService, historyError } from './history.service';

type VehicleChoice = Pick<Vehicle, 'id' | 'registrationNumber' | 'make' | 'model'>;
@Component({
  selector: 'app-history-workspace',
  imports: [DatePipe, ReactiveFormsModule, RouterLink],
  templateUrl: './history-workspace.component.html',
  styleUrls: ['../customers/customers.component.css', './history-workspace.component.css'],
})
export class HistoryWorkspaceComponent {
  readonly auth = inject(AuthService);
  private readonly api = inject(HistoryService);
  private readonly vehicles = inject(VehicleService);
  private readonly destroy = inject(DestroyRef);
  private readonly reads = new Subject<{ id: string; page: number; size: number } | null>();
  private readonly lookups = new Subject<{ search: string; page: number }>();
  readonly search = new FormControl('', { nonNullable: true });
  private readonly vehiclePage = signal<VehicleChoice[]>([]);
  readonly filter = signal('');
  readonly choices = computed(() => this.vehiclePage().filter(v => v.registrationNumber.toUpperCase().includes(this.filter().toUpperCase())));
  readonly lookupPage = signal(1);
  readonly lookupTotal = signal(0);
  readonly lookupLoading = signal(false);
  readonly lookupError = signal('');
  readonly selected = signal<VehicleChoice | null>(null);
  readonly history = signal<HistoryPage | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly size = signal(10);

  constructor() {
    this.reads.pipe(switchMap(q => {
      this.history.set(null); this.error.set('');
      if (!q) { this.loading.set(false); return EMPTY; }
      this.loading.set(true);
      return this.api.read(q.id, q.page, q.size).pipe(
        catchError(e => { this.error.set(historyError(e)); return EMPTY; }),
        finalize(() => this.loading.set(false)));
    }), takeUntilDestroyed(this.destroy)).subscribe(p => this.history.set(p));

    this.lookups.pipe(switchMap(q => {
      this.vehiclePage.set([]); this.lookupError.set(''); this.lookupLoading.set(true);
      return this.vehicles.list({ search: '', customerId: '', make: '', model: '', year: null,
        sortBy: 'registrationNumber', sortDirection: 'asc', pageNumber: q.page, pageSize: 10 }).pipe(
        map(p => ({ ...p, items: p.items.map(({ id, registrationNumber, make, model }) => ({ id, registrationNumber, make, model })) })),
        takeUntil(this.auth.workspaceChanged),
        catchError(e => { this.lookupError.set(historyError(e)); return EMPTY; }),
        finalize(() => this.lookupLoading.set(false)));
    }), takeUntilDestroyed(this.destroy)).subscribe(p => {
      this.vehiclePage.set(p.items); this.lookupPage.set(p.pageNumber); this.lookupTotal.set(p.totalCount);
    });
    this.search.valueChanges.pipe(map(v => v.trim()), takeUntilDestroyed(this.destroy))
      .subscribe(value => this.filter.set(value));
    this.auth.workspaceChanged.pipe(takeUntilDestroyed(this.destroy)).subscribe(() => {
      this.reads.next(null); this.selected.set(null); this.vehiclePage.set([]); this.history.set(null);
      this.search.setValue('', { emitEvent: false }); this.filter.set(''); this.lookupTotal.set(0); this.error.set(''); this.lookupError.set('');
    });
    if (this.auth.can('vehicles.read')) this.lookup(1);
  }

  lookup(page: number) {
    if (!this.auth.can('vehicles.read') || page < 1) return;
    this.lookups.next({ search: this.search.value.trim(), page });
  }
  select(vehicle: VehicleChoice) {
    this.selected.set(vehicle); this.size.set(10);
    this.reads.next({ id: vehicle.id, page: 1, size: 10 });
  }
  clear() { this.selected.set(null); this.reads.next(null); }
  read(page: number, size = this.size()) {
    const id = this.selected()?.id;
    if (!id || page < 1 || size < 1 || size > 100) return;
    this.size.set(size); this.reads.next({ id, page, size });
  }
  changeSize(event: Event) { this.read(1, Number((event.target as HTMLSelectElement).value)); }
}
