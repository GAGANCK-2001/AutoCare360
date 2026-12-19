import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable, switchMap, takeUntil } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { StockAdjustment, StockBalance, StockLocation, StockMovement, StockOrder, StockPage, StockPart, StockReservation, StockResult } from './stock.models';

@Injectable({ providedIn: 'root' })
export class StockService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly url = '/api/v1/inventory';
  private page<T>(path: string, pageNumber: number, search = '') {
    let params = new HttpParams().set('pageNumber', pageNumber).set('pageSize', 10);
    if (search.trim()) params = params.set('search', search.trim());
    return this.http.get<StockPage<T>>(this.url + '/' + path, { params }).pipe(takeUntil(this.auth.workspaceChanged));
  }
  parts(page: number, search = '') { return this.page<StockPart>('parts', page, search); }
  balances(page: number) { return this.page<StockBalance>('balances', page); }
  orders(page: number) { return this.page<StockOrder>('orders', page); }
  reservations(page: number) { return this.page<StockReservation>('reservations', page); }
  adjustments(page: number) { return this.page<StockAdjustment>('adjustments', page); }
  movements(page: number) { return this.page<StockMovement>('movements', page); }
  location() { return this.http.get<StockLocation>(this.url + '/location').pipe(takeUntil(this.auth.workspaceChanged)); }
  private write(path: string, body: unknown, key: string): Observable<StockResult> {
    return this.http.get<void>('/api/v1/auth/csrf').pipe(
      switchMap(() => this.http.post<StockResult>(this.url + '/' + path, body, { headers: { 'Idempotency-Key': key } })),
      takeUntil(this.auth.workspaceChanged));
  }
  part(body: { sku: string; description: string; unit: string }, key: string) { return this.write('parts', body, key); }
  receipt(body: { partId: string; locationId: string; quantity: number; reference: string }, key: string) { return this.write('receipts', body, key); }
  reserve(id: string, body: { orderId: string; locationId: string; quantity: number; version: string }, key: string) { return this.write('balances/' + encodeURIComponent(id) + '/reservations', body, key); }
  release(id: string, body: { locationId: string; version: string }, key: string) { return this.write('reservations/' + encodeURIComponent(id) + '/release', body, key); }
  adjust(id: string, body: { locationId: string; quantity: number; damaged: boolean; reason: string; version: string }, key: string) { return this.write('balances/' + encodeURIComponent(id) + '/adjustments', body, key); }
  approve(id: string, body: { locationId: string; version: string }, key: string) { return this.write('adjustments/' + encodeURIComponent(id) + '/approve', body, key); }
}
