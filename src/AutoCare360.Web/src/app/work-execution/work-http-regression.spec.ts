import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { WorkAction, WorkService } from './work.service';

describe('Work Execution HTTP regression', () => {
  let http: HttpTestingController, api: WorkService;
  const changed = new Subject<void>();
  beforeEach(() => {
    TestBed.configureTestingModule({providers:[provideHttpClient(),provideHttpClientTesting(),
      {provide:AuthService,useValue:{workspaceChanged:changed}}]});
    http = TestBed.inject(HttpTestingController); api = TestBed.inject(WorkService);
  });
  afterEach(() => http.verify());

  it('sends bounded lookup and list parameters and cancels reads on identity change', () => {
    api.list(3).subscribe();
    const list = http.expectOne(r => r.url === '/api/v1/work-executions');
    expect(list.request.params.get('pageNumber')).toBe('3');
    expect(list.request.params.get('pageSize')).toBe('10');
    list.flush({items:[],pageNumber:3,pageSize:10,totalCount:0});
    api.technicians('Synthetic',2).subscribe();
    const lookup = http.expectOne(r => r.url.endsWith('/technicians'));
    expect(lookup.request.params.get('search')).toBe('Synthetic');
    expect(lookup.request.params.get('pageNumber')).toBe('2');
    changed.next(); expect(lookup.cancelled).toBe(true);
  });

  it.each<WorkAction>(['assign','authorize','start','pause','resume','task','complete-task','record',
    'request-correction','correct','request-completion','inspect-approve','inspect-reject','close',
    'cancel','issue','return','release','revoke'])('sends %s with CSRF and unchanged retry key', action => {
    let status = 0;
    const body = {version:'AAAAAAAAAAA=', quantity:2, revisionId:'revision'};
    api.command('execution',action,body,'stable-synthetic-key').subscribe({error:e => status = e.status});
    http.expectOne('/api/v1/auth/csrf').flush(null);
    const req = http.expectOne('/api/v1/work-executions/execution/' + action);
    expect(req.request.method).toBe('POST');
    expect(req.request.headers.get('Idempotency-Key')).toBe('stable-synthetic-key');
    expect(req.request.body).toEqual(body);
    req.flush({title:'Conflict'},{status:409,statusText:'Conflict'});
    expect(status).toBe(409);
  });

  it('does not send writes when CSRF fails or identity changes during bootstrap', () => {
    let failed = false;
    api.create('order','stable-synthetic-key').subscribe({error:()=>failed=true});
    http.expectOne('/api/v1/auth/csrf').flush(null,{status:500,statusText:'Error'});
    expect(failed).toBe(true);
    api.create('order','stable-synthetic-key').subscribe();
    const pending = http.expectOne('/api/v1/auth/csrf');
    changed.next(); expect(pending.cancelled).toBe(true);
    http.expectNone('/api/v1/repair-orders/order/work-execution');
  });
});
