import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap } from '@angular/router';
import { BehaviorSubject, Subject, of } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { Delivery, DeliverySource } from './delivery.models';
import { DeliveryService } from './delivery.service';
import { DeliveryWorkspaceComponent, deliveryError } from './delivery-workspace.component';

describe('Delivery workspace', () => {
  const changed = new Subject<void>(), pending = new Subject<Delivery>();
  const params = new BehaviorSubject(convertToParamMap({}));
  const grants = new Set<string>();
  const source: DeliverySource = { orderId: 'order', executionId: 'execution', invoiceId: 'invoice',
    estimateId: 'estimate', revisionId: 'revision', version: 'A'.repeat(64) };
  const row: Delivery = { ...source, id: 'delivery', state: 'Ready', sourceVersion: source.version,
    version: 'version', plannedPickupUtc: null, handover: null, completedBy: null, completedAtUtc: null, history: [] };
  const page = { items: [], pageNumber: 1, pageSize: 10, totalCount: 0 };
  const api = { list: vi.fn(() => of(page)), eligible: vi.fn(() => of({ ...page, items: [source] })),
    get: vi.fn(() => of(row)), prepare: vi.fn(() => of(row)), complete: vi.fn(() => pending), cancel: vi.fn(() => of(row)) };
  beforeEach(() => {
    grants.clear(); vi.clearAllMocks(); params.next(convertToParamMap({}));
    TestBed.configureTestingModule({ imports: [DeliveryWorkspaceComponent], providers: [
      { provide: AuthService, useValue: { workspaceChanged: changed, can: (p: string) => grants.has(p) } },
      { provide: DeliveryService, useValue: api }, { provide: Router, useValue: { navigate: vi.fn() } },
      { provide: ActivatedRoute, useValue: { queryParamMap: params, snapshot: { queryParamMap: convertToParamMap({}) } } },
    ] });
  });
  it('gates actions by grant, source and terminal state', () => {
    const c = TestBed.createComponent(DeliveryWorkspaceComponent).componentInstance;
    c.selected.set(row); c.mode.set('detail');
    expect(c.allowed('complete')).toBe(false); grants.add('vehicle-delivery.complete');
    expect(c.allowed('complete')).toBe(true);
    c.selected.set({ ...row, state: 'Cancelled' }); expect(c.allowed('complete')).toBe(false);
    grants.add('vehicle-delivery.read'); grants.add('vehicle-delivery.prepare'); c.browse(); c.start('prepare', source);
    c.submit(); expect(api.prepare).toHaveBeenCalledWith('order', source.version, null, expect.any(String));
  });
  it('validates handover, prevents duplicate writes and preserves values on conflict', () => {
    grants.add('vehicle-delivery.complete');
    const c = TestBed.createComponent(DeliveryWorkspaceComponent).componentInstance;
    c.selected.set(row); c.mode.set('detail'); c.start('complete'); c.submit();
    expect(api.complete).not.toHaveBeenCalled();
    c.form.patchValue({ reference: 'SYNTH-REF', verified: '2020-01-01T12:00', odometer: 42, condition: 'Good', items: 'Keys' });
    c.submit(); c.submit(); expect(api.complete).toHaveBeenCalledTimes(1);
    pending.error(new HttpErrorResponse({ status: 409 }));
    expect(c.conflict()).toBe(true); expect(c.form.controls.reference.value).toBe('SYNTH-REF');
    c.submit(); expect(api.complete).toHaveBeenCalledTimes(1);
  });
  it('clears sensitive state on identity change and maps safe errors', () => {
    const c = TestBed.createComponent(DeliveryWorkspaceComponent).componentInstance;
    c.selected.set(row); c.form.controls.reference.setValue('SYNTH'); changed.next();
    expect(c.selected()).toBeNull(); expect(c.form.controls.reference.value).toBe('');
    expect(deliveryError(new HttpErrorResponse({ status: 403 }))).toContain('cannot');
    expect(deliveryError(new HttpErrorResponse({ status: 500 }))).not.toContain('exception');
  });
});