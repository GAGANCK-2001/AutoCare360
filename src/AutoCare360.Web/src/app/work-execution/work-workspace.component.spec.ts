import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Subject } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { WorkWorkspaceComponent } from './work-workspace.component';

describe('Work workspace', () => {
  const changed = new Subject<void>();
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({imports:[WorkWorkspaceComponent], providers:[provideHttpClient(),provideHttpClientTesting(),
      {provide:AuthService,useValue:{workspaceChanged:changed,can:()=>false,employee:()=>null}}]});
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());
  it('loads only the scoped list and hides manager controls', () => {
    const fixture = TestBed.createComponent(WorkWorkspaceComponent); fixture.detectChanges();
    const r = http.expectOne(x => x.url === '/api/v1/work-executions');
    r.flush({items:[],pageNumber:1,pageSize:10,totalCount:0}); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No executions available');
    expect(fixture.nativeElement.textContent).not.toContain('Initialize execution');
  });
  it('clears sensitive detail and cancels pending reads when identity changes', () => {
    const fixture = TestBed.createComponent(WorkWorkspaceComponent); fixture.detectChanges();
    const r = http.expectOne(x => x.url === '/api/v1/work-executions');
    changed.next(); expect(r.cancelled).toBe(true);
    expect(fixture.componentInstance.detail()).toBeNull(); expect(fixture.componentInstance.page()).toBeNull();
  });
});
