import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { finalize } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { safeReturnUrl } from '../auth/auth.guard';

@Component({
  selector: 'app-login',
  imports: [FormsModule],
  templateUrl: './login.component.html',
  styleUrl: './login.component.css',
})
export class LoginComponent {
  readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly destroy = inject(DestroyRef);
  readonly submitting = signal(false);
  readonly error = signal('');
  username = '';
  password = '';
  tenantId = '';
  showPassword = false;

  constructor() { this.auth.restore().pipe(takeUntilDestroyed()).subscribe(); }

  submit(): void {
    if (this.submitting() || this.auth.busy() || !this.username.trim() || !this.tenantId.trim() || !this.password) return;
    this.submitting.set(true);
    this.error.set('');
    this.auth.login({ tenantCode: this.tenantId.trim(), userLogin: this.username.trim(), password: this.password }).pipe(
      takeUntilDestroyed(this.destroy),
      finalize(() => { this.submitting.set(false); this.password = ''; this.showPassword = false; }),
    ).subscribe({
      next: employee => {
        const requested = safeReturnUrl(this.route.snapshot.queryParamMap.get('returnUrl'));
        const permission = requested.startsWith('/customers') ? 'customers.read' :
          requested.startsWith('/vehicles') ? 'vehicles.read' :
          requested.startsWith('/service-requests') ? 'service-requests.read' :
            requested.startsWith('/account') ? 'account.self' : 'workspace.read';
        void this.router.navigateByUrl(employee.permissions.includes(permission) ? requested : '/access-denied', { replaceUrl: true });
      },
      error: (error: unknown) => {
        const status = error instanceof HttpErrorResponse ? error.status : 0;
        this.error.set(status === 401 ? 'The sign-in details could not be verified.' :
          status === 429 ? 'Too many sign-in attempts. Try again later.' :
          status === 400 ? 'Check the sign-in details and try again.' :
          status === 0 ? 'Unable to reach AutoCare360. Check your connection and try again.' :
          'Sign-in is temporarily unavailable. Try again later.');
      },
    });
  }
}
