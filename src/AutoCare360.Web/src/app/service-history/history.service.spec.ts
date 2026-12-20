import { provideHttpClient, HttpErrorResponse } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { HistoryService, historyError } from './history.service';

describe('HistoryService', () => {
  const changed = new Subject<void>();
  let api: HistoryService, http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(),
      { provide: AuthService, useValue: { workspaceChanged: changed } }] });
    api = TestBed.inject(HistoryService); http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());
  it('reads the exact relative paginated route and cancels on identity change', () => {
    api.read('vehicle', 2, 25).subscribe();
    const req = http.expectOne('/api/v1/vehicles/vehicle/service-history?pageNumber=2&pageSize=25');
    expect(req.request.method).toBe('GET'); changed.next(); expect(req.cancelled).toBe(true);
  });
  it('propagates errors without exposing response details', () => {
    let failure: unknown;
    api.read('vehicle').subscribe({ error: e => failure = e });
    http.expectOne('/api/v1/vehicles/vehicle/service-history?pageNumber=1&pageSize=10')
      .flush({ detail: 'private' }, { status: 503, statusText: 'Unavailable' });
    expect(historyError(failure)).toContain('unavailable');
    expect(historyError(failure)).not.toContain('private');
  });
  it.each([401, 403, 404, 409, 500, 503])('maps status %s safely', status => {
    expect(historyError(new HttpErrorResponse({ status, error: 'private' }))).not.toContain('private');
  });
});
