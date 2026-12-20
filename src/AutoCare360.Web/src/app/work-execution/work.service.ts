import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable, switchMap, takeUntil } from 'rxjs';
import { AuthService } from '../auth/auth.service';

export interface WorkRow { id: string; orderId: string; orderNumber: string; state: string; technicianId: string | null; authorizationId: string | null; version: string }
export interface WorkDetail { execution: WorkRow; tasks: { id: string; authorizationId: string; description: string; completed: boolean; estimateLineIndex: number; partId: string | null }[]; records: { id: string; actorId: string; kind: string; text: string; quantity: number | null; originalId: string | null; atUtc: string }[]; history: { sequence: number; actorId: string; action: string; reason: string | null; atUtc: string }[]; stock: { id: string; reservationId: string; kind: string; quantity: number; issueId: string | null }[] }
export interface WorkPage { items: WorkRow[]; pageNumber: number; pageSize: number; totalCount: number }
export interface TechnicianPage { items: { id: string; displayName: string }[]; pageNumber: number; pageSize: number; totalCount: number }
export interface Authorization { id: string; estimateId: string; revisionId: string; actorId: string; method: string; verifiedAtUtc: string; recordedAtUtc: string }
export interface WorkBody { version: string; technicianId?: string; revisionId?: string; reference?: string; method?: string; verifiedAtUtc?: string; reason?: string; text?: string; kind?: string; taskId?: string; reservationId?: string; issueId?: string; originalId?: string; quantity?: number; estimateLineIndex?: number; partId?: string }
export type WorkAction = 'assign' | 'authorize' | 'revoke' | 'start' | 'pause' | 'resume' | 'task' | 'complete-task' | 'record' | 'request-correction' | 'correct' | 'request-completion' | 'inspect-approve' | 'inspect-reject' | 'close' | 'cancel' | 'issue' | 'return' | 'release';

@Injectable({ providedIn: 'root' })
export class WorkService {
  private http = inject(HttpClient);
  private auth = inject(AuthService);
  private url = '/api/v1/work-executions';
  private path(id: string) { return this.url + '/' + encodeURIComponent(id); }
  private read<T>(url: string, params?: HttpParams): Observable<T> {
    return this.http.get<T>(url, { params }).pipe(takeUntil(this.auth.workspaceChanged));
  }
  list(page = 1) { return this.read<WorkPage>(this.url, new HttpParams().set('pageNumber', page).set('pageSize', 10)); }
  get(id: string) { return this.read<WorkDetail>(this.path(id)); }
  history(id: string) { return this.read<Authorization[]>(this.path(id) + '/authorization-history'); }
  technicians(search: string, page = 1) {
    return this.read<TechnicianPage>(this.url + '/technicians', new HttpParams().set('search', search).set('pageNumber', page).set('pageSize', 10));
  }
  private write(url: string, body: WorkBody | object, key: string) {
    return this.http.get('/api/v1/auth/csrf').pipe(
      switchMap(() => this.http.post<WorkDetail>(url, body, { headers: { 'Idempotency-Key': key } })),
      takeUntil(this.auth.workspaceChanged));
  }
  create(orderId: string, key: string) { return this.write('/api/v1/repair-orders/' + encodeURIComponent(orderId) + '/work-execution', {}, key); }
  command(id: string, action: WorkAction, body: WorkBody, key: string) { return this.write(this.path(id) + '/' + action, body, key); }
}
