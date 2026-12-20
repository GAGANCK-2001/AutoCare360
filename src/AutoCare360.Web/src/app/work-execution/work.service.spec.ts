import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { WorkService } from './work.service';

describe('WorkService', () => {
  const changed = new Subject<void>();
  let service: WorkService, http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({providers:[provideHttpClient(),provideHttpClientTesting(),
      {provide:AuthService,useValue:{workspaceChanged:changed}}]});
    service = TestBed.inject(WorkService); http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());
  it('bounds lookup parameters and reads history using relative routes', () => {
    service.technicians('Alex',2).subscribe();
    const r = http.expectOne(x => x.url === '/api/v1/work-executions/technicians');
    expect(r.request.params.get('search')).toBe('Alex'); expect(r.request.params.get('pageNumber')).toBe('2'); r.flush({items:[]});
    service.history('id').subscribe(); http.expectOne('/api/v1/work-executions/id/authorization-history').flush([]);
  });
  it('bootstraps CSRF and sends the same supplied key and version', () => {
    service.command('id','issue',{version:'v',quantity:2},'stable-key').subscribe();
    http.expectOne('/api/v1/auth/csrf').flush(null);
    const r = http.expectOne('/api/v1/work-executions/id/issue');
    expect(r.request.method).toBe('POST'); expect(r.request.headers.get('Idempotency-Key')).toBe('stable-key');
    expect(r.request.body).toEqual({version:'v',quantity:2}); r.flush({});
  });
  it('cancels pending reads on identity change', () => {
    service.get('id').subscribe(); const r = http.expectOne('/api/v1/work-executions/id');
    changed.next(); expect(r.cancelled).toBe(true);
  });
});
