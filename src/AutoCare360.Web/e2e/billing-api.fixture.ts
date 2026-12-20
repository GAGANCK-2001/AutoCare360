import { test as base } from './customer-api.fixture';
import type { Invoice, EligibleOrder, Payment } from '../src/app/billing/billing.models';

export const order: EligibleOrder = { orderId: '00000000-0000-4000-8000-000000000101',
  executionId: '00000000-0000-4000-8000-000000000102', estimateId: '00000000-0000-4000-8000-000000000103',
  revisionId: '00000000-0000-4000-8000-000000000104', executionVersion: 'AAAAAAAAAAA=' };
export const invoice: Invoice = { id: '00000000-0000-4000-8000-000000000105', number: null, state: 0,
  currency: 'USD', total: 32.4, allocated: 0, outstanding: 32.4, version: 'AAAAAAAAAAA=',
  snapshot: { ...order, authorizationId: 'synthetic', inspectionSequence: 5,
    policy: { currency: 'USD', minorUnits: 2, version: 'synthetic' }, net: 30, tax: 2.4, total: 32.4,
    lines: [{ lineIndex: 0, taskId: 'synthetic-task', laborRecordId: null, issueIds: ['synthetic-issue'], returnIds: [], quantity: 3,
      price: { type: 'Part', description: 'Synthetic part', quantity: 3, unitRate: 10, discountRate: 0, taxRate: .08,
        gross: 30, discount: 0, net: 30, tax: 2.4, total: 32.4 } }] }, history: [] };
interface State { row: Invoice; exists: boolean; payments: Payment[]; fail: number | null; keys: string[]; hold?: { started: Promise<void>; release: () => void }; pending?: () => Promise<void> }
export const test = base.extend<{ billing: State }>({
  billing: [async ({ context, baseURL, auth }, use) => {
    auth.employee = { ...auth.employee!, permissions: ['workspace.read','account.self','billing.read','billing.draft',
      'billing.issue','payments.read','payments.record','payments.reverse'] };
    const state: State = { row: structuredClone(invoice), exists: false, payments: [], fail: null, keys: [] };
    const unexpected: string[] = [], origin = new URL(baseURL!).origin;
    const replay = new Map<string, Invoice>();
    await context.route('**/api/v1/**', async route => {
      const req = route.request(), url = new URL(req.url()), path = url.pathname, method = req.method();
      if (url.origin !== origin) { unexpected.push('off-origin'); return route.abort('blockedbyclient'); }
      if (path.startsWith('/api/v1/auth/')) return route.fallback();
      const root = '/api/v1/invoices', id = root + '/' + invoice.id;
      const valid = (method === 'GET' && [root, id, id + '/payments', '/api/v1/billing/eligible-orders'].includes(path)) ||
        (method === 'POST' && [ '/api/v1/repair-orders/' + order.orderId + '/invoices', id + '/issue', id + '/payments', id + '/payments/reverse' ].includes(path)) ||
        (method === 'PUT' && path === id + '/draft');
      if (!valid) { unexpected.push(method + ' ' + path); return route.abort('blockedbyclient'); }
      if (state.pending && method !== 'GET') { const pending = state.pending; state.pending = undefined; await pending(); }
      const problem = (status: number) => route.fulfill({ status, contentType: 'application/problem+json', json: { status } });
      if (state.fail !== null) { const status = state.fail; state.fail = null; return status ? problem(status) : route.abort('failed'); }
      if (method === 'GET') {
        if (path.endsWith('eligible-orders')) return route.fulfill({ json: { items: state.exists ? [] : [order], pageNumber: 1, pageSize: 10, totalCount: +!state.exists } });
        if (path === root) return route.fulfill({ json: { items: state.exists ? [state.row] : [], pageNumber: 1, pageSize: 10, totalCount: +state.exists } });
        return state.exists ? route.fulfill({ json: path.endsWith('/payments') ? state.payments : state.row }) : problem(404);
      }
      const headers = await req.allHeaders(), key = headers['idempotency-key'];
      if (!key || !headers['x-xsrf-token']) return problem(400);
      state.keys.push(key);
      if (replay.has(key)) return route.fulfill({ json: replay.get(key) });
      const body = req.postDataJSON() as Record<string, string | number>;
      if (!path.includes('/repair-orders/') && body['version'] !== state.row.version) return problem(409);
      if (path.includes('/repair-orders/')) { if (state.exists) return problem(409); state.exists = true; }
      else if (path.endsWith('/issue')) state.row = { ...state.row, state: 1, number: 'INV-00000001' };
      else if (path.endsWith('/reverse')) {
        const payment = state.payments.find(p => p.id === body['paymentId']);
        if (!payment || payment.reversed) return problem(409);
        payment.reversed = true; state.row.allocated -= payment.amount; state.row.outstanding += payment.amount;
      } else if (path.endsWith('/payments')) {
        const amount = Number(body['amount']); if (amount > state.row.outstanding) return problem(409);
        state.payments.push({ id: '00000000-0000-4000-8000-000000000106', amount, currency: 'USD', method: String(body['method']), receivedAtUtc: String(body['receivedAtUtc']), reversed: false });
        state.row.allocated += amount; state.row.outstanding -= amount;
      }
      state.row.version += 'x'; replay.set(key, structuredClone(state.row));
      return route.fulfill({ json: state.row });
    });
    await use(state);
    if (unexpected.length) throw new Error('Unexpected billing requests: ' + unexpected.join(', '));
  }, { auto: true }],
});
export { expect } from '@playwright/test';
