import { authTest as base } from './auth-api.fixture';
import type { Customer, CustomerPage, CustomerRequest } from '../src/app/customers/customer.models';

const endpoint = '/api/v1/customers';
const customer = (id: number, firstName: string, lastName: string): Customer => ({
  id: '00000000-0000-4000-8000-' + String(id).padStart(12, '0'),
  firstName, lastName, email: firstName.toLowerCase() + '@example.test',
  phoneNumber: '555-' + String(100 + id).padStart(4, '0'),
});

export const ada = customer(1, 'Ada', 'Lane');
export const bea = customer(2, 'Bea', 'Lane');
export const cy = customer(3, 'Cy', 'Reed');
export const dan = customer(4, 'Dan', 'Reed');
export const eve = customer(5, 'Eve', 'Stone');
export const fox = customer(6, 'Fox', 'Wren');

interface ApiFixture {
  rows: Customer[];
  blockedDeletes: Set<string>;
  requests: { method: string; id?: string; params: URLSearchParams }[];
}

export const test = base.extend<{ api: ApiFixture }>({
  api: async ({ context, baseURL, auth }, use) => {
    const origin = new URL(baseURL!).origin;
    const api: ApiFixture = {
      rows: [ada, bea, cy, dan, eve, fox].map(row => ({ ...row })),
      blockedDeletes: new Set(),
      requests: [],
    };
    let nextId = 7;
    const unexpected: string[] = [];

    // Every API request is intercepted before navigation. Unknown or non-loopback
    // destinations fail closed and never reach the transport.
    await context.route('**/*', async route => {
      const req = route.request();
      const url = new URL(req.url());
      const method = req.method();
      if (url.origin === origin && url.pathname.startsWith('/api/v1/auth/')) return route.fallback();
      if (url.origin === origin && !/^\/api(?:\/|$)/i.test(url.pathname) && method === 'GET') {
        return route.continue();
      }

      const problem = (status: number, title: string) =>
        route.fulfill({ status, contentType: 'application/problem+json', body: JSON.stringify({ status, title }) });
      // The dashboard also loads vehicles. More specific vehicle fixtures override this
      // fallback; customer-only tests receive a controlled empty page.
      if (url.origin === origin && url.pathname === '/api/v1/vehicles' && method === 'GET') {
        if (!auth.employee) return problem(401, 'Synthetic session expired');
        if (!auth.employee.permissions.includes('vehicles.read')) return problem(403, 'Forbidden');
        return route.fulfill({ json: { items: [], pageNumber: 1, pageSize: 5, totalCount: 0,
          totalPages: 0, hasNextPage: false, hasPreviousPage: false } });
      }
      const relativeId = url.pathname.startsWith(endpoint + '/') ? url.pathname.slice(endpoint.length + 1) : '';
      if (url.origin !== origin || (url.pathname !== endpoint && !/^[a-f0-9-]{36}$/.test(relativeId))) {
        unexpected.push(method + ' ' + url.pathname);
        return route.abort('blockedbyclient');
      }

      if (!auth.employee) return problem(401, 'Synthetic session expired');
      const id = relativeId || undefined;
      const params = url.searchParams;
      api.requests.push({ method, id, params });
      const index = api.rows.findIndex(row => row.id === id);

      if (method === 'GET' && !id) {
        const fields = ['firstName', 'lastName', 'email'] as const;
        const includes = (value: string, term: string) => value.toLowerCase().includes(term.toLowerCase());
        const search = params.get('search') ?? '';
        const matching = api.rows.filter(row =>
          fields.every(field => includes(row[field], params.get(field) ?? '')) &&
          [row.firstName + ' ' + row.lastName, row.email, row.phoneNumber].some(field => includes(field, search)));
        const sort = fields.find(field => field === params.get('sortBy'));
        const direction = params.get('sortDirection') === 'asc' ? 1 : -1;
        matching.sort((a, b) => direction * (sort ? a[sort].localeCompare(b[sort], 'en') : a.id.localeCompare(b.id)) ||
          a.id.localeCompare(b.id));
        const pageNumber = Number(params.get('pageNumber') ?? 1);
        const pageSize = Number(params.get('pageSize') ?? 10);
        const offset = (pageNumber - 1) * pageSize;
        const totalPages = Math.ceil(matching.length / pageSize);
        const response: CustomerPage = {
          items: matching.slice(offset, offset + pageSize), pageNumber, pageSize,
          totalCount: matching.length, totalPages, hasNextPage: pageNumber < totalPages,
          hasPreviousPage: pageNumber > 1,
        };
        return route.fulfill({ json: response });
      }

      if (id && index < 0) return problem(404, 'Customer not found');
      if (id && method === 'GET') return route.fulfill({ json: api.rows[index] });
      if (id && method === 'DELETE') {
        if (api.blockedDeletes.has(id)) return problem(409, 'Associated vehicles');
        api.rows.splice(index, 1);
        return route.fulfill({ status: 204 });
      }

      if ((!id && method === 'POST') || (id && method === 'PUT')) {
        const body = req.postDataJSON() as CustomerRequest;
        if (api.rows.some(row => row.id !== id && row.email.toLowerCase() === body.email.toLowerCase())) {
          return problem(409, 'Duplicate email');
        }
        const row = { ...body, id: id ?? customer(nextId++, '', '').id };
        if (id) api.rows[index] = row;
        else api.rows.push(row);
        return route.fulfill({ status: id ? 200 : 201, json: row });
      }

      unexpected.push(method + ' ' + url.pathname);
      return route.abort('blockedbyclient');
    });
    await use(api);
    if (unexpected.length) throw new Error('Unexpected browser requests: ' + unexpected.join(', '));
  },
});

export { expect } from '@playwright/test';
