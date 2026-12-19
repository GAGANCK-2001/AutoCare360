import { test as base } from './service-request-api.fixture';
import type { RepairOrder } from '../src/app/repair-orders/repair-order.models';
import type { Route } from '@playwright/test';

interface Orders {
  rows: RepairOrder[];
  tenantByOrder: Map<string, string>;
  calls: { id: string; key: string; version: string }[];
  failNext(status: number): void;
}
export const test = base.extend<{ orders: Orders }>({
  orders: [async ({ context, baseURL, auth, requests }, use) => {
    if (auth.employee) auth.employee = { ...auth.employee,
      permissions: [...auth.employee.permissions, 'repair-orders.read', 'repair-orders.convert'] };
    requests.rows[0].status = 'CheckedIn';
    const source = requests.rows[0];
    const initial: RepairOrder = {
      id: '00000000-0000-4003-8000-000000000001', orderNumber: 'RO-00000001',
      sourceRequestId: '00000000-0000-4002-8000-000000000099', sourceRequestNumber: 'SR-00000099',
      customerId: source.customerId, vehicleId: source.vehicleId, status: 'Open', intake: structuredClone(source.details),
      createdById: 'synthetic', createdAtUtc: '2030-01-01T00:00:00Z', version: 'order-v1',
    };
    const faults: number[] = [];
    const replay = new Map<string, { fingerprint: string; order: RepairOrder }>();
    const orders: Orders = { rows: [initial], tenantByOrder: new Map([[initial.id, 'tenant-north']]), calls: [], failNext: status => faults.push(status) };
    const origin = new URL(baseURL!).origin;
    const problem = (route: Route, status: number) => status === 0 ? route.abort('failed') :
      route.fulfill({ status, contentType: 'application/problem+json', json: { status, title: 'Synthetic problem' } });
    await context.route('**/api/v1/repair-orders**', async route => {
      const req = route.request(), url = new URL(req.url());
      if (url.origin !== origin || req.method() !== 'GET') return route.abort('blockedbyclient');
      if (faults.length) return problem(route, faults.shift()!);
      if (!auth.employee?.permissions.includes('repair-orders.read')) return problem(route, 403);
      if (url.pathname === '/api/v1/repair-orders') {
        const pageNumber = Number(url.searchParams.get('pageNumber') ?? 1), pageSize = Number(url.searchParams.get('pageSize') ?? 10);
        const visible = orders.rows.filter(x => orders.tenantByOrder.get(x.id) === auth.employee?.tenantId);
        const totalCount = visible.length, totalPages = Math.ceil(totalCount / pageSize);
        return route.fulfill({ json: { items: visible.slice((pageNumber - 1) * pageSize, pageNumber * pageSize),
          pageNumber, pageSize, totalCount, totalPages, hasPreviousPage: pageNumber > 1 && totalPages > 0, hasNextPage: pageNumber < totalPages } });
      }
      const row = orders.rows.find(x => url.pathname === '/api/v1/repair-orders/' + x.id && orders.tenantByOrder.get(x.id) === auth.employee?.tenantId);
      return row ? route.fulfill({ json: row }) : problem(route, 404);
    });
    await context.route('**/api/v1/service-requests/*/convert', async route => {
      const req = route.request(), url = new URL(req.url());
      if (url.origin !== origin || req.method() !== 'POST') return route.abort('blockedbyclient');
      const headers = await req.allHeaders(), key = headers['idempotency-key'] ?? '';
      const version = (req.postDataJSON() as { version: string }).version;
      const id = url.pathname.split('/').at(-2)!;
      orders.calls.push({ id, key, version });
      if (!headers['x-xsrf-token'] || !key) return problem(route, 400);
      if (!auth.employee?.permissions.includes('repair-orders.convert')) return problem(route, 403);
      if (faults.length) return problem(route, faults.shift()!);
      const scopedKey = auth.employee.tenantId + ':' + auth.employee.userId + ':' + key;
      const fingerprint = id + ':' + version, prior = replay.get(scopedKey);
      if (prior) return prior.fingerprint === fingerprint ? route.fulfill({ status: 201, json: prior.order }) : problem(route, 409);
      const row = requests.rows.find(x => x.id === id);
      if (!row || auth.employee?.tenantId !== 'tenant-north') return problem(route, 404);
      if (row.status !== 'CheckedIn' || row.version !== version) return problem(route, 409);
      const n = orders.rows.length + 1;
      const order: RepairOrder = { ...initial, id: '00000000-0000-4003-8000-' + String(n).padStart(12, '0'),
        orderNumber: 'RO-' + String(n).padStart(8, '0'), sourceRequestId: id, sourceRequestNumber: row.requestNumber,
        customerId: row.customerId, vehicleId: row.vehicleId, intake: structuredClone(row.details) };
      orders.tenantByOrder.set(order.id, auth.employee!.tenantId);
      orders.rows.unshift(order); row.status = 'Converted'; row.version += 'x';
      row.history.push({ previous: 'CheckedIn', current: 'Converted', actorId: 'synthetic', atUtc: order.createdAtUtc, action: 'Converted' });
      replay.set(scopedKey, { fingerprint, order });
      return route.fulfill({ status: 201, json: order });
    });
    await use(orders);
  }, { auto: true }],
});
export { expect } from '@playwright/test';
