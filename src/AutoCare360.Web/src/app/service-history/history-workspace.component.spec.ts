import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, Subject } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { VehicleService } from '../vehicles/vehicle.service';
import { HistoryPage, HistoryService } from './history.service';
import { HistoryWorkspaceComponent } from './history-workspace.component';

describe('Service history workspace', () => {
  const changed = new Subject<void>(), old = new Subject<HistoryPage>();
  const vehicle = { id: 'v1', registrationNumber: 'SYN-1', make: 'Test', model: 'One' };
  const second = { ...vehicle, id: 'v2', registrationNumber: 'SYN-2' };
  const page: HistoryPage = { items: [], pageNumber: 1, pageSize: 10, totalCount: 0 };
  const read = vi.fn().mockReturnValueOnce(old).mockReturnValue(of(page));
  const list = vi.fn(() => of({ items: [vehicle, second], pageNumber: 1, totalCount: 2 }));
  const grants = new Set(['vehicles.read']);
  beforeEach(() => {
    read.mockReset().mockReturnValueOnce(old).mockReturnValue(of(page));
    list.mockClear(); grants.clear(); grants.add('vehicles.read');
    TestBed.configureTestingModule({ imports: [HistoryWorkspaceComponent], providers: [provideRouter([]),
      { provide: AuthService, useValue: { workspaceChanged: changed, can: (p: string) => grants.has(p) } },
      { provide: VehicleService, useValue: { list } }, { provide: HistoryService, useValue: { read } }] });
  });
  it('cancels older reads and clears results on identity change', () => {
    const f = TestBed.createComponent(HistoryWorkspaceComponent), c = f.componentInstance;
    c.select(vehicle); c.select(second);
    old.next({ ...page, totalCount: 99 });
    expect(c.history()).toEqual(page); expect(read).toHaveBeenLastCalledWith('v2', 1, 10);
    changed.next(); expect(c.selected()).toBeNull(); expect(c.history()).toBeNull();
    f.destroy();
  });
  it('only searches displayed registrations locally and never sends customer search', () => {
    const f = TestBed.createComponent(HistoryWorkspaceComponent), c = f.componentInstance;
    c.search.setValue('SYN-2'); expect(c.choices()).toEqual([second]);
    expect(list.mock.calls[0]).toBeDefined();
    expect(list).toHaveBeenCalledWith(expect.objectContaining({ search: '', customerId: '' }));
    f.destroy();
  });
  it('retries conflicts deliberately and supports bounded paging', () => {
    read.mockReset().mockReturnValueOnce(new Subject<HistoryPage>()).mockReturnValue(of(page));
    const f = TestBed.createComponent(HistoryWorkspaceComponent), c = f.componentInstance;
    c.select(vehicle); const pending = read.mock.results[0].value as Subject<HistoryPage>;
    pending.error(new HttpErrorResponse({ status: 409 }));
    expect(c.error()).toContain('fresh'); expect(c.history()).toBeNull();
    c.read(1, 101); expect(read).toHaveBeenCalledTimes(1);
    c.read(1, 25); expect(read).toHaveBeenLastCalledWith('v1', 1, 25);
    f.destroy();
  });
});
