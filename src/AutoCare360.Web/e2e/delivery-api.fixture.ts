import { test as base } from './customer-api.fixture';
import type { Delivery, DeliverySource } from '../src/app/vehicle-delivery/delivery.models';

export const source: DeliverySource = { orderId: '00000000-0000-4000-8000-000000000101',
  executionId: '00000000-0000-4000-8000-000000000102', invoiceId: '00000000-0000-4000-8000-000000000103',
  estimateId: '00000000-0000-4000-8000-000000000104', revisionId: '00000000-0000-4000-8000-000000000105', version: 'A'.repeat(64) };
const id = '00000000-0000-4000-8000-000000000106';
interface State { row: Delivery | null; fail: number | null; keys: string[]; pending?: () => Promise<void>; changedSource: boolean; reads: string[] }
export const test = base.extend<{ delivery: State }>({
  delivery: [async ({ context, baseURL, auth }, use) => {
    auth.employee = { ...auth.employee!, permissions: ['workspace.read','account.self','vehicle-delivery.read',
      'vehicle-delivery.prepare','vehicle-delivery.complete','vehicle-delivery.cancel'] };
    const state: State = { row: null, fail: null, keys: [], changedSource: false, reads: [] };
    const unexpected: string[] = [], origin = new URL(baseURL!).origin;
    const replay = new Map<string, Delivery>();
    await context.route('**/api/v1/**', async route => {
      const req = route.request(), url = new URL(req.url()), path = url.pathname, method = req.method();
      if (url.origin !== origin) { unexpected.push('off-origin'); return route.abort('blockedbyclient'); }
      if (path.startsWith('/api/v1/auth/')) return route.fallback();
      const root = '/api/v1/vehicle-deliveries', detail = root + '/' + id;
      const valid = method === 'GET' && [root, root + '/eligible', detail].includes(path) ||
        method === 'POST' && [root, detail + '/complete', detail + '/cancel'].includes(path);
      if (!valid) { unexpected.push(method + ' ' + path); return route.abort('blockedbyclient'); }
      const problem = (status: number) => route.fulfill({ status, contentType: 'application/problem+json', json: { status } });
      if (!auth.employee?.permissions.includes('vehicle-delivery.read')) return problem(403);
      if (state.pending && method === 'POST') { const wait = state.pending; state.pending = undefined; await wait(); }
      if (method === 'GET') state.reads.push(path);
      if (method === 'POST') state.keys.push((await req.allHeaders())['idempotency-key'] ?? '');
      if (state.fail !== null) { const fail = state.fail; state.fail = null; return fail ? problem(fail) : route.abort('failed'); }
      if (method === 'GET') {
        if (path === root + '/eligible') return route.fulfill({ json: { items: state.row ? [] : [source], pageNumber: 1, pageSize: 10, totalCount: +!state.row } });
        if (path === root) return route.fulfill({ json: { items: state.row ? [state.row] : [], pageNumber: 1, pageSize: 10, totalCount: +!!state.row } });
        return state.row ? route.fulfill({ json: state.row }) : problem(404);
      }
      const headers = await req.allHeaders(), key = headers['idempotency-key'];
      if (!key || !headers['x-xsrf-token']) return problem(400);
      if (replay.has(key)) return route.fulfill({ json: replay.get(key) });
      const body = req.postDataJSON();
      const permission = path === root ? 'prepare' : path.endsWith('/complete') ? 'complete' : 'cancel';
      if (!auth.employee.permissions.includes('vehicle-delivery.' + permission)) return problem(403);
      if (path === root) {
        if (state.row || body.orderId !== source.orderId || body.sourceVersion !== source.version) return problem(409);
        state.row = { ...source, id, state: 'Ready', sourceVersion: source.version, version: 'AAAAAAAAAAA=',
          plannedPickupUtc: body.plannedPickupUtc, handover: null, completedBy: null, completedAtUtc: null, history: [] };
      } else {
        if (!state.row || state.row.state !== 'Ready' || body.version !== state.row.version ||
            (state.changedSource && path.endsWith('/complete'))) return problem(409);
        state.row = { ...state.row, state: path.endsWith('/complete') ? 'Completed' : 'Cancelled',
          handover: body.handover ?? null, version: 'BBBBBBBBBBB=' };
      }
      state.row.history.push({ action: permission, actorId: 'synthetic-actor', atUtc: '2026-01-01T00:00:00Z', reason: body.reason ?? null });
      replay.set(key, structuredClone(state.row));
      return route.fulfill({ json: state.row });
    });
    await use(state);
    if (unexpected.length) throw new Error('Unexpected delivery requests: ' + unexpected.join(', '));
  }, { auto: true }],
});
export { expect } from '@playwright/test';