import { authTest as base } from './auth-api.fixture';
import type { HistoryItem } from '../src/app/service-history/history.service';

export const first = '00000000-0000-4000-8000-000000000101';
export const second = '00000000-0000-4000-8000-000000000102';
export const item: HistoryItem = { deliveryId: 'synthetic-delivery', completedAtUtc: '2026-01-01T12:00:00Z',
  orderId: 'synthetic-order', executionId: 'synthetic-execution', estimateId: 'synthetic-estimate',
  revisionId: 'synthetic-revision', invoiceId: 'synthetic-invoice' };
interface HistoryFixture { status: number; requests: string[]; delayed?: () => Promise<void> }
export const test = base.extend<{ historyApi: HistoryFixture }>({
  historyApi: [async ({ context, baseURL, auth }, use) => {
    auth.employee = { ...auth.employee!, roles: ['workshop-manager'], permissions: [
      'workspace.read', 'account.self', 'vehicles.read', 'service-history.read', 'repair-orders.read'] };
    const state: HistoryFixture = { status: 0, requests: [] };
    const origin = new URL(baseURL!).origin, unexpected: string[] = [];
    await context.route('**/*', async route => {
      const req = route.request(), url = new URL(req.url()), path = url.pathname;
      if (url.origin !== origin) { unexpected.push('off-origin'); return route.abort('blockedbyclient'); }
      if (path.startsWith('/api/v1/auth/')) return route.fallback();
      if (!path.startsWith('/api/') && req.method() === 'GET') return route.continue();
      const fail = (status: number) => route.fulfill({ status, contentType: 'application/problem+json', json: { status, detail: "private diagnostic" } });
      if (req.method() !== 'GET') { unexpected.push(req.method() + ' ' + path); return route.abort('blockedbyclient'); }
      if (path === '/api/v1/vehicles') {
        if (!auth.employee?.permissions.includes('vehicles.read')) return fail(403);
        if (url.searchParams.get('search') || url.searchParams.get('customerId')) {
          unexpected.push('unexpected vehicle search'); return route.abort('blockedbyclient');
        }
        return route.fulfill({ json: { items: [
          { id: first, registrationNumber: 'SYN-101', make: 'Test', model: 'One' },
          { id: second, registrationNumber: 'SYN-102', make: 'Test', model: 'Two' },
        ], pageNumber: 1, pageSize: 10, totalCount: 2 } });
      }
      const match = path.match(/^\/api\/v1\/vehicles\/([^/]+)\/service-history$/);
      if (!match || ![first, second].includes(match[1])) {
        unexpected.push(path); return route.abort('blockedbyclient');
      }
      state.requests.push(path + url.search);
      if (!auth.employee?.permissions.includes('service-history.read')) return fail(403);
      if (state.delayed) { const wait = state.delayed; state.delayed = undefined; await wait(); }
      if (state.status) return fail(state.status);
      const page = Number(url.searchParams.get('pageNumber')), size = Number(url.searchParams.get('pageSize'));
      const total = match[1] === first ? 11 : 0;
      return route.fulfill({ json: { items: total && page === 1 ? [{ ...item, customerEmail: "private@example.test", amount: 12345, paymentMethod: "private-payment", recipientReference: "private-reference", notes: "private-notes", employeeId: "private-employee", claimId: "private-claim" }] : [], pageNumber: page, pageSize: size, totalCount: total } });
    });
    await use(state);
    if (unexpected.length) throw new Error('Unexpected requests: ' + unexpected.join(', '));
  }, { auto: true }],
});
export { expect } from '@playwright/test';
