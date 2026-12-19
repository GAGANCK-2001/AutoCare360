import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, Router } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthService } from '../auth/auth.service';
import { Claim } from './claim.models';
import { ClaimService } from './claim.service';
import { claimError, ClaimsWorkspaceComponent } from './claims-workspace.component';

describe('Claims workspace', () => {
  const id = '00000000-0000-4000-8000-000000000001';
  const rev = '00000000-0000-4000-8000-000000000002';
  const row: Claim = { id, repairOrderId: 'order', estimateId: 'estimate', revisionId: rev, number: 1, claimNumber: 'CL-00000001',
    status: 'Draft', summary: 'Synthetic', incidentDate: '2026-01-01', insurer: 'SYNTH', version: 'v1',
    submittedById: null, reviewedById: null, submissions: [], decisions: [], history: [] };
  const changed = new Subject<void>();
  const grants = new Set(['claims.create','claims.write','claims.submit','claims.amend','claims.review','claims.decide','claims.close']);
  const api = { list: vi.fn(() => of({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0, totalPages: 0 })),
    get: vi.fn(() => of(row)), eligible: vi.fn(() => of([])), approvedRevision: vi.fn(() => of({ revisionId: rev })),
    create: vi.fn(() => throwError(() => new HttpErrorResponse({ status: 0 }))), amend: vi.fn(() => of(row)),
    submit: vi.fn(() => of(row)), draft: vi.fn(() => of(row)), review: vi.fn(() => of(row)),
    decide: vi.fn(() => of(row)), close: vi.fn(() => of(row)) };
  beforeEach(() => {
    vi.clearAllMocks(); grants.add('claims.review');
    TestBed.configureTestingModule({ providers: [
      { provide: AuthService, useValue: { can: (p: string) => grants.has(p), employee: () => ({ userId: 'manager' }), workspaceChanged: changed } },
      { provide: ClaimService, useValue: api }, { provide: Router, useValue: { navigate: vi.fn() } },
      { provide: ActivatedRoute, useValue: { queryParamMap: of(convertToParamMap({ claimId: id })), snapshot: { queryParamMap: convertToParamMap({ claimId: id }) } } }
    ] });
  });
  function make() { return TestBed.runInInjectionContext(() => new ClaimsWorkspaceComponent()); }
  it('gates independent review and terminal states', () => {
    const c = make(); c.selected.set({ ...row, status: 'Submitted', submittedById: 'manager' });
    expect(c.allowed('review')).toBe(false);
    c.selected.set({ ...row, status: 'Submitted', submittedById: 'other' }); expect(c.allowed('review')).toBe(true);
    grants.delete('claims.review'); expect(c.allowed('review')).toBe(false); grants.add('claims.review');
    c.selected.set({ ...row, status: 'Closed' }); expect(c.allowed('amend')).toBe(false); expect(c.allowed('close')).toBe(false);
  });
  it('loads the current approved revision for amendment and requires fresh consent', () => {
    const c = make(); c.selected.set({ ...row, status: 'Approved' }); c.start('amend');
    expect(api.approvedRevision).toHaveBeenCalledWith(id); expect(c.consent.controls.revisionId.value).toBe(rev);
    c.save(); expect(api.amend).not.toHaveBeenCalled();
    c.consent.patchValue({ reference: 'https://unsafe.test', verifiedAt: '2026-01-02T12:00', verified: true });
    c.save(); expect(api.amend).not.toHaveBeenCalled();
    c.consent.patchValue({ reference: 'REF-1' }); c.save();
    expect(api.amend).toHaveBeenCalledWith(id, 'v1', rev, expect.objectContaining({ reference: 'REF-1', revisionId: rev }), expect.any(String));
  });
  it('preserves failed create input and retry key, then clears data on identity change', () => {
    const c = make(); c.selected.set(null); c.start('create');
    c.choose({ repairOrderId: 'order', revisionId: rev, estimateId: 'est', orderNumber: 'RO-1', amount: 10, currency: 'USD' });
    c.intake.patchValue({ summary: 'Synthetic', incidentDate: '2026-01-01', insurer: 'SYNTH' });
    c.save(); c.save(); expect(api.create).toHaveBeenCalledTimes(2);
    expect(api.create.mock.calls[0]).toEqual(api.create.mock.calls[1]); expect(c.intake.controls.summary.value).toBe('Synthetic');
    changed.next(); expect(c.selected()).toBeNull(); expect(c.intake.controls.summary.value).toBe('');
  });
  it.each([0, 400, 401, 403, 404, 409, 500])('maps status %s safely', status => {
    expect(claimError(new HttpErrorResponse({ status }))).not.toContain('stack');
    expect(claimError(new HttpErrorResponse({ status })).length).toBeGreaterThan(10);
  });
});
