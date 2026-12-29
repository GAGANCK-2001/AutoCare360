import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';

export interface WorkshopOverview { id: string; code: string; name: string; timeZoneId: string | null }
export interface WorkshopDirectoryPage {
  items: readonly WorkshopOverview[]; pageNumber: number; pageSize: number; totalCount: number;
}
export interface GarageOverview {
  id: string; code: string; name: string; isActive: boolean;
  createdAtUtc: string; updatedAtUtc: string | null; workshops: WorkshopDirectoryPage;
}
export interface EmployeeDirectoryEntry {
  id: string; userLogin: string; displayName: string; state: 'PendingActivation' | 'Active' | 'Inactive';
  roles: readonly string[]; createdAtUtc: string; updatedAtUtc: string | null;
}
export interface EmployeeDirectoryPage {
  items: readonly EmployeeDirectoryEntry[]; pageNumber: number; pageSize: number; totalCount: number;
}
export interface EmployeeDirectoryQuery {
  search: string; state: string; sortBy: string; descending: boolean; pageNumber: number; pageSize: number;
}
const endpoint = '/api/v1/garage-administration';

@Injectable({ providedIn: 'root' })
export class GarageAdministrationService {
  private readonly http = inject(HttpClient);
  garage(pageNumber = 1, pageSize = 10) {
    const params = new HttpParams().set('pageNumber', pageNumber).set('pageSize', pageSize);
    return this.http.get<GarageOverview>(endpoint + '/garage', { params });
  }
  employees(query: EmployeeDirectoryQuery) {
    let params = new HttpParams().set('pageNumber', query.pageNumber).set('pageSize', query.pageSize)
      .set('sortBy', query.sortBy).set('descending', query.descending);
    if (query.search.trim()) params = params.set('search', query.search.trim());
    if (query.state) params = params.set('state', query.state);
    return this.http.get<EmployeeDirectoryPage>(endpoint + '/employees', { params });
  }
}
