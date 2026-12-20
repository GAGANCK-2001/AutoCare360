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

  it('does not look up vehicles without the independent vehicle grant', () => {
    grants.delete('vehicles.read');
    const f = TestBed.createComponent(HistoryWorkspaceComponent);
    f.detectChanges();
    expect(list).not.toHaveBeenCalled();
    expect(f.nativeElement.textContent).toContain('Vehicle lookup requires vehicle read permission');
    f.destroy();
  });

  it('renders references as links only for independently granted source modules', () => {
    const item = { deliveryId: 'delivery', completedAtUtc: '2026-01-01T00:00:00Z',
      orderId: 'order', executionId: 'execution', estimateId: 'estimate', revisionId: 'revision', invoiceId: 'invoice',
      customerEmail: 'private@example.test', amount: 12345, notes: 'private notes' };
    read.mockReset().mockReturnValue(of({ ...page, items: [item], totalCount: 1 }));
    grants.add('repair-orders.read');
    const f = TestBed.createComponent(HistoryWorkspaceComponent);
    f.componentInstance.select(vehicle); f.detectChanges();
    const root: HTMLElement = f.nativeElement;
    expect(Array.from(root.querySelectorAll('.timeline a')).map(a => a.textContent?.trim())).toEqual(['order']);
    expect(root.textContent).not.toContain('private');
    expect(root.textContent).not.toContain('12345');
    f.destroy();
  });

  it('clears the previous page while loading and cancels a superseded page request', () => {
    const pending = new Subject<HistoryPage>();
    read.mockReset().mockReturnValueOnce(of({ ...page, totalCount: 11 })).mockReturnValueOnce(pending).mockReturnValue(of(page));
    const f = TestBed.createComponent(HistoryWorkspaceComponent), c = f.componentInstance;
    c.select(vehicle); c.read(2);
    expect(c.loading()).toBe(true); expect(c.history()).toBeNull();
    c.read(1, 25); pending.next({ ...page, pageNumber: 2, totalCount: 11 });
    expect(c.history()).toEqual(page); expect(c.loading()).toBe(false);
    expect(read).toHaveBeenLastCalledWith('v1', 1, 25);
    c.read(0); c.read(1, 0); expect(read).toHaveBeenCalledTimes(3);
    f.destroy();
  });

  it('cancels pending vehicle lookup on identity change', () => {
    const pending = new Subject<unknown>();
    list.mockReturnValueOnce(pending as never);
    const f = TestBed.createComponent(HistoryWorkspaceComponent), c = f.componentInstance;
    changed.next(); pending.next({ items: [vehicle], pageNumber: 1, totalCount: 1 });
    expect(c.choices()).toEqual([]); expect(c.lookupLoading()).toBe(false);
    f.destroy();
  });});
