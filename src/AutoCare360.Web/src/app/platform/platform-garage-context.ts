import { HttpInterceptorFn } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';

@Injectable({ providedIn: 'root' })
export class PlatformGarageContext {
  readonly garageId = signal('');
}

export const platformGarageInterceptor: HttpInterceptorFn = (request, next) => {
  if (!request.url.startsWith('/api/v1/platform/workspace/') ||
      request.url.startsWith('/api/v1/platform/workspace/garage')) return next(request);
  const garageId = inject(PlatformGarageContext).garageId();
  return next(garageId ? request.clone({ setHeaders: { 'X-Platform-Garage': garageId } }) : request);
};
