import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject, Injector } from '@angular/core';
import { catchError, takeUntil, throwError } from 'rxjs';
import { AuthService } from './auth.service';

export const authenticationInterceptor: HttpInterceptorFn = (request, next) => {
  if (!/^\/api\/v1\/(customers|vehicles|service-requests|repair-orders|estimates|inventory|claims|work-executions|garage-administration)(?:[/?]|$)/.test(request.url)) return next(request);
  // Resolve lazily so AuthService can itself use HttpClient for session endpoints.
  const auth = inject(Injector).get(AuthService);
  return next(request).pipe(
    takeUntil(auth.workspaceChanged),
    catchError((error: unknown) => {
      if (error instanceof HttpErrorResponse && error.status === 401) auth.expire();
      return throwError(() => error);
    }),
  );
};
