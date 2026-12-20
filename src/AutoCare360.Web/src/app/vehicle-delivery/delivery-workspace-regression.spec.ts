import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap } from '@angular/router';
import { BehaviorSubject, Subject, of, throwError } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { Delivery, DeliveryPage, DeliverySource } from './delivery.models';
import { DeliveryService } from './delivery.service';
import { DeliveryWorkspaceComponent, deliveryError } from './delivery-workspace.component';

describe('Vehicle delivery regression', () => {
  const source: DeliverySource = { orderId: 'order', executionId: 'work', invoiceId: 'invoice',
    estimateId: 'estimate', revisionId: 'revision', version: 'A'.repeat(64) };
  const ready: Delivery = { ...source, id: 'delivery', state: 'Ready', sourceVersion: source.version,
    version: 'AAAAAAAAAAA=', plannedPickupUtc: null, handover: null, completedBy: null, completedAtUtc: null, history: [] };
  let changed: Subject<void>, grants: Set<string>, pending: Subject<unknown>, params: BehaviorSubject<ReturnType<typeof convertToParamMap>>;
  let api: { list: ReturnType<typeof vi.fn>; eligible: ReturnType<typeof vi.fn>; get: ReturnType<typeof vi.fn>;
    prepare: ReturnType<typeof vi.fn>; complete: ReturnType<typeof vi.fn>; cancel: ReturnType<typeof vi.fn> };
  const page = { items: [], pageNumber: 1, pageSize: 10, totalCount: 0 };
  beforeEach(() => {
    changed = new Subject(); pending = new Subject(); grants = new Set(['vehicle-delivery.read', 'vehicle-delivery.prepare',
      'vehicle-delivery.complete', 'vehicle-delivery.cancel']);
    params = new BehaviorSubject(convertToParamMap({}));
    api = { list: vi.fn(() => of(page)), eligible: vi.fn(() => of({ ...page, items: [source], totalCount: 1 })),
      get: vi.fn(() => of(ready)), prepare: vi.fn(() => pending), complete: vi.fn(() => pending), cancel: vi.fn(() => pending) };
    TestBed.configureTestingModule({ imports: [DeliveryWorkspaceComponent], providers: [
      { provide: AuthService, useValue: { workspaceChanged: changed, can: (p: string) => grants.has(p) } },
      { provide: DeliveryService, useValue: api }, { provide: Router, useValue: { navigate: vi.fn() } },
      { provide: ActivatedRoute, useValue: { queryParamMap: params, snapshot: { queryParamMap: convertToParamMap({}) } } },
    ] });
  });
  function component() { return TestBed.createComponent(DeliveryWorkspaceComponent).componentInstance; }
  it('cancels older reads when changing views or identities', () => {
    const old = new Subject<DeliveryPage<Delivery>>(), next = new Subject<DeliveryPage<DeliverySource>>();
    api.list.mockReturnValue(old); api.eligible.mockReturnValue(next);
    const c = component();
    expect(c.loading()).toBe(true); c.browse();
    old.next({ ...page, totalCount: 99 }); expect(c.page()).toBeNull();
    next.next({ ...page, items: [source], totalCount: 1 }); next.complete();
    expect(c.eligible()?.items).toEqual([source]);
    changed.next(); old.next({ ...page, items: [ready] });
    expect(c.eligible()).toBeNull(); expect(c.selected()).toBeNull();
  });
  it('retains the same key on an uncertain retry and locks a stale completion', () => {
    const c = component(); c.mode.set('detail'); c.selected.set(ready); c.start('complete');
    c.form.patchValue({ reference: 'SYNTH-REF', verified: '2020-01-01T12:00', odometer: 42, condition: 'Good' });
    c.submit(); c.submit(); expect(api.complete).toHaveBeenCalledTimes(1);
    pending.error(new HttpErrorResponse({ status: 0 }));
    api.complete.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 409 })));
    c.submit(); expect(api.complete).toHaveBeenCalledTimes(2);
    expect(api.complete.mock.calls[0][3]).toBe(api.complete.mock.calls[1][3]);
    expect(c.form.controls.reference.value).toBe('SYNTH-REF'); expect(c.conflict()).toBe(true);
    c.submit(); expect(api.complete).toHaveBeenCalledTimes(2);
  });
  it('requires a cancellation reason and preserves it on permission rejection', () => {
    const c = component(); c.mode.set('detail'); c.selected.set(ready); c.start('cancel'); c.submit();
    expect(api.cancel).not.toHaveBeenCalled();
    c.form.controls.reason.setValue('Synthetic reason'); c.submit();
    pending.error(new HttpErrorResponse({ status: 403 }));
    expect(c.form.controls.reason.value).toBe('Synthetic reason'); expect(c.formError()).toContain('cannot');
    grants.delete('vehicle-delivery.cancel'); c.submit(); expect(api.cancel).toHaveBeenCalledTimes(1);
  });
  it('does not expose terminal actions or prepare without a grant', () => {
    const c = component(); c.mode.set('detail'); c.selected.set({ ...ready, state: 'Completed' });
    expect(c.allowed('complete')).toBe(false); expect(c.allowed('cancel')).toBe(false);
    c.selected.set({ ...ready, state: 'Cancelled' }); expect(c.allowed('complete')).toBe(false);
    grants.delete('vehicle-delivery.prepare'); c.browse(); c.start('prepare', source); c.submit();
    expect(api.prepare).not.toHaveBeenCalled();
  });
  it('recovers failed reads without exposing server details', () => {
    api.list.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 500, error: 'sensitive' })));
    const c = component(); expect(c.error()).not.toContain('sensitive');
    c.refresh(); expect(c.error()).toBe(''); expect(c.page()?.totalCount).toBe(0);
    for (const status of [400, 401, 403, 404, 409, 500, 0])
      expect(deliveryError(new HttpErrorResponse({ status, error: 'sensitive' }))).not.toContain('sensitive');
  });
});