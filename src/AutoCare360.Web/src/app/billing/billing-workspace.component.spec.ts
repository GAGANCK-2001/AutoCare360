import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap } from '@angular/router';
import { BehaviorSubject, Subject, of } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { BillingWorkspaceComponent, billingError } from './billing-workspace.component';
import { BillingService } from './billing.service';
import { Invoice } from './billing.models';

describe('Billing workspace regression', () => {
  const changed = new Subject<void>();
  const params = new BehaviorSubject(convertToParamMap({}));
  const grants = new Set<string>();
  const pending = new Subject<Invoice>();
  const api = {
    list: vi.fn(() => of({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0 })),
    get: vi.fn(), eligible: vi.fn(() => of({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0 })),
    payments: vi.fn(() => of([])), create: vi.fn(), record: vi.fn(() => pending), issue: vi.fn(), reverse: vi.fn(),
  };
  const invoice = { id: 'synthetic', state: 1, currency: 'USD', total: 25, allocated: 0, outstanding: 25,
    version: 'version', snapshot: { lines: [] }, history: [] } as unknown as Invoice;
  beforeEach(() => {
    grants.clear(); vi.clearAllMocks(); params.next(convertToParamMap({}));
    TestBed.configureTestingModule({ imports: [BillingWorkspaceComponent], providers: [
      { provide: AuthService, useValue: { workspaceChanged: changed, can: (p: string) => grants.has(p) } },
      { provide: BillingService, useValue: api }, { provide: Router, useValue: { navigate: vi.fn() } },
      { provide: ActivatedRoute, useValue: { queryParamMap: params, snapshot: { queryParamMap: convertToParamMap({}) } } },
    ] });
  });
  it('gates actions by permission and invoice state', () => {
    const c = TestBed.createComponent(BillingWorkspaceComponent).componentInstance;
    c.selected.set(invoice);
    expect(c.allowed('payment')).toBe(false); grants.add('payments.record');
    expect(c.allowed('payment')).toBe(true); expect(c.allowed('issue')).toBe(false);
    c.selected.set({ ...invoice, outstanding: 0 }); expect(c.allowed('payment')).toBe(false);
    grants.add('billing.issue'); c.selected.set({ ...invoice, state: 0 }); expect(c.allowed('issue')).toBe(true);
  });
  it('preserves payment input and key on failure and prevents duplicate submission', () => {
    grants.add('payments.record');
    const c = TestBed.createComponent(BillingWorkspaceComponent).componentInstance;
    c.selected.set(invoice); c.start('payment');
    c.form.patchValue({ amount: 5, reference: 'SYNTH-REF', received: '2020-01-01T12:00' });
    c.submit(); c.submit(); expect(api.record).toHaveBeenCalledTimes(1);
    const first = api.record.mock.calls[0];
    pending.error(new HttpErrorResponse({ status: 0 }));
    expect(c.form.controls.reference.value).toBe('SYNTH-REF'); expect(c.formError()).toContain('Network');
    c.submit(); expect(api.record).toHaveBeenCalledTimes(2);
    expect(api.record.mock.calls[1]).toEqual(first);
  });
  it('maps conflicts and denies stale or network failures safely', () => {
    expect(billingError(new HttpErrorResponse({ status: 409 }))).toContain('Refresh');
    expect(billingError(new HttpErrorResponse({ status: 403 }))).toContain('cannot');
    expect(billingError(new HttpErrorResponse({ status: 500 }))).not.toContain('exception');
  });
  it('ignores superseded page responses and clears records on identity change', () => {
    const older = new Subject<{ items: Invoice[]; pageNumber: number; pageSize: number; totalCount: number }>();
    api.list.mockReturnValueOnce(older as never);
    const c = TestBed.createComponent(BillingWorkspaceComponent).componentInstance;
    c.listPage(2);
    const current = c.page();
    older.next({ items: [invoice], pageNumber: 1, pageSize: 10, totalCount: 1 });
    expect(c.page()).toBe(current);
    changed.next(); expect(c.page()).toBeNull(); expect(c.selected()).toBeNull();
  });
});
