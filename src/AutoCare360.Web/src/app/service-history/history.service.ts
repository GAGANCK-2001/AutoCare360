import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { takeUntil } from 'rxjs';
import { AuthService } from '../auth/auth.service';

export interface HistoryItem {
  deliveryId: string; completedAtUtc: string; orderId: string; executionId: string;
  estimateId: string; revisionId: string; invoiceId: string;
}
export interface HistoryPage { items: HistoryItem[]; pageNumber: number; pageSize: number; totalCount: number }

@Injectable({ providedIn: 'root' })
export class HistoryService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  read(vehicleId: string, pageNumber = 1, pageSize = 10) {
    const params = new HttpParams().set('pageNumber', pageNumber).set('pageSize', pageSize);
    return this.http.get<HistoryPage>('/api/v1/vehicles/' + encodeURIComponent(vehicleId) + '/service-history', { params })
      .pipe(takeUntil(this.auth.workspaceChanged));
  }
}

export function historyError(error: unknown): string {
  if (!(error instanceof HttpErrorResponse)) return 'Service history could not be loaded. Please retry.';
  return ({
    400: 'Check the page selection and try again.',
    401: 'Your session ended. Sign in again.',
    403: 'You do not have permission to view service history.',
    404: 'This vehicle is unavailable.',
    409: 'Service records changed during the read. Load a fresh history.',
    503: 'A required service source is unavailable. Load a fresh history later.',
    500: 'Service history could not be loaded. Please retry.',
  } as Record<number, string>)[error.status] ?? 'Connection failed. Please retry.';
}
