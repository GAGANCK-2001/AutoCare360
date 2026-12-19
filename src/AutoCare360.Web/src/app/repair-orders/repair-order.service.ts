import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { switchMap, takeUntil } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { RepairOrder, RepairOrderPage } from './repair-order.models';

@Injectable({ providedIn: 'root' })
export class RepairOrderService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly url = '/api/v1/repair-orders';

  list(pageNumber: number, pageSize: number) {
    return this.http.get<RepairOrderPage>(this.url, { params: new HttpParams()
      .set('pageNumber', pageNumber).set('pageSize', pageSize) });
  }
  get(id: string) { return this.http.get<RepairOrder>(this.url + '/' + encodeURIComponent(id)); }
  convert(id: string, version: string, key: string) {
    return this.http.get<void>('/api/v1/auth/csrf').pipe(
      switchMap(() => this.http.post<RepairOrder>('/api/v1/service-requests/' + encodeURIComponent(id) + '/convert',
        { version }, { headers: { 'Idempotency-Key': key } })),
      takeUntil(this.auth.workspaceChanged),
    );
  }
}
