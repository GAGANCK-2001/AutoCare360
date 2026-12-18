import type { Route } from '@playwright/test';
import { ada, bea, test as customerTest } from './customer-api.fixture';
import type { Vehicle, VehicleDetails, VehiclePage } from '../src/app/vehicles/vehicle.models';

const vehiclePath = '/api/v1/vehicles';
const customerPath = '/api/v1/customers';
const guid = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/;
const idFor = (n: number) => '00000000-0000-4001-8000-' + String(n).padStart(12, '0');

export const sampleVehicle: Vehicle = {
  id: idFor(1), customerId: ada.id, customerName: 'Ada Lane', registrationNumber: 'QA-101',
  make: 'Toyota', model: 'Corolla', year: 2021, createdAtUtc: '2024-01-01T00:00:00Z', updatedAtUtc: null,
};

interface Call {
  method: string;
  path: string;
  query: URLSearchParams;
  body?: unknown;
}

function gate() {
  let release!: () => void;
  const promise = new Promise<void>(resolve => { release = resolve; });
  return { promise, release };
}

type Fault = 'network' | 'server';
type RequestMatch = (call: Call) => boolean;

interface VehicleApi {
  rows: Vehicle[];
  calls: Call[];
  failNext(match: RequestMatch, fault: Fault): void;
  holdNext(match: RequestMatch): { started: Promise<void>; release: () => void };
}

