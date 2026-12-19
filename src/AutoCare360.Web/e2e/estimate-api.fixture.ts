import { test as base } from './repair-order-api.fixture';
import type { Estimate, EstimateDraft, EstimateRevision } from '../src/app/estimates/estimate.models';

interface Estimates {
  rows: Estimate[]; calls: { path: string; key: string; body: unknown }[];
  failNext(status: number): void;
  holdNext(): { started: Promise<void>; release: () => void };
}
export const test = base.extend<{ estimates: Estimates }>({
  estimates: [async ({ context, baseURL, auth, orders }, use) => {
    if (auth.employee) auth.employee = { ...auth.employee, permissions: [...auth.employee.permissions,
      'estimates.read', 'estimates.draft', 'estimates.submit', 'estimates.decide'] };
    const origin = new URL(baseURL!).origin;
    const faults: number[] = [];
    const holds: { start: () => void; wait: Promise<void> }[] = [];
    const releases: (() => void)[] = [];
    const estimates: Estimates = { rows: [], calls: [], failNext: status => faults.push(status),
      holdNext: () => {
        let start!: () => void, release!: () => void;
        const started = new Promise<void>(r => start = r), wait = new Promise<void>(r => release = r);
        holds.push({ start, wait }); releases.push(release); return { started, release };
      } };
    const unexpected: string[] = [];
    const problem = (status: number) => ({ status, contentType: 'application/problem+json', json: { status, title: 'Synthetic problem' } });
    const price = (draft: EstimateDraft): EstimateRevision['pricing'] => {
      const lines = draft.lines.map(l => {
        const gross = Math.round(l.quantity * l.unitRate * 100) / 100;
        const discount = Math.round(gross * l.discountRate * 100) / 100;
        const net = gross - discount, tax = Math.round(net * .1 * 100) / 100;
        return { ...l, gross, discount, net, taxRate: .1, tax, total: net + tax };
      });
      const net = lines.reduce((n, l) => n + l.net, 0), tax = lines.reduce((n, l) => n + l.tax, 0);
      return { policy: { currency: 'USD', minorUnits: 2, taxRate: .1, maxDiscountRate: 1, version: 'synthetic', calculationRule: 'exclusive-line-away-v1' },
        lines, net, tax, total: net + tax };
    };
    const now = () => new Date().toISOString();
    const event = (e: Estimate, action: string) => e.history.push({ action, revisionId: e.currentRevision.id,
      actorId: 'synthetic', atUtc: now(), reason: null, evidenceMethod: null, verifiedAtUtc: null });
    const replay = new Map<string, { fingerprint: string; row: Estimate }>();
    const visible = () => auth.employee?.tenantId === 'tenant-north' ? estimates.rows : [];
    const handler = async (route: import('@playwright/test').Route) => {
      const req = route.request(), url = new URL(req.url()), path = url.pathname, method = req.method();
      if (url.origin !== origin) { unexpected.push(req.url()); return route.abort('blockedbyclient'); }
      const create = /^\/api\/v1\/repair-orders\/([^/]+)\/estimates$/.exec(path);
      const match = /^\/api\/v1\/estimates\/([^/]+)(?:\/(draft|revise|submit|approve|decline))?$/.exec(path);
      const action = create ? 'create' : match?.[2] ?? '';
      const expected = create ? 'POST' : match ? (action === 'draft' ? 'PUT' : action ? 'POST' : 'GET') : path === '/api/v1/estimates' ? 'GET' : '';
      if (!expected || method !== expected) { unexpected.push(method + ' ' + path); return route.abort('blockedbyclient'); }
      const permission = !action ? 'estimates.read' : action === 'submit' ? 'estimates.submit' : ['approve', 'decline'].includes(action) ? 'estimates.decide' : 'estimates.draft';
      if (!auth.employee?.permissions.includes(permission)) return route.fulfill(problem(403));
      if (holds.length) { const hold = holds.shift()!; hold.start(); await hold.wait; }
      if (faults.length) { const status = faults.shift()!; return status === 0 ? route.abort('failed') : route.fulfill(problem(status)); }
      if (!action) {
        if (!match) {
          const pageNumber = Number(url.searchParams.get('pageNumber') ?? 1), pageSize = Number(url.searchParams.get('pageSize') ?? 10);
          return route.fulfill({ json: { items: visible().slice((pageNumber - 1) * pageSize, pageNumber * pageSize),
            pageNumber, pageSize, totalCount: visible().length, totalPages: Math.ceil(visible().length / pageSize) } });
        }
        const row = visible().find(e => e.id === match[1]);
        return row ? route.fulfill({ json: row }) : route.fulfill(problem(404));
      }
      const headers = await req.allHeaders(), key = headers['idempotency-key'] ?? '', body = req.postDataJSON();
      estimates.calls.push({ path, key, body });
      if (!headers['x-xsrf-token'] || (['create', 'revise'].includes(action) && !key)) return route.fulfill(problem(400));
      const fingerprint = path + JSON.stringify(body), prior = replay.get(key);
      if (key && prior) return prior.fingerprint === fingerprint ? route.fulfill({ status: 201, json: prior.row }) : route.fulfill(problem(409));
      if (create) {
        if (auth.employee.tenantId !== 'tenant-north' || !orders.rows.some(o => o.id === create[1])) return route.fulfill(problem(404));
        if (visible().some(e => e.repairOrderId === create[1])) return route.fulfill(problem(409));
        const revision: EstimateRevision = { id: '00000000-0000-4007-8000-000000000001', sequence: 1,
          pricing: price(body as EstimateDraft), submittedAtUtc: null, expiresAtUtc: null };
        const row: Estimate = { id: '00000000-0000-4006-8000-000000000001', repairOrderId: create[1], estimateNumber: 'EST-00000001',
          status: 'Draft', version: 'v1', currentRevision: revision, revisions: [revision], history: [] };
        event(row, 'create'); estimates.rows.push(row); replay.set(key, { fingerprint, row: structuredClone(row) });
        return route.fulfill({ status: 201, json: row });
      }
      const row = visible().find(e => e.id === match?.[1]);
      if (!row) return route.fulfill(problem(404));
      if (body.version !== row.version) return route.fulfill(problem(409));
      if (action === 'draft' && row.status === 'Draft') row.currentRevision.pricing = price(body.draft);
      else if (action === 'submit' && row.status === 'Draft') {
        row.status = 'Submitted'; row.currentRevision.submittedAtUtc = now();
        row.currentRevision.expiresAtUtc = new Date(Date.now() + 14 * 86400000).toISOString();
      } else if (action === 'revise' && !['Draft', 'Cancelled'].includes(row.status)) {
        row.status = 'Draft'; row.currentRevision = { id: '00000000-0000-4007-8000-000000000002',
          sequence: row.currentRevision.sequence + 1, pricing: price(body.draft), submittedAtUtc: null, expiresAtUtc: null };
        row.revisions.push(row.currentRevision);
      } else if (['approve', 'decline'].includes(action) && row.status === 'Submitted' && body.revisionId === row.currentRevision.id &&
          body.evidence && (action !== 'decline' || body.reason?.trim())) {
        row.status = action === 'approve' ? 'Approved' : 'Declined';
      } else return route.fulfill(problem(409));
      row.revisions[row.revisions.length - 1] = row.currentRevision;
      row.version += 'x'; event(row, action);
      if (key) replay.set(key, { fingerprint, row: structuredClone(row) });
      return route.fulfill({ status: action === 'revise' ? 201 : 200, json: row });
    };
    await context.route('**/api/v1/estimates**', handler);
    await context.route('**/api/v1/repair-orders/*/estimates', handler);
    try { await use(estimates); } finally { for (const release of releases) release(); }
    if (unexpected.length) throw new Error('Unexpected estimate requests: ' + unexpected.join(', '));
  }, { auto: true }],
});
export { expect } from '@playwright/test';
