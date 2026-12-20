import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable, switchMap, takeUntil } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { EligiblePage, Invoice, InvoicePage, Payment } from './billing.models';

@Injectable({ providedIn: 'root' })
export class BillingService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly url = '/api/v1';
  private invoice(id: string) { return this.url + '/invoices/' + encodeURIComponent(id); }
  private page(page: number) { return new HttpParams().set('pageNumber', page).set('pageSize', 10); }
  list(page: number) { return this.http.get<InvoicePage>(this.url + '/invoices', { params: this.page(page) }).pipe(takeUntil(this.auth.workspaceChanged)); }
  eligible(page: number) { return this.http.get<EligiblePage>(this.url + '/billing/eligible-orders', { params: this.page(page) }).pipe(takeUntil(this.auth.workspaceChanged)); }
  get(id: string) { return this.http.get<Invoice>(this.invoice(id)).pipe(takeUntil(this.auth.workspaceChanged)); }
  payments(id: string) { return this.http.get<Payment[]>(this.invoice(id) + '/payments').pipe(takeUntil(this.auth.workspaceChanged)); }
  private write(url: string, body: unknown, key: string, put = false): Observable<Invoice> {
    const options = { headers: { 'Idempotency-Key': key } };
    return this.http.get<void>('/api/v1/auth/csrf').pipe(
      switchMap(() => put ? this.http.put<Invoice>(url, body, options) : this.http.post<Invoice>(url, body, options)),
      takeUntil(this.auth.workspaceChanged));
  }
  create(order: string, revisionId: string, executionVersion: string, key: string) {
    return this.write(this.url + '/repair-orders/' + encodeURIComponent(order) + '/invoices', { revisionId, executionVersion }, key);
  }
  refresh(id: string, version: string, key: string) { return this.write(this.invoice(id) + '/draft', { version }, key, true); }
  issue(id: string, version: string, key: string) { return this.write(this.invoice(id) + '/issue', { version }, key); }
  record(id: string, body: { version: string; amount: number; currency: string; reference: string; method: string; receivedAtUtc: string }, key: string) {
    return this.write(this.invoice(id) + '/payments', body, key);
  }
  reverse(id: string, version: string, paymentId: string, reason: string, key: string) {
    return this.write(this.invoice(id) + '/payments/reverse', { version, paymentId, reason }, key);
  }
}