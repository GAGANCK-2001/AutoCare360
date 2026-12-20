import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { WorkWorkspaceComponent } from './work-workspace.component';

describe('Work workspace regression', () => {
  const changed = new Subject<void>();
  const grants = new Set<string>();
  let http: HttpTestingController;
  const row = {id:'work',orderId:'order',orderNumber:'RO-1',state:'InProgress',
    technicianId:'tech',authorizationId:'auth',version:'AAAAAAAAAAA='};
  const detail = {execution:row,tasks:[],records:[],history:[],stock:[]};
  beforeEach(() => {
    grants.clear();
    TestBed.configureTestingModule({imports:[WorkWorkspaceComponent],providers:[provideHttpClient(),provideHttpClientTesting(),
      {provide:AuthService,useValue:{workspaceChanged:changed,can:(p:string)=>grants.has(p),employee:()=>({userId:'tech'})}}]});
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());
  function open() {
    const fixture = TestBed.createComponent(WorkWorkspaceComponent); fixture.detectChanges();
    http.expectOne(r=>r.url==='/api/v1/work-executions').flush({items:[row],pageNumber:1,pageSize:10,totalCount:1});
    fixture.componentInstance.open('work');
    http.expectOne('/api/v1/work-executions/work').flush(detail);
    http.expectOne('/api/v1/work-executions/work/authorization-history').flush([]);
    fixture.detectChanges(); return fixture;
  }

  it('shows assigned technician progress actions without manager controls', () => {
    grants.add('work-execution.progress'); grants.add('work-execution.record');
    const fixture = open();
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Request completion'); expect(text).toContain('Record work');
    expect(text).not.toContain('Authorize scope'); expect(text).not.toContain('Approve inspection');
  });

  it('keeps entered values and retry key after uncertain responses, prevents duplicate submits', () => {
    const fixture = open(), c = fixture.componentInstance;
    c.begin('record'); c.form.patchValue({text:'Synthetic note',kind:'note'});
    c.submit(); c.submit();
    http.expectOne('/api/v1/auth/csrf').flush(null);
    const first = http.expectOne('/api/v1/work-executions/work/record');
    const key = first.request.headers.get('Idempotency-Key');
    first.flush(null,{status:0,statusText:'Network error'});
    expect(c.form.controls.text.value).toBe('Synthetic note'); expect(c.error()).toContain('Connection');
    c.submit(); http.expectOne('/api/v1/auth/csrf').flush(null);
    const retry = http.expectOne('/api/v1/work-executions/work/record');
    expect(retry.request.headers.get('Idempotency-Key')).toBe(key);
    expect(retry.request.body).toEqual({version:row.version,text:'Synthetic note',kind:'note'});
    retry.flush(null,{status:409,statusText:'Conflict'});
    expect(c.error()).toContain('Refresh'); expect(c.form.controls.text.value).toBe('Synthetic note');
  });

  it('cancels obsolete detail and history reads and clears data on identity change', () => {
    const fixture = open(), c = fixture.componentInstance;
    c.open('old');
    const old = http.expectOne('/api/v1/work-executions/old');
    const history = http.expectOne('/api/v1/work-executions/old/authorization-history');
    c.open('new'); expect(old.cancelled).toBe(true); expect(history.cancelled).toBe(true);
    const current = http.expectOne('/api/v1/work-executions/new');
    const currentHistory = http.expectOne('/api/v1/work-executions/new/authorization-history');
    changed.next(); expect(current.cancelled).toBe(true); expect(currentHistory.cancelled).toBe(true);
    expect(c.detail()).toBeNull(); expect(c.history()).toEqual([]); expect(c.page()).toBeNull();
  });

  it('requires exact revision and evidence before authorizing and retains conflict context', () => {
    grants.add('work-execution.authorize');
    const c = open().componentInstance;
    c.begin('authorize');
    http.expectOne(r=>r.url==='/api/v1/estimates').flush({items:[
      {id:'estimate',repairOrderId:'order',status:'Approved',currentRevision:{id:'rev',sequence:2}},
      {id:'other',repairOrderId:'other',status:'Approved',currentRevision:{id:'wrong',sequence:1}}
    ],totalCount:2});
    expect(c.estimates().map(e=>e.currentRevision.id)).toEqual(['rev']);
    c.submit(); expect(c.error()).toContain('required');
    c.form.patchValue({revisionId:'rev',reference:'SYNTH-REF',verifiedAt:'2026-01-01T12:00',method:'Phone'});
    vi.spyOn(window,'confirm').mockReturnValue(true);
    c.submit(); http.expectOne('/api/v1/auth/csrf').flush(null);
    const req = http.expectOne('/api/v1/work-executions/work/authorize');
    expect(req.request.body.revisionId).toBe('rev'); expect(req.request.body.reference).toBe('SYNTH-REF');
    req.flush(null,{status:409,statusText:'Conflict'});
    expect(c.form.controls.revisionId.value).toBe('rev'); vi.restoreAllMocks();
  });
});
