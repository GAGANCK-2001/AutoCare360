import { test as base, expect } from './customer-api.fixture';
import type { StockBalance, StockPart } from '../src/app/inventory/stock.models';

const part: StockPart = { id: '00000000-0000-4000-8000-000000000201', sku: 'SYNTH-FILTER', description: 'Synthetic oil filter', unit: 'each' };
const loc = { id: '00000000-0000-4000-8000-000000000202', workshopId: '00000000-0000-4000-8000-000000000203' };
const balance: StockBalance = { id: '00000000-0000-4000-8000-000000000204', partId: part.id, locationId: loc.id,
  onHand: 10, reserved: 2, damaged: 1, available: 7, version: 'AAAAAAAAAAA=' };
const adjustment = { id: '00000000-0000-4000-8000-000000000205', balanceId: balance.id, delta: -1, damaged: false,
  reason: 'Synthetic count', requestedBy: 'other-manager', requestedAtUtc: '2026-01-01T12:00:00Z', approvedBy: null, approvedAtUtc: null, version: balance.version };
const test = base.extend<{ stock: { calls: string[] } }>({
  stock: [async ({ context, baseURL, auth, api }, use) => {
    auth.employee = { ...auth.employee!, userId: 'manager', roles: ['workshop-manager'],
      permissions: ['workspace.read','account.self','inventory.read','inventory.history','inventory.reserve','inventory.adjust-approve'] };
    const calls: string[] = [], origin = new URL(baseURL!).origin;
    let approved = false;
    await context.route('**/api/v1/inventory/**', async route => {
      const req = route.request(), url = new URL(req.url()), path = url.pathname.split('/').at(-1)!;
      if (url.origin !== origin) return route.abort();
      calls.push(req.method() + ' ' + path);
      if (req.method() === 'GET') {
        if (path === 'location') return route.fulfill({ json: loc });
        const rows: Record<string, unknown[]> = { parts: [part], balances: [balance], orders: [{ id: '00000000-0000-4000-8000-000000000206', orderNumber: 'RO-00000001' }],
          reservations: [], adjustments: [{ ...adjustment, approvedBy: approved ? 'manager' : null }], movements: [] };
        if (!(path in rows)) return route.abort();
        return route.fulfill({ json: { items: rows[path], pageNumber: 1, pageSize: 10, totalCount: rows[path].length } });
      }
      if (req.method() === 'POST' && path === 'approve' && (await req.allHeaders())['idempotency-key']) {
        approved = true; return route.fulfill({ json: { adjustment: { ...adjustment, approvedBy: 'manager' } } });
      }
      return route.abort();
    });
    await use({ calls });
  }, { auto: true }],
});
test('manager sees balances and independently approves an adjustment', async ({ page, stock }) => {
  await page.goto('/inventory');
  await expect(page.getByText('SYNTH-FILTER')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Register part' })).toHaveCount(0);
  await page.getByRole('button', { name: 'Balances' }).click();
  await expect(page.getByRole('cell', { name: '7', exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Adjustments' }).click();
  await page.getByRole('button', { name: 'Approve', exact: true }).click();
  await page.getByRole('button', { name: 'Confirm' }).click();
  await expect(page.getByText('Inventory change saved.')).toBeVisible();
  expect(stock.calls).toContain('POST approve');
  if (process.env['INVENTORY_SCREENSHOTS'] === '1') {
    await page.screenshot({ path: '../../docs/screenshots/ac-009c/adjustments.png', fullPage: true });
  }
});
test('inventory manager can register the first part', async ({ page, auth, stock }) => {
  auth.employee = { ...auth.employee!, roles: ['inventory-manager'], permissions: ['workspace.read','account.self','inventory.read','inventory.catalog','inventory.receive'] };
  await page.goto('/inventory');
  await page.getByRole('button', { name: 'Register part' }).click();
  await expect(page.getByLabel('SKU *')).toBeVisible();
  await page.getByRole('button', { name: 'Cancel' }).click();
  await expect(page.getByRole('button', { name: 'Adjustments' })).toHaveCount(0);
  if (process.env['INVENTORY_SCREENSHOTS'] === '1') {
    await page.screenshot({ path: '../../docs/screenshots/ac-009c/parts.png', fullPage: true });
  }
});
