import { test as base } from './vehicle-api.fixture';
import type { Route } from '@playwright/test';
import type { ServiceRequest, CreateRequest } from '../src/app/service-requests/service-request.models';
import { ada, bea } from './customer-api.fixture';

const path = '/api/v1/service-requests';
const id = (n: number) => '00000000-0000-4002-8000-' + String(n).padStart(12, '0');
const vehicleId = (n: number) => '00000000-0000-4001-8000-' + String(n).padStart(12, '0');
export const sampleRequest: ServiceRequest = {
  id: id(1), requestNumber: 'SR-00000001', customerId: ada.id, vehicleId: vehicleId(1),
  details: { type: 'Diagnostic', source: 'WalkIn', priority: 'Normal', reportedConcerns: 'Synthetic warning',
    items: ['Inspect warning'], notes: null, odometer: null, odometerUnit: null },
  status: 'New', appointmentUtc: null, appointmentTimeZone: null, checkedInAtUtc: null, cancellationReason: null,
  createdById: 'synthetic', updatedById: 'synthetic', createdAtUtc: '2030-01-01T00:00:00Z',
  updatedAtUtc: null, version: 'v1',
  history: [{ previous: null, current: 'New', actorId: 'synthetic', atUtc: '2030-01-01T00:00:00Z', action: 'Created' }],
};
export const requestPermissions = ['service-requests.read', 'service-requests.write', 'service-requests.schedule',
  'service-requests.check-in', 'service-requests.cancel'];
