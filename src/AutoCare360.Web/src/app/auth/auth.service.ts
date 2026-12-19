import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { filter, finalize, fromEvent, map, Observable, of, shareReplay, Subject, switchMap, tap, throwError } from 'rxjs';
import { catchError, takeUntil } from 'rxjs/operators';

export interface Employee {
  userId: string;
  displayName: string;
  tenantId: string;
  tenantCode: string;
  roles: readonly string[];
  permissions: readonly string[];
}
export interface LoginRequest { tenantCode: string; userLogin: string; password: string }
export interface PasswordChange { currentPassword: string; newPassword: string }
export type AuthState =
  | { kind: 'loading' | 'anonymous' | 'unavailable' }
  | { kind: 'authenticated'; employee: Employee };

const API = '/api/v1/auth/';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly stateValue = signal<AuthState>({ kind: 'loading' });
  private readonly changes = new Subject<void>();
  private epoch = 0;
  private pending?: Observable<AuthState>;
  private readonly channel = typeof BroadcastChannel === 'undefined' ? null : new BroadcastChannel('autocare360-auth');
  readonly state = this.stateValue.asReadonly();
  readonly employee = computed(() => {
    const state = this.state();
    return state.kind === 'authenticated' ? state.employee : null;
  });
  readonly notice = signal('');
  readonly busy = signal(false);
  readonly workspaceChanged = this.changes.asObservable();

  constructor() {
    const destroy = inject(DestroyRef);
    const visibility = fromEvent(document, 'visibilitychange').pipe(
      filter(() => document.visibilityState === 'visible' && this.employee() !== null && !this.busy()),
    ).subscribe(() => this.restore(true).subscribe());
    const onPageShow = (event: PageTransitionEvent) => {
      if (!event.persisted || !this.employee()) return;
      // A history-cache restore must unload the old workspace before rechecking its identity.
      this.epoch++;
      this.pending = undefined;
      this.stateValue.set({ kind: 'loading' });
      this.changes.next();
      this.restore(true).subscribe(state => {
        if (state.kind !== 'authenticated') this.lock('Your session could not be restored. Sign in to continue.');
      });
    };
    window.addEventListener('pageshow', onPageShow);
    if (this.channel) this.channel.onmessage = event => {
      if (event.data !== 'identity-changed') return;
      this.lock('Your sign-in changed in another tab. Sign in to continue.');
    };
    destroy.onDestroy(() => {
      visibility.unsubscribe();
      window.removeEventListener('pageshow', onPageShow);
      this.channel?.close();
    });
  }

  can(permission: string): boolean { return this.employee()?.permissions.includes(permission) ?? false; }

  restore(force = false): Observable<AuthState> {
    if (this.pending) return this.pending;
    if (!force && this.state().kind !== 'loading') return of(this.state());
    const epoch = this.epoch;
    const request = this.http.get<Employee>(API + 'me').pipe(
      tap(employee => {
        if (epoch !== this.epoch) return;
        const previous = this.employee();
        if (previous && (previous.userId !== employee.userId || previous.tenantId !== employee.tenantId ||
            !sameGrants(previous.permissions, employee.permissions))) {
          this.lock('Your account or permissions changed. Sign in to continue.');
        } else {
          this.stateValue.set({ kind: 'authenticated', employee });
        }
      }),
      map(() => this.state()),
      catchError((error: unknown) => {
        if (this.epoch === epoch) {
          if (this.employee()) this.lock(error instanceof HttpErrorResponse && error.status === 401
            ? 'Your session ended. Sign in to continue.' : 'Your session could not be verified. Sign in to continue.');
          else this.stateValue.set({ kind: error instanceof HttpErrorResponse && error.status === 401 ? 'anonymous' : 'unavailable' });
        }
        return of(this.state());
      }),
      takeUntil(this.changes),
      finalize(() => { if (this.pending === request) this.pending = undefined; }),
      shareReplay({ bufferSize: 1, refCount: false }),
    );
    this.pending = request;
    return request;
  }

  login(body: LoginRequest): Observable<Employee> {
    this.transition('anonymous');
    this.notice.set('');
    const epoch = this.epoch;
    return this.refreshCsrf().pipe(
      switchMap(() => this.http.post<Employee>(API + 'login', body)),
      switchMap(() => this.http.get<Employee>(API + 'me')),
      tap(employee => {
        if (epoch !== this.epoch) return;
        this.stateValue.set({ kind: 'authenticated', employee });
        this.channel?.postMessage('identity-changed');
      }),
      takeUntil(this.changes),
    );
  }

  logout(): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.transition('anonymous');
    this.channel?.postMessage('identity-changed');
    void this.router.navigateByUrl('/', { replaceUrl: true });
    this.refreshCsrf().pipe(
      switchMap(() => this.http.post<void>(API + 'logout', null)),
      finalize(() => this.busy.set(false)),
    ).subscribe({
      next: () => this.notice.set('You have signed out.'),
      error: () => this.notice.set('The workspace was closed. Server sign-out could not be confirmed.'),
    });
  }

  changePassword(body: PasswordChange): Observable<void> {
    return this.refreshCsrf().pipe(
      switchMap(() => this.http.post<void>(API + 'password/change', body)),
      takeUntil(this.changes),
      catchError((error: unknown) => {
        if (error instanceof HttpErrorResponse && error.status === 401) this.expire();
        return throwError(() => error);
      }),
    );
  }

  passwordChanged(): void {
    this.lock('Password updated. Sign in with your new password.');
    this.channel?.postMessage('identity-changed');
  }

  expire(): void {
    if (this.employee()) this.lock('Your session ended. Sign in to continue.', this.router.url);
  }

  private refreshCsrf(): Observable<void> { return this.http.get<void>(API + 'csrf'); }

  private lock(message: string, destination?: string): void {
    this.transition('anonymous');
    this.notice.set(message);
    void this.router.navigate(['/'], { replaceUrl: true, queryParams: destination ? { returnUrl: destination } : {} });
  }

  private transition(kind: 'anonymous'): void {
    this.epoch++;
    this.stateValue.set({ kind });
    this.pending = undefined;
    this.changes.next();
  }
}

function sameGrants(a: readonly string[], b: readonly string[]): boolean {
  return a.length === b.length && a.every(value => b.includes(value));
}
