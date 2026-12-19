import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import { BehaviorSubject, Subject } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { Estimate } from './estimate.models';
import { EstimateWorkspaceComponent, estimateError } from './estimate-workspace.component';

const order = '00000000-0000-4003-8000-000000000001';
const id = '00000000-0000-4006-8000-000000000001';
const revision = { id: 'revision', sequence: 1, submittedAtUtc: null, expiresAtUtc: null,
  pricing: { policy: { currency: 'USD', minorUnits: 2, taxRate: .08, maxDiscountRate: .25, version: 'test', calculationRule: 'exclusive-line-away-v1' },
    lines: [{ type: 'Labor' as const, description: 'Synthetic', quantity: 1, unitRate: 100, discountRate: 0, taxRate: .08, gross: 100, discount: 0, net: 100, tax: 8, total: 108 }],
    net: 100, tax: 8, total: 108 } };
const row: Estimate = { id, repairOrderId: order, estimateNumber: 'EST-00000001', status: 'Draft', version: 'v1',
  currentRevision: revision, revisions: [revision], history: [] };

describe('Estimate workspace', () => {
  let fixture: ComponentFixture<EstimateWorkspaceComponent>, component: EstimateWorkspaceComponent, http: HttpTestingController;
  let params: BehaviorSubject<ReturnType<typeof convertToParamMap>>, changes: Subject<void>, grants: Set<string>;
  const list = (n = '1', size = '10') => http.expectOne(r => r.url === '/api/v1/estimates' &&
    r.params.get('pageNumber') === n && r.params.get('pageSize') === size);
  const page = (items: Estimate[] = []) => ({ items, pageNumber: 1, pageSize: 10, totalCount: items.length, totalPages: items.length ? 1 : 0 });
  beforeEach(() => {
    params = new BehaviorSubject(convertToParamMap({})); changes = new Subject<void>();
    grants = new Set(['estimates.read', 'estimates.draft', 'estimates.submit', 'estimates.decide']);
    TestBed.configureTestingModule({ imports: [EstimateWorkspaceComponent], providers: [
      provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
      { provide: AuthService, useValue: { can: (p: string) => grants.has(p), workspaceChanged: changes } },
      { provide: ActivatedRoute, useValue: { queryParamMap: params, get snapshot() { return { queryParamMap: params.value }; } } },
    ] });
    http = TestBed.inject(HttpTestingController); fixture = TestBed.createComponent(EstimateWorkspaceComponent);
    component = fixture.componentInstance; fixture.detectChanges();
  });
  afterEach(() => { http.verify(); TestBed.resetTestingModule(); });
  function detail(e = row) {
    list().flush(page()); params.next(convertToParamMap({ estimateId: id }));
    http.expectOne('/api/v1/estimates/' + id).flush(e);
  }
  function write(path: string, status = 200, body: object = row) {
    http.expectOne('/api/v1/auth/csrf').flush(null);
    const req = http.expectOne(path); req.flush(body, { status, statusText: 'Test' }); return req;
  }
  it('loads, handles empty/error and retries', () => {
    expect(component.loading()).toBe(true); list().flush(page()); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No estimates found');
    component.reload(); list().flush({}, { status: 503, statusText: 'Unavailable' });
    expect(component.error()).toContain('pricing'); component.reload(); list().flush(page([row]));
    expect(component.page()?.items).toEqual([row]);
  });
  it('scans order pages and cancels stale detail requests', () => {
    list().flush(page()); params.next(convertToParamMap({ orderId: order }));
    list('1', '100').flush({ ...page(), pageSize: 100, totalPages: 2 });
    list('2', '100').flush({ ...page([row]), pageNumber: 2, pageSize: 100, totalPages: 2 });
    expect(component.selected()).toEqual(row);
    params.next(convertToParamMap({ estimateId: id })); const pending = http.expectOne('/api/v1/estimates/' + id);
    changes.next(); expect(pending.cancelled).toBe(true); expect(component.selected()).toBeNull();
    expect(component.lines.length).toBe(0);
  });
  it('creates with validation, blocks double submit and reuses the key after an uncertain failure', () => {
    list().flush(page()); params.next(convertToParamMap({ orderId: order })); list('1', '100').flush({ ...page(), pageSize: 100 });
    component.start('create'); component.save(); expect(component.formError()).toContain('Complete');
    component.lines.at(0).patchValue({ description: 'Synthetic', unitRate: 100 });
    component.save(); component.save();
    http.expectOne('/api/v1/auth/csrf').flush(null);
    const first = http.expectOne('/api/v1/repair-orders/' + order + '/estimates');
    const key = first.request.headers.get('Idempotency-Key');
    first.flush({}, { status: 500, statusText: 'Error' });
    expect(component.lines.at(0).controls.description.value).toBe('Synthetic');
    component.save(); http.expectOne('/api/v1/auth/csrf').flush(null);
    const retry = http.expectOne('/api/v1/repair-orders/' + order + '/estimates');
    expect(retry.request.headers.get('Idempotency-Key')).toBe(key);
    vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    retry.flush(row); expect(component.selected()).toEqual(row);
  });
  it('edits drafts and retains values on configuration and version errors', () => {
    detail(); component.start('draft'); component.lines.at(0).patchValue({ description: 'Changed' }); component.save();
    const req = write('/api/v1/estimates/' + id + '/draft', 503, {});
    expect(req.request.body.version).toBe('v1'); expect(component.formError()).toContain('pricing');
    expect(component.lines.at(0).controls.description.value).toBe('Changed');
    component.save(); write('/api/v1/estimates/' + id + '/draft', 409, {});
    expect(component.formError()).toContain('Refresh'); expect(component.mode()).toBe('draft');
  });
  it('keeps submitted revisions read-only and requires evidence and decline reason', () => {
    detail({ ...row, status: 'Submitted', currentRevision: { ...revision, submittedAtUtc: '2029-01-01T00:00:00Z' } });
    component.start('draft'); expect(component.mode()).toBe('view');
    grants.delete('estimates.decide'); component.start('approve'); expect(component.mode()).toBe('view');
    grants.add('estimates.decide'); component.start('decline'); component.save(); expect(component.formError()).toContain('reason');
    component.evidence.patchValue({ reference: 'synthetic', method: 'Phone', verifiedAt: '2030-01-01T00:00:00', reason: 'Declined scope' });
    vi.spyOn(Date, 'now').mockReturnValue(new Date('2030-01-02T00:00:00Z').getTime());
    component.save(); const req = write('/api/v1/estimates/' + id + '/decline', 200, { ...row, status: 'Declined' });
    expect(req.request.body).toMatchObject({ version: 'v1', revisionId: 'revision', reason: 'Declined scope', evidence: { reference: 'synthetic', method: 'Phone' } });
    vi.restoreAllMocks();
  });
  it('creates a replacement with an idempotency key and gates actions', () => {
    detail({ ...row, status: 'Approved' }); grants.delete('estimates.draft');
    component.start('revise'); expect(component.mode()).toBe('view');
    grants.add('estimates.draft'); component.start('revise'); component.save();
    const req = write('/api/v1/estimates/' + id + '/revise', 201, { ...row, version: 'v2' });
    expect(req.request.headers.get('Idempotency-Key')).toBeTruthy();
    expect(req.request.body.version).toBe('v1');
  });
  it.each([[0, 'Connection'], [400, 'Check'], [403, 'permission'], [404, 'available'], [409, 'Refresh'], [500, 'unavailable'], [503, 'pricing']])(
    'maps HTTP %s safely', (status, text) => {
      list().flush(page());
      expect(estimateError(new HttpErrorResponse({ status: Number(status), error: { title: 'private' } }))).toContain(String(text));

      expect(estimateError(new HttpErrorResponse({ status: Number(status), error: { title: 'private' } }))).not.toContain('private');
    });
});
