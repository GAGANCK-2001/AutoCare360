import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject, catchError, finalize, of, switchMap } from 'rxjs';
interface Entry { id: string; balanceId: string; orderId?: string; quantity?: number; delta?: number; reason?: string; released?: boolean; approvedBy?: string | null; version: string }
interface Page { items: Entry[]; pageNumber: number; pageSize: number; totalCount: number }
@Component({
  selector: 'app-platform-stock-pending',
  template: `
    <h4>Reservations and adjustments</h4>
    <button type="button" [disabled]="disabled() || saving()" (click)="open('reservations')">Reservations</button>
    <button type="button" [disabled]="disabled() || saving()" (click)="open('adjustments')">Adjustments</button>
    @if (error()) { <p role="alert">{{ error() }}</p> }
    @if (page(); as list) {
      <ul>@for (entry of list.items; track entry.id) {
        <li>Balance {{ entry.balanceId }} — {{ mode() === 'reservations' ? entry.quantity : entry.delta }}
          @if (mode() === 'adjustments') { <span> — {{ entry.reason }}</span> }
          @if (mode() === 'reservations' && !entry.released) {
            <button type="button" [disabled]="disabled() || saving()" (click)="execute(entry, 'release')">Release</button>
          }
          @if (mode() === 'adjustments' && !entry.approvedBy) {
            <button type="button" [disabled]="disabled() || saving()" (click)="execute(entry, 'approve')">Approve adjustment</button>
          }
        </li>
      }</ul>
      <p>Page {{ list.pageNumber }}; {{ list.totalCount }} records</p>
      <button type="button" [disabled]="disabled() || saving() || list.pageNumber <= 1" (click)="load(list.pageNumber - 1)">Previous</button>
      <button type="button" [disabled]="disabled() || saving() || list.pageNumber * list.pageSize >= list.totalCount" (click)="load(list.pageNumber + 1)">Next</button>
    }
  `,
})
export class PlatformStockPendingComponent {
  private readonly http = inject(HttpClient); private readonly destroy = inject(DestroyRef);
  private readonly requests = new Subject<{ mode: 'reservations' | 'adjustments'; page: number }>();
  readonly disabled = input(false); readonly savingChanged = output<boolean>(); readonly completed = output<void>();
  readonly saving = signal(false); readonly error = signal(''); readonly page = signal<Page | null>(null);
  readonly mode = signal<'reservations' | 'adjustments'>('reservations');
  private fingerprint = ''; private key = '';
  constructor() {
    this.requests.pipe(switchMap(request => this.http.get<Page>(`/api/v1/platform/workspace/inventory/${request.mode}`,
      { params: { pageNumber: request.page, pageSize: 10 } }).pipe(catchError(() => { this.error.set('Could not load stock records.'); return of(null); }))),
      takeUntilDestroyed(this.destroy)).subscribe(result => this.page.set(result));
  }
  open(mode: 'reservations' | 'adjustments'): void { if (this.disabled() || this.saving()) return; this.mode.set(mode); this.load(1); }
  load(page: number): void { this.error.set(''); this.page.set(null); this.requests.next({ mode: this.mode(), page }); }
  execute(entry: Entry, action: 'release' | 'approve'): void {
    if (this.disabled() || this.saving() || !entry.id || !entry.version || (action === 'release' && entry.released) || (action === 'approve' && entry.approvedBy)) return;
    const path = `/api/v1/platform/workspace/inventory/${action === 'release' ? 'reservations' : 'adjustments'}/${encodeURIComponent(entry.id)}/${action}`;
    const fingerprint = JSON.stringify([path, entry.version]); if (fingerprint !== this.fingerprint) { this.fingerprint = fingerprint; this.key = crypto.randomUUID(); }
    this.error.set(''); this.saving.set(true); this.savingChanged.emit(true);
    this.http.get<{ id: string }>('/api/v1/platform/workspace/inventory/location').pipe(
      switchMap(location => this.http.get<void>('/api/v1/auth/platform/csrf').pipe(switchMap(() => this.http.post(path,
        { locationId: location.id, version: entry.version }, { headers: { 'Idempotency-Key': this.key } })))),
      finalize(() => { this.saving.set(false); this.savingChanged.emit(false); }), takeUntilDestroyed(this.destroy)).subscribe({
        next: () => { this.fingerprint = ''; this.key = ''; this.completed.emit(); this.load(1); },
        error: () => this.error.set('Could not confirm the operation. Refresh the record before retrying.'),
      });
  }
}
