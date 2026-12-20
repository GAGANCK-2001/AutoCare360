import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { switchMap, takeUntil } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { Delivery, DeliveryPage, DeliverySource, Handover } from './delivery.models';

@Injectable({ providedIn: 'root' })
export class DeliveryService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly url = '/api/v1/vehicle-deliveries';
  private params(page: number) { return new HttpParams().set('pageNumber', page).set('pageSize', 10); }
  private detail(id: string) { return this.url + '/' + encodeURIComponent(id); }
  list(page: number) { return this.http.get<DeliveryPage<Delivery>>(this.url, { params: this.params(page) }).pipe(takeUntil(this.auth.workspaceChanged)); }
  eligible(page: number) { return this.http.get<DeliveryPage<DeliverySource>>(this.url + '/eligible', { params: this.params(page) }).pipe(takeUntil(this.auth.workspaceChanged)); }
  get(id: string) { return this.http.get<Delivery>(this.detail(id)).pipe(takeUntil(this.auth.workspaceChanged)); }
  private write(url: string, body: unknown, key: string) {
    return this.http.get<void>('/api/v1/auth/csrf').pipe(
      switchMap(() => this.http.post<Delivery>(url, body, { headers: { 'Idempotency-Key': key } })),
      takeUntil(this.auth.workspaceChanged));
  }
  prepare(orderId: string, sourceVersion: string, plannedPickupUtc: string | null, key: string) {
    return this.write(this.url, { orderId, sourceVersion, plannedPickupUtc }, key);
  }
  complete(id: string, version: string, handover: Handover, key: string) {
    return this.write(this.detail(id) + '/complete', { version, handover }, key);
  }
  cancel(id: string, version: string, reason: string, key: string) {
    return this.write(this.detail(id) + '/cancel', { version, reason }, key);
  }
}