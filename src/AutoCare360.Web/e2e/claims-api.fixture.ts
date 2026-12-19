import { test as base } from './customer-api.fixture';
import type { Claim, EligibleOrder } from '../src/app/claims/claim.models';
import type { Route } from '@playwright/test';

export const eligible: EligibleOrder = { repairOrderId: '00000000-0000-4000-8000-000000000101',
  orderNumber: 'RO-00000101', estimateId: '00000000-0000-4000-8000-000000000102',
  revisionId: '00000000-0000-4000-8000-000000000103', amount: 120, currency: 'USD' };
export const initial: Claim = { id: '00000000-0000-4000-8000-000000000104', repairOrderId: eligible.repairOrderId,
  estimateId: eligible.estimateId, revisionId: eligible.revisionId, number: 1, claimNumber: 'CL-00000001',
  status: 'Draft', summary: 'Synthetic incident', incidentDate: '2026-01-01', insurer: 'SYNTH-INS',
  submittedById: null, reviewedById: null, version: 'AAAAAAAAAAA=', submissions: [], decisions: [], history: [] };
export const grants = ['workspace.read','account.self','claims.read','claims.create','claims.write','claims.submit',
  'claims.amend','claims.review','claims.decide','claims.close'];
type Call = { method: string; path: string; key: string; body: Record<string, unknown> };
interface Fixture {
  row: Claim; exists: boolean; calls: Call[]; fail: number | null;
  hold: { started: Promise<void>; release: () => void } | null;
}
export const test = base.extend<{ claims: Fixture }>({
  claims: [async ({ context, baseURL, auth, api }, use) => {
    auth.employee = { ...auth.employee!, userId: 'manager', roles: ['workshop-manager'], permissions: grants };
    const state: Fixture = { row: structuredClone(initial), exists: false, calls: [], fail: null, hold: null };
    const unexpected: string[] = [], replay = new Map<string, { fingerprint: string; row: Claim }>();
    const origin = new URL(baseURL!).origin;
    const problem = (r: Route, status: number) => r.fulfill({ status, contentType: 'application/problem+json', json: { status, title: 'Synthetic problem' } });
    await context.route('**/api/v1/**', async route => {
      const req = route.request(), url = new URL(req.url()), path = url.pathname, method = req.method();
      if (url.origin !== origin) { unexpected.push('off-origin'); return route.abort('blockedbyclient'); }
      if (path.startsWith('/api/v1/auth/')) return route.fallback();
      const create = path === '/api/v1/repair-orders/' + eligible.repairOrderId + '/claims';
      const match = /^\/api\/v1\/claims\/([a-f0-9-]{36})(?:\/(approved-revision|draft|submit|submissions|review|decisions|close))?$/.exec(path);
      const action = create ? 'create' : match?.[2] ?? (match ? 'get' : path === '/api/v1/claims' ? 'list' : path === '/api/v1/claims/eligible-orders' ? 'eligible' : '');
      const expected = ['get','list','eligible','approved-revision'].includes(action) ? 'GET' : action === 'draft' ? 'PUT' : 'POST';
      if (!action || method !== expected) { unexpected.push(method + ' ' + path); return route.abort('blockedbyclient'); }
      const permission = ({ create: 'create', eligible: 'create', list: 'read', get: 'read', 'approved-revision': 'amend',
        draft: 'write', submit: 'submit', submissions: 'amend', review: 'review', decisions: 'decide', close: 'close' } as Record<string,string>)[action];
      if (!auth.employee?.permissions.includes('claims.' + permission)) return problem(route, 403);
      const headers = await req.allHeaders(), key = headers['idempotency-key'] ?? '';
      const body = method === 'GET' ? {} : req.postDataJSON() as Record<string, unknown>;
      state.calls.push({ method, path, key, body });
      if (state.fail !== null) { const status = state.fail; state.fail = null; return status === 0 ? route.abort('failed') : problem(route, status); }
      if (method !== 'GET' && !headers['x-xsrf-token']) return problem(route, 400);
      if (action === 'eligible') return route.fulfill({ json: state.exists ? [] : [eligible] });
      if (action === 'list') return route.fulfill({ json: { items: state.exists ? [state.row] : [], pageNumber: 1, pageSize: 10, totalCount: +state.exists, totalPages: +state.exists } });
      if (action !== 'create' && (!state.exists || match?.[1] !== state.row.id)) return problem(route, 404);
      if (action === 'get') return route.fulfill({ json: state.row });
      if (action === 'approved-revision') return route.fulfill({ json: eligible });
      const fingerprint = path + JSON.stringify(body), prior = replay.get(key);
      if (['create','submissions'].includes(action) && !key) return problem(route, 400);
      if (prior) return prior.fingerprint === fingerprint ? route.fulfill({ status: 201, json: prior.row }) : problem(route, 409);
      if (action === 'create') {
        if (state.exists) return problem(route, 409);
        Object.assign(state.row, body); state.exists = true;
      } else {
        if (body['version'] !== state.row.version) return problem(route, 409);
        const consent = body['consent'] as { reference: string; revisionId: string } | undefined;
        if (['submit','submissions'].includes(action)) {
          if (!consent || consent.revisionId !== eligible.revisionId || !/^[A-Za-z0-9_.-]+$/.test(consent.reference)) return problem(route, 400);
          state.row.status = 'Submitted'; state.row.submittedById = auth.employee.userId;
          state.row.submissions.push({ id: '00000000-0000-4000-8000-000000000105', sequence: state.row.submissions.length + 1,
            estimateId: eligible.estimateId, revisionId: eligible.revisionId, amount: 120, currency: 'USD',
            recipient: state.row.insurer, scope: 'Estimate', method: 'Phone', verifiedAtUtc: '2026-01-02T12:00:00Z',
            submittedById: auth.employee.userId, submittedAtUtc: '2026-01-02T12:00:00Z' });
        } else if (action === 'draft') Object.assign(state.row, body['intake']);
        else if (action === 'review') {
          if (state.row.submittedById === auth.employee.userId) return problem(route, 409);
          state.row.status = 'UnderReview';
        } else if (action === 'decisions') {
          state.row.status = body['outcome'] as 'Approved' | 'Rejected';
          state.row.decisions.push({ submissionId: String(body['submissionId']), outcome: state.row.status,
            amount: state.row.status === 'Approved' ? 120 : 0, currency: 'USD', reason: body['reason'] as string ?? null,
            actorId: auth.employee.userId, decidedAtUtc: '2026-01-02T12:00:00Z' });
        } else if (action === 'close') state.row.status = 'Closed';
        state.row.version += 'x';
      }
      if (key) replay.set(key, { fingerprint, row: structuredClone(state.row) });
      return route.fulfill({ status: ['create','submissions'].includes(action) ? 201 : 200, json: state.row });
    });
    try { await use(state); } finally { state.hold?.release(); }
    if (unexpected.length) throw new Error('Unexpected Claims traffic: ' + unexpected.join(', '));
  }, { auto: true }],
});
export { expect } from '@playwright/test';
