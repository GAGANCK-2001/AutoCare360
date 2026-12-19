import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { of, Subject, throwError } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { InventoryWorkspaceComponent, stockError } from './inventory-workspace.component';
import { StockAdjustment, StockBalance, StockPage, StockPart } from './stock.models';
import { StockService } from './stock.service';

describe('Inventory workspace', () => {
  const part: StockPart = { id: 'part', sku: 'SYNTH', description: 'Synthetic', unit: 'each' };
  const balance: StockBalance = { id: 'balance', partId: part.id, locationId: 'loc', onHand: 10, reserved: 2, damaged: 1, available: 7, version: 'v1' };
  const adjustment: StockAdjustment = { id: 'adjust', balanceId: balance.id, delta: -1, damaged: false, reason: 'Count',
    requestedBy: 'other', requestedAtUtc: '2026-01-01T00:00:00Z', approvedBy: null, approvedAtUtc: null, version: 'v2' };
  const page = <T>(items: T[], pageNumber = 1): StockPage<T> => ({ items, pageNumber, pageSize: 10, totalCount: items.length });
  let changed: Subject<void>, grants: Set<string>;
  const api = {
    parts: vi.fn(() => of(page([part]))), location: vi.fn(() => of({ id: 'loc', workshopId: 'workshop' })),
    balances: vi.fn(() => of(page([balance]))), orders: vi.fn(() => of(page([{ id: 'order', orderNumber: 'RO-00000001' }]))),
    reservations: vi.fn(() => of(page([]))), adjustments: vi.fn(() => of(page([adjustment]))), movements: vi.fn(() => of(page([]))),
    part: vi.fn(() => of({})), receipt: vi.fn(() => of({})), reserve: vi.fn(() => of({})),
    release: vi.fn(() => of({})), adjust: vi.fn(() => of({})), approve: vi.fn(() => of({}))
  };
  beforeEach(() => {
    changed = new Subject<void>(); grants = new Set(['inventory.read','inventory.history','inventory.reserve','inventory.catalog','inventory.receive','inventory.adjust','inventory.adjust-approve']);
    vi.resetAllMocks();
    api.parts.mockImplementation(() => of(page([part])));
    api.location.mockImplementation(() => of({ id: 'loc', workshopId: 'workshop' }));
    api.balances.mockImplementation(() => of(page([balance])));
    api.orders.mockImplementation(() => of(page([{ id: 'order', orderNumber: 'RO-00000001' }])));
    api.reservations.mockImplementation(() => of(page([]))); api.adjustments.mockImplementation(() => of(page([adjustment])));
    api.movements.mockImplementation(() => of(page([])));
    for (const fn of [api.part, api.receipt, api.reserve, api.release, api.adjust, api.approve]) fn.mockImplementation(() => of({}));
    TestBed.configureTestingModule({ providers: [
      { provide: AuthService, useValue: { can: (p: string) => grants.has(p), employee: () => ({ userId: 'self' }), workspaceChanged: changed } },
      { provide: StockService, useValue: api }
    ] });
  });
  const make = () => TestBed.runInInjectionContext(() => new InventoryWorkspaceComponent());

  it('loads server balances and scopes reservation to selected order and version', () => {
    const c = make(); expect(c.parts()).toEqual([part]);
    c.select('balances'); expect(c.balances()[0].available).toBe(7);
    c.start('reserve', balance); expect(c.orders()[0].id).toBe('order');
    c.form.patchValue({ orderId: 'order', quantity: 3 }); c.save();
    expect(api.reserve).toHaveBeenCalledWith('balance', { orderId: 'order', locationId: 'loc', quantity: 3, version: 'v1' }, expect.any(String));
    expect(c.notice()).toContain('saved');
  });
  it('requires a reason for write-offs and prevents self approval', () => {
    const c = make(); c.start('adjust', balance); c.form.patchValue({ quantity: -2, damaged: true });
    c.save(); expect(api.adjust).not.toHaveBeenCalled();
    c.form.patchValue({ reason: 'Count' }); c.save();
    expect(api.adjust).toHaveBeenCalledWith('balance', { locationId: 'loc', quantity: -2, damaged: true, reason: 'Count', version: 'v1' }, expect.any(String));
    c.start('approve', { ...adjustment, requestedBy: 'self' }); expect(c.mode()).toBeNull();
    c.start('approve', adjustment); c.save(); expect(api.approve).toHaveBeenCalledWith('adjust', { locationId: 'loc', version: 'v2' }, expect.any(String));
  });
  it('retains input and idempotency key on uncertain failure, prevents duplicate in-flight saves', () => {
    const pending = new Subject<never>(); api.receipt.mockReturnValueOnce(pending).mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 409 })));
    const c = make(); c.start('receipt'); c.form.patchValue({ partId: 'part', quantity: 2, reference: 'DELIVERY' });
    c.save(); c.save(); expect(api.receipt).toHaveBeenCalledTimes(1);
    pending.error(new HttpErrorResponse({ status: 0 })); expect(c.form.controls.reference.value).toBe('DELIVERY');
    c.save(); expect(api.receipt).toHaveBeenCalledTimes(2);
    expect(api.receipt.mock.calls[0]).toEqual(api.receipt.mock.calls[1]); expect(c.formError()).toContain('Stock changed');
  });
  it('denies unauthorized actions and clears data on identity change', () => {
    const c = make(); grants.clear(); c.start('part'); c.select('adjustments'); c.select('reservations');
    expect(c.mode()).toBeNull(); expect(c.tab()).toBe('parts');
    changed.next(); expect(c.parts()).toEqual([]); expect(c.location()).toBeNull();
  });
  it('cancels stale reads and recovers after a failed load', () => {
    const old = new Subject<StockPage<StockPart>>();
    api.parts.mockReturnValueOnce(old).mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 500 })));
    const c = make(); c.applySearch(); expect(c.error()).toContain('temporarily');
    old.next(page([{ ...part, sku: 'OLD' }])); expect(c.parts()).toEqual([]);
    c.refresh(); expect(c.parts()).toEqual([part]); expect(c.error()).toBe('');
  });
  it.each([0, 400, 401, 403, 404, 409, 500])('maps status %s without exposing server internals', status => {
    expect(stockError(new HttpErrorResponse({ status, error: { detail: 'secret' } }))).not.toContain('secret');
  });
});
