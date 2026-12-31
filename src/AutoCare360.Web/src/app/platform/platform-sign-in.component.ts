import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';

type PlatformState = 'checking' | 'signed-out' | 'signed-in-denied' | 'unavailable';

@Component({
  selector: 'app-platform-sign-in',
  imports: [RouterLink],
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
      <p><a routerLink="/">Return to employee sign in</a></p>
    </main>
  `,
})
export class PlatformSignInComponent {
  private readonly http = inject(HttpClient);
  readonly state = signal<PlatformState>('checking');

  constructor() {
    this.http.get<{ authenticated: boolean }>('/api/v1/auth/platform/session')
      .pipe(takeUntilDestroyed())
      .subscribe({
        next: session => this.state.set(session.authenticated === true ? 'signed-in-denied' : 'unavailable'),
        error: (error: unknown) => this.state.set(error instanceof HttpErrorResponse && error.status === 401
          ? 'signed-out' : 'unavailable'),
      });
  }
}
