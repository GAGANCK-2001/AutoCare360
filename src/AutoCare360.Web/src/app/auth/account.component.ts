import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import { AuthService } from './auth.service';

@Component({
  selector: 'app-account',
  imports: [FormsModule],
  template: `
    <section class="panel account-panel" aria-labelledby="account-heading">
      <h1 id="account-heading">Account</h1>
      <p>{{ auth.employee()?.displayName }} · {{ auth.employee()?.tenantCode }}</p>
      <h2>Change password</h2>
      <form #form="ngForm" (ngSubmit)="submit()">
        <label for="current-password">Current password</label>
        <input id="current-password" type="password" autocomplete="current-password" name="current" required maxlength="256" [(ngModel)]="current">
        <label for="new-password">New password</label>
        <input id="new-password" type="password" autocomplete="new-password" name="replacement" required maxlength="256" [(ngModel)]="replacement">
        <label for="confirm-password">Confirm new password</label>
        <input id="confirm-password" type="password" autocomplete="new-password" name="confirmation" required maxlength="256" [(ngModel)]="confirmation">
        @if (error()) { <p role="alert">{{ error() }}</p> }
        <button type="submit" [disabled]="form.invalid || submitting()">{{ submitting() ? 'Updating…' : 'Update password' }}</button>
      </form>
    </section>
  `,
  styles: [`
    .account-panel { padding: 1.25rem; max-width: 32rem; margin-inline: auto; }
    form { display: grid; gap: .6rem; }
    input, button { font: inherit; padding: .6rem; }
    button { margin-top: .5rem; }
    [role=alert] { color: #a22626; }
  `],
})
export class AccountComponent {
  readonly auth = inject(AuthService);
  readonly submitting = signal(false);
  readonly error = signal('');
  private readonly destroy = inject(DestroyRef);
  current = '';
  replacement = '';
  confirmation = '';

  submit(): void {
    if (this.submitting() || !this.current || !this.replacement || !this.confirmation) return;
    if (this.replacement !== this.confirmation) {
      this.error.set('The new passwords must match.');
      return;
    }
    const length = Array.from(this.replacement).length;
    if (length < 15 || length > 128) {
      this.error.set('Use 15 to 128 characters for the new password.');
      return;
    }
    this.error.set('');
    this.submitting.set(true);
    this.auth.changePassword({ currentPassword: this.current, newPassword: this.replacement }).pipe(
      takeUntilDestroyed(this.destroy),
      finalize(() => { this.submitting.set(false); this.current = this.replacement = this.confirmation = ''; }),
    ).subscribe({
      next: () => this.auth.passwordChanged(),
      error: (error: unknown) => {
        const status = error instanceof HttpErrorResponse ? error.status : 0;
        this.error.set(status === 400 ? 'Check your current password or choose a different new password.' :
          status === 429 ? 'Too many attempts. Try again later.' : 'The password could not be updated. Try again later.');
      },
    });
  }
}
