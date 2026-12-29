import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { defaultIfEmpty, map } from 'rxjs';
import { AuthService } from './auth.service';

export function safeReturnUrl(url: string | null): string {
  return url && /^\/(dashboard|customers|vehicles|service-requests|repair-orders|estimates|claims|service-history|garage-administration|account)(?:\?[^#\\\s]*)?$/.test(url) ? url : '/dashboard';
}

export const requirePermission = (permission: string): CanActivateFn => (_route, target) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  const login = router.createUrlTree(['/'], { queryParams: { returnUrl: safeReturnUrl(target.url) } });
  return auth.restore().pipe(
    map(state => state.kind !== 'authenticated' ? login :
      state.employee.permissions.includes(permission) ? true : router.createUrlTree(['/access-denied'])),
    defaultIfEmpty(login),
  );
};
