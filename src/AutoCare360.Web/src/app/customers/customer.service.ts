import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Customer, CustomerPage, CustomerQuery, CustomerRequest } from './customer.models';

@Injectable({ providedIn: 'root' })
export class CustomerService {
  private readonly http = inject(HttpClient);
  private readonly url = '/api/v1/customers';

  list(query: CustomerQuery) {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(query)) {
      const text = String(value).trim();
      if (text) params = params.set(key, text);
    }
    return this.http.get<CustomerPage>(this.url, { params });
  }

  get(id: string) {
    return this.http.get<Customer>(this.customerUrl(id));
  }

  create(request: CustomerRequest) {
    return this.http.post<Customer>(this.url, request);
  }

  update(id: string, request: CustomerRequest) {
    return this.http.put<Customer>(this.customerUrl(id), request);
  }

  delete(id: string) {
    return this.http.delete<void>(this.customerUrl(id));
  }

  private customerUrl(id: string) {
    return `${this.url}/${encodeURIComponent(id)}`;
  }
}
