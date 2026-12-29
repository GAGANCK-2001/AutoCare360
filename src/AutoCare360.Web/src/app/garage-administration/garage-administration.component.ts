import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { finalize } from 'rxjs';
import { EmployeeDirectoryPage, EmployeeDirectoryQuery, GarageAdministrationService, GarageOverview } from './garage-administration.service';

@Component({
  selector: 'app-garage-administration',
  imports: [ReactiveFormsModule],
  templateUrl: './garage-administration.component.html',
  styleUrl: './garage-administration.component.css',
})
export class GarageAdministrationComponent {
  private readonly api = inject(GarageAdministrationService);
  private readonly destroy = inject(DestroyRef);
  private readonly fb = inject(FormBuilder);
  readonly garage = signal<GarageOverview | null>(null);
  readonly garageError = signal(false);
  readonly garageLoading = signal(false);
  readonly page = signal<EmployeeDirectoryPage | null>(null);
  readonly loading = signal(false);
  readonly error = signal(false);
  readonly filters = this.fb.nonNullable.group({
    search: ['', Validators.maxLength(150)], state: '', sortBy: 'login', descending: false,
  });
  private lastQuery: EmployeeDirectoryQuery = { ...this.filters.getRawValue(), pageNumber: 1, pageSize: 10 };
  private requestedWorkshopPage = 1;

  constructor() {
    this.loadGarage(1);
    this.load(this.lastQuery);
  }

  moveWorkshops(delta: number): void {
    const workshops = this.garage()?.workshops;
    if (!workshops || this.garageLoading()) return;
    const target = workshops.pageNumber + delta;
    if (target < 1 || target > Math.max(1, Math.ceil(workshops.totalCount / workshops.pageSize))) return;
    this.loadGarage(target);
  }

  retryGarage(): void { this.loadGarage(this.requestedWorkshopPage); }

  private loadGarage(pageNumber: number): void {
    if (this.garageLoading()) return;
    this.requestedWorkshopPage = pageNumber;
    this.garageLoading.set(true);
    this.garageError.set(false);
    this.api.garage(pageNumber).pipe(takeUntilDestroyed(this.destroy), finalize(() => this.garageLoading.set(false))).subscribe({
      next: garage => this.garage.set(garage),
      error: () => this.garageError.set(true),
    });
  }

  search(): void {
    if (!this.filters.valid || this.loading()) return;
    this.load({ ...this.filters.getRawValue(), pageNumber: 1, pageSize: 10 });
  }

  move(delta: number): void {
    const page = this.page();
    if (!page || this.loading()) return;
    const target = page.pageNumber + delta;
    if (target < 1 || target > Math.max(1, Math.ceil(page.totalCount / page.pageSize))) return;
    this.load({ ...this.lastQuery, pageNumber: target });
  }

  private load(query: EmployeeDirectoryQuery): void {
    this.lastQuery = query;
    this.loading.set(true);
    this.error.set(false);
    this.page.set(null);
    this.api.employees(query).pipe(takeUntilDestroyed(this.destroy), finalize(() => this.loading.set(false))).subscribe({
      next: page => this.page.set(page),
      error: () => this.error.set(true),
    });
  }
}
