import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { switchMap } from 'rxjs';
import { PlatformWorkspaceComponent } from './platform-workspace.component';
import { PlatformGarageContext } from './platform-garage-context';

type PlatformState = 'checking' | 'signed-out' | 'signed-in-denied' | 'unavailable' | 'ready';
interface Garage { id: string; code: string; name: string; isActive: boolean }
interface GaragePage { items: Garage[]; pageNumber: number; pageSize: number; totalCount: number }

@Component({
  selector: 'app-platform-sign-in',
  imports: [RouterLink, PlatformWorkspaceComponent],
  template: `
    <main>
      <h1>Platform administration</h1>
      <p>Platform sign-in is separate from your garage employee account.</p>
      @if (state() === 'checking') { <p>Checking your platform session…</p> }
      @if (state() === 'signed-out') {
        <p>Sign in with your platform identity.</p>
        <a href="/api/v1/auth/platform/sign-in-ui">Sign in to platform</a>
      }
      @if (state() === 'signed-in-denied') {
        <p>Signed in. Platform operations are not available for this session.</p>
        <p>Signing in does not itself grant platform access.</p>
      }
      @if (state() === 'unavailable') { <p>Platform sign-in is unavailable on this host.</p> }
      @if (state() === 'ready') {
        <h2>Select a garage</h2>
        <p>Selecting a garage scopes subsequent platform requests to that garage.</p>
        @if (message()) { <p role="status">{{ message() }}</p> }
        @if (selected()) { <p>Selected garage: {{ selected() }}</p> }
        <ul>
          @for (garage of garages(); track garage.id) {
            <li>{{ garage.name }} ({{ garage.code }})
              <button type="button" [disabled]="busy() || workspaceSaving() || !garage.isActive" (click)="select(garage)">Select</button>
              @if (!garage.isActive) { <span>Inactive</span> }
            </li>
          }
        </ul>
        <p>Page {{ page() }}; {{ total() }} garages total.</p>
        <button type="button" [disabled]="busy() || workspaceSaving() || page() <= 1" (click)="loadPage(page() - 1)">Previous</button>
        <button type="button" [disabled]="busy() || workspaceSaving() || page() * pageSize >= total()" (click)="loadPage(page() + 1)">Next</button>
        @if (selected()) { <app-platform-workspace (savingChanged)="workspaceSaving.set($event)" /> }
      }
      <p><a routerLink="/">Return to employee sign in</a></p>
    </main>
  `,
})
export class PlatformSignInComponent {
  private readonly http = inject(HttpClient);
  private readonly destroy = inject(DestroyRef);
  private readonly garageContext = inject(PlatformGarageContext);
  readonly pageSize = 20;
  readonly state = signal<PlatformState>('checking');
  readonly garages = signal<Garage[]>([]);
  readonly selected = signal('');
  readonly message = signal('');
  readonly busy = signal(false);
  readonly workspaceSaving = signal(false);
  readonly page = signal(1);
  readonly total = signal(0);

  constructor() {
    this.garageContext.garageId.set('');
    this.destroy.onDestroy(() => this.garageContext.garageId.set(''));
    this.http.get<{ authenticated: boolean }>('/api/v1/auth/platform/session')
      .pipe(takeUntilDestroyed())
      .subscribe({
        next: session => session.authenticated === true ? this.loadPage(1) : this.state.set('unavailable'),
        error: (error: unknown) => this.state.set(error instanceof HttpErrorResponse && error.status === 401
          ? 'signed-out' : 'unavailable'),
      });
  }

  loadPage(page: number): void {
    if (this.busy() || this.workspaceSaving() || page < 1) return;
    this.busy.set(true);
    this.message.set('');
    this.http.get<GaragePage>('/api/v1/platform/garages', { params: { pageNumber: page, pageSize: this.pageSize } })
      .pipe(takeUntilDestroyed(this.destroy)).subscribe({
        next: result => {
          this.garages.set(result.items);
          this.page.set(result.pageNumber);
          this.total.set(result.totalCount);
          this.state.set('ready');
          this.busy.set(false);
        },
        error: (error: unknown) => {
          this.garages.set([]); this.selected.set(''); this.garageContext.garageId.set(''); this.busy.set(false);
          this.state.set(error instanceof HttpErrorResponse && (error.status === 401 || error.status === 403)
            ? 'signed-in-denied' : 'unavailable');
        },
      });
  }

  select(garage: Garage): void {
    if (this.busy() || this.workspaceSaving() || !garage.isActive) return;
    this.busy.set(true); this.selected.set(''); this.garageContext.garageId.set(''); this.message.set('');
    this.http.get<void>('/api/v1/auth/platform/csrf').pipe(
      switchMap(() => this.http.post<void>(`/api/v1/platform/workspace/garage/${encodeURIComponent(garage.id)}`, null)),
      switchMap(() => this.http.get<{ garageId: string }>('/api/v1/platform/workspace/garage')),
      takeUntilDestroyed(this.destroy),
    ).subscribe({
      next: result => {
        if (result.garageId === garage.id) { this.garageContext.garageId.set(garage.id); this.selected.set(garage.name); }
        else this.message.set('The garage selection could not be verified.');
        this.busy.set(false);
      },
      error: () => { this.message.set('The garage selection could not be verified.'); this.busy.set(false); },
    });
  }
}