export const test = customerTest.extend<{ vehicles: VehicleApi }>({
  vehicles: async ({ context, baseURL, api }, use) => {
    const origin = new URL(baseURL!).origin;
    let nextId = 7;
    const faults: { match: RequestMatch; fault: Fault }[] = [];
    const holds: { match: RequestMatch; started: ReturnType<typeof gate>; response: ReturnType<typeof gate> }[] = [];
    const allHolds: ReturnType<typeof gate>[] = [];
    const vehicles: VehicleApi = {
      rows: Array.from({ length: 6 }, (_, i) => ({
        ...sampleVehicle,
        id: idFor(i + 1),
        registrationNumber: 'QA-10' + (i + 1),
        year: 2021 + i % 3,
        createdAtUtc: new Date(Date.UTC(2024, 0, i + 1)).toISOString(),
        ...(i === 5 ? { customerId: bea.id, customerName: 'Bea Lane', make: 'Honda', model: 'Civic' } : {}),
      })),
      calls: [],
      failNext: (match, fault) => faults.push({ match, fault }),
      holdNext: match => {
        const started = gate();
        const response = gate();
        allHolds.push(response);
        holds.push({ match, started, response });
        return { started: started.promise, release: response.release };
      },
    };

    const problem = (route: Route, status: number, title: string) =>
      route.fulfill({ status, contentType: 'application/problem+json', body: JSON.stringify({ status, title }) });
    const includes = (value: string, part: string) => value.toLowerCase().includes(part.toLowerCase());

    // The inherited customer fixture remains the catch-all and blocks unknown
    // API and off-origin traffic. This layer can fulfill only explicit local paths.
    await context.route('**/api/v1/**', async route => {
      const request = route.request();
      const url = new URL(request.url());
      if (url.origin !== origin) return route.fallback();
      const method = request.method();
      const suffix = (path: string) => url.pathname.startsWith(path + '/') ? url.pathname.slice(path.length + 1) : '';
      const vehicleId = suffix(vehiclePath);
      const customerId = suffix(customerPath);
      const isCollectionCall = (path: string) => url.pathname === path && ['GET', 'POST'].includes(method);
      const isItemCall = (id: string) => guid.test(id) && ['GET', 'PUT', 'DELETE'].includes(method);
      const isVehicle = isCollectionCall(vehiclePath) || isItemCall(vehicleId);
      const isCustomer = isCollectionCall(customerPath) || isItemCall(customerId);
      if (!isVehicle && !isCustomer) return route.fallback();

      const call: Call = {
        method, path: url.pathname, query: url.searchParams,
        body: method === 'POST' || method === 'PUT' ? request.postDataJSON() : undefined,
      };
      vehicles.calls.push(call);
      const faultIndex = faults.findIndex(entry => entry.match(call));
      if (faultIndex >= 0) {
        const [{ fault }] = faults.splice(faultIndex, 1);
        return fault === 'network' ? route.abort('failed') : problem(route, 500, 'Synthetic server failure');
      }
      const holdIndex = holds.findIndex(entry => entry.match(call));
      if (holdIndex >= 0) {
        const [hold] = holds.splice(holdIndex, 1);
        hold.started.release();
        await hold.response.promise;
      }

      if (isCustomer) return route.fallback();
      const index = vehicles.rows.findIndex(row => row.id === vehicleId);
      if (vehicleId && index < 0 && ['GET', 'PUT', 'DELETE'].includes(method)) return problem(route, 404, 'Vehicle not found');
      if (method === 'GET' && vehicleId) return route.fulfill({ json: vehicles.rows[index] });
      if (method === 'GET') {
        const q = url.searchParams;
        const search = q.get('search') ?? '';
        const owner = q.get('customerId');
        const year = q.get('year');
        const results = vehicles.rows.filter(row => (!owner || row.customerId === owner) &&
          (!year || row.year === Number(year)) && includes(row.make, q.get('make') ?? '') &&
          includes(row.model, q.get('model') ?? '') &&
          [row.registrationNumber, row.make, row.model, row.customerName].some(value => includes(value, search)));
        const fields = ['registrationNumber', 'make', 'model', 'year', 'createdAtUtc'] as const;
        const sort = fields.find(field => q.get('sortBy') === field) ?? 'createdAtUtc';
        const direction = q.get('sortDirection') === 'asc' ? 1 : -1;
        results.sort((a, b) => direction * (a[sort] < b[sort] ? -1 : a[sort] > b[sort] ? 1 : 0) ||
          a.id.localeCompare(b.id));
        const pageNumber = Number(q.get('pageNumber') ?? 1);
        const pageSize = Number(q.get('pageSize') ?? 10);
        const totalPages = Math.ceil(results.length / pageSize);
        const offset = (pageNumber - 1) * pageSize;
        const response: VehiclePage = {
          items: results.slice(offset, offset + pageSize), pageNumber, pageSize,
          totalCount: results.length, totalPages,
          hasNextPage: pageNumber < totalPages, hasPreviousPage: pageNumber > 1 && totalPages > 0,
        };
        return route.fulfill({ json: response });
      }
      if (method === 'DELETE' && vehicleId) {
        vehicles.rows.splice(index, 1);
        return route.fulfill({ status: 204 });
      }
      if ((method === 'POST' && !vehicleId) || (method === 'PUT' && vehicleId)) {
        const body = call.body as VehicleDetails & { customerId?: string };
        const customerId = method === 'POST' ? body.customerId : vehicles.rows[index].customerId;
        const owner = api.rows.find(row => row.id === customerId);
        if (!owner) return problem(route, 404, 'Customer not found');
        const registrationNumber = body.registrationNumber.trim().toUpperCase();
        if (vehicles.rows.some(row => row.id !== vehicleId && row.registrationNumber === registrationNumber))
          return problem(route, 409, 'Duplicate registration');
        const record: Vehicle = {
          ...body, registrationNumber, id: vehicleId || idFor(nextId++),
          customerId: owner.id, customerName: owner.firstName + ' ' + owner.lastName,
          createdAtUtc: vehicleId ? vehicles.rows[index].createdAtUtc : '2024-02-01T00:00:00Z',
          updatedAtUtc: vehicleId ? '2024-02-02T00:00:00Z' : null,
        };
        if (vehicleId) vehicles.rows[index] = record;
        else vehicles.rows.push(record);
        return route.fulfill({ status: vehicleId ? 200 : 201, json: record });
      }
      return route.fallback();
    });

    try {
      await use(vehicles);
    } finally {
      for (const response of allHolds) response.release();
    }
  },
});

export { expect } from './customer-api.fixture';
