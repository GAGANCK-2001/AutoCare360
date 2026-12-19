import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable, switchMap, takeUntil } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { CreateRequest, ServiceRequest, ServiceRequestPage, ServiceRequestQuery, UpdateRequest } from './service-request.models';

@Injectable({ providedIn: 'root' })
export class ServiceRequestService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly url = '/api/v1/service-requests';
  private path(id: string) { return this.url + '/' + encodeURIComponent(id); }
  private protectedWrite<T>(send: () => Observable<T>): Observable<T> {
    return this.http.get<void>('/api/v1/auth/csrf').pipe(switchMap(() => send()), takeUntil(this.auth.workspaceChanged));
  }

  list(query: ServiceRequestQuery) {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(query)) {
      if (value !== undefined && value !== null && String(value).trim() !== '') params = params.set(key, String(value).trim());
    }
    return this.http.get<ServiceRequestPage>(this.url, { params });
  }
  get(id: string) { return this.http.get<ServiceRequest>(this.path(id)); }
  create(body: CreateRequest, key: string) {
    return this.protectedWrite(() => this.http.post<ServiceRequest>(this.url, body, { headers: { 'Idempotency-Key': key } }));
  }
  convert(id: string, version: string, key: string) {
    return this.protectedWrite(() => this.http.post<import('../repair-orders/repair-order.models').RepairOrder>(
      this.path(id) + '/convert', { version }, { headers: { 'Idempotency-Key': key } }));
  }
  update(id: string, body: UpdateRequest) { return this.protectedWrite(() => this.http.put<ServiceRequest>(this.path(id), body)); }
  schedule(id: string, version: string, localAppointment: string) {
    return this.protectedWrite(() => this.http.post<ServiceRequest>(this.path(id) + '/schedule', { version, localAppointment }));
  }
  checkIn(id: string, version: string) {
    return this.protectedWrite(() => this.http.post<ServiceRequest>(this.path(id) + '/check-in', { version }));
  }
  cancel(id: string, version: string, reason: string) {
    return this.protectedWrite(() => this.http.post<ServiceRequest>(this.path(id) + '/cancel', { version, reason }));
  }
}