interface Call { method: string; path: string; query: URLSearchParams; body: Record<string, unknown> | null; key?: string }
type Match = (call: Call) => boolean;
function gate() {
  let release!: () => void;
  const promise = new Promise<void>(resolve => release = resolve);
  return { promise, release };
}
interface RequestsApi {
  rows: ServiceRequest[]; calls: Call[];
  failNext(match: Match, status: number): void;
  holdNext(match: Match): { started: Promise<void>; release: () => void };
}
export const test = base.extend<{ requests: RequestsApi }>({
  requests: [async ({ context, baseURL, auth, vehicles }, use) => {
    const origin = new URL(baseURL!).origin;
    if (auth.employee) auth.employee = { ...auth.employee, permissions: [...auth.employee.permissions, ...requestPermissions] };
    const faults: { match: Match; status: number }[] = [];
    const holds: { match: Match; started: ReturnType<typeof gate>; finish: ReturnType<typeof gate> }[] = [];
    const cleanup: ReturnType<typeof gate>[] = [];
    const unexpected: string[] = [];
    const replay = new Map<string, { body: string; row: ServiceRequest }>();
    let sequence = 1;
    const requests: RequestsApi = {
      rows: Array.from({ length: 6 }, (_, i) => ({ ...structuredClone(sampleRequest), id: id(i + 1),
        requestNumber: 'SR-' + String(i + 1).padStart(8, '0'),
        customerId: i === 5 ? bea.id : ada.id, vehicleId: vehicleId(i + 1),
        details: { ...sampleRequest.details, priority: i % 2 ? 'High' : 'Normal' } })),
      calls: [],
      failNext: (match, status) => faults.push({ match, status }),
      holdNext: match => {
        const started = gate(), finish = gate(); cleanup.push(finish); holds.push({ match, started, finish });
        return { started: started.promise, release: finish.release };
      },
    };
    sequence = requests.rows.length;
    const problem = (route: Route, status: number) => route.fulfill({ status, contentType: 'application/problem+json',
      json: { status, title: 'Synthetic problem' } });
    await context.route('**/api/v1/service-requests**', async route => {
      const req = route.request(), url = new URL(req.url()), method = req.method();
      if (url.origin !== origin || !(url.pathname === path || url.pathname.startsWith(path + '/'))) return route.fallback();
      const suffix = url.pathname.slice(path.length).split('/').filter(Boolean);
      const [requestId, action] = suffix;
      if (suffix.length > 2 || (method === 'GET' && action) ||
          !((!requestId && ['GET', 'POST'].includes(method)) ||
            (requestId && !action && ['GET', 'PUT'].includes(method)) ||
            (requestId && ['schedule', 'check-in', 'cancel'].includes(action) && method === 'POST'))) {
        unexpected.push(method + ' ' + url.pathname); return route.abort('blockedbyclient');
      }
      if (!auth.employee) return problem(route, 401);
      const body = method === 'GET' ? null : req.postDataJSON() as Record<string, unknown>;
      const headers = await req.allHeaders();
      const call = { method, path: url.pathname, query: url.searchParams, body, key: headers['idempotency-key'] };
      requests.calls.push(call);
      if (method !== 'GET' && !headers['x-xsrf-token']) return problem(route, 400);
      const fault = faults.findIndex(f => f.match(call));
      if (fault >= 0) {
        const [{ status }] = faults.splice(fault, 1);
        return status === 0 ? route.abort('failed') : problem(route, status);
      }
      const held = holds.findIndex(h => h.match(call));
      if (held >= 0) {
        const [h] = holds.splice(held, 1); h.started.release(); await h.finish.promise;
        if (req.isNavigationRequest()) return;
      }
      const index = requests.rows.findIndex(r => r.id === requestId);
      if (requestId && index < 0) return problem(route, 404);
      if (method === 'GET' && requestId) return route.fulfill({ json: requests.rows[index] });
      if (method === 'GET') {
        const q = url.searchParams, search = (q.get('search') ?? '').toLowerCase();
        const rows = requests.rows.filter(r => (!q.get('customerId') || r.customerId === q.get('customerId')) &&
          (!q.get('vehicleId') || r.vehicleId === q.get('vehicleId')) &&
          (!q.get('status') || r.status === q.get('status')) && (!q.get('priority') || r.details.priority === q.get('priority')) &&
          (!q.get('type') || r.details.type === q.get('type')) && (!q.get('source') || r.details.source === q.get('source')) &&
          (r.requestNumber + ' ' + r.details.reportedConcerns).toLowerCase().includes(search));
        const field = q.get('sortBy') ?? 'createdAtUtc';
        const value = (r: ServiceRequest) => field === 'priority' ? r.details.priority :
          field === 'requestNumber' ? r.requestNumber : field === 'status' ? r.status :
          field === 'appointmentUtc' ? r.appointmentUtc ?? '' : r.createdAtUtc;
        rows.sort((a, b) => (q.get('sortDirection') === 'asc' ? 1 : -1) * value(a).localeCompare(value(b)) || a.id.localeCompare(b.id));
        const pageNumber = Number(q.get('pageNumber') ?? 1), pageSize = Number(q.get('pageSize') ?? 10);
        const totalPages = Math.ceil(rows.length / pageSize);
        return route.fulfill({ json: { items: rows.slice((pageNumber - 1) * pageSize, pageNumber * pageSize),
          pageNumber, pageSize, totalCount: rows.length, totalPages, hasPreviousPage: pageNumber > 1 && totalPages > 0,
          hasNextPage: pageNumber < totalPages } });
      }
      if (method === 'POST' && !requestId) {
        if (!call.key) return problem(route, 400);
        const prior = replay.get(call.key), fingerprint = JSON.stringify(body);
        if (prior) return prior.body === fingerprint ? route.fulfill({ status: 201, json: prior.row }) : problem(route, 409);
        const input = body as unknown as CreateRequest;
        if (!input.reportedConcerns?.trim()) return problem(route, 400);
        if (!vehicles.rows.some(v => v.id === input.vehicleId && v.customerId === input.customerId)) return problem(route, 404);
        const n = ++sequence;
        const { customerId, vehicleId, ...details } = input;
        const row: ServiceRequest = { ...structuredClone(sampleRequest), id: id(n), requestNumber: 'SR-' + String(n).padStart(8, '0'),
          customerId, vehicleId, details, version: 'v' + n };
        requests.rows.push(row); replay.set(call.key, { body: fingerprint, row });
        return route.fulfill({ status: 201, json: row });
      }
      const row = requests.rows[index];
      if (!body || body['version'] !== row.version) return problem(route, 409);
      if (row.status === 'Cancelled') return problem(route, 409);
      const previous = row.status;
      if (method === 'PUT') {
        const { version: _version, ...details } = body;
        if (row.status === 'CheckedIn' && ['type', 'source', 'priority', 'reportedConcerns', 'items'].some(k =>
          JSON.stringify(details[k]) !== JSON.stringify(row.details[k as keyof typeof row.details]))) return problem(route, 409);
        row.details = details as unknown as typeof row.details;
      } else if (action === 'schedule') {
        if (!['New', 'Scheduled'].includes(row.status)) return problem(route, 409);
        row.status = 'Scheduled'; row.appointmentTimeZone = 'America/Chicago'; row.appointmentUtc = '2030-06-15T15:30:00Z';
      } else if (action === 'check-in') {
        if (!['New', 'Scheduled'].includes(row.status)) return problem(route, 409);
        row.status = 'CheckedIn';
      } else if (action === 'cancel') {
        if (!String(body['reason'] ?? '').trim()) return problem(route, 400);
        row.status = 'Cancelled'; row.cancellationReason = String(body['reason']);
      }
      row.version += 'x';
      row.history.push({ previous, current: row.status, actorId: 'synthetic', atUtc: '2030-01-02T00:00:00Z',
        action: action ?? 'Updated' });
      return route.fulfill({ json: row });
    });
    try { await use(requests); } finally { for (const h of cleanup) h.release(); }
    if (unexpected.length) throw new Error('Unexpected service requests: ' + unexpected.join(', '));
  }, { auto: true }],
});
export { expect } from '@playwright/test';
