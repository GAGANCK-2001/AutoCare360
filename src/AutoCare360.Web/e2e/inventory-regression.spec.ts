import { test as base, expect } from './customer-api.fixture';
import type { StockAdjustment, StockBalance, StockPart, StockReservation } from '../src/app/inventory/stock.models';

const id = (n: number) => '00000000-0000-4000-8000-' + String(n).padStart(12, '0');
const part: StockPart = { id: id(1), sku: 'TEST-FILTER', description: 'Synthetic filter', unit: 'each' };
const location = { id: id(2), workshopId: id(3) };
const balance: StockBalance = { id: id(4), partId: part.id, locationId: location.id, onHand: 10, reserved: 0, damaged: 0, available: 10, version: 'AAAAAAAAAAA=' };
const adjustment: StockAdjustment = { id: id(5), balanceId: balance.id, delta: -1, damaged: false, reason: 'Synthetic count',
  requestedBy: 'stock-user', requestedAtUtc: '2026-01-01T12:00:00Z', approvedBy: null, approvedAtUtc: null, version: balance.version };
const test = base.extend<{ stock: { writes: { path: string; body: Record<string, unknown>; key: string }[]; fail: number } }>({
  stock: [async ({ context, baseURL, auth, api }, use) => {
    const origin = new URL(baseURL!).origin;
    auth.employee = { ...auth.employee!, userId: 'manager', roles: ['workshop-manager'],
      permissions: ['workspace.read','account.self','inventory.read','inventory.history','inventory.reserve','inventory.adjust-approve'] };
    const state = { writes: [] as { path: string; body: Record<string, unknown>; key: string }[], fail: 0 };
    let reservation: StockReservation | null = null, approved = false;
    const unexpected: string[] = [];
    await context.route('**/api/v1/inventory/**', async route => {
      const req = route.request(), url = new URL(req.url()), path = url.pathname.slice('/api/v1/inventory/'.length);
      const problem = (status: number) => route.fulfill({ status, contentType: 'application/problem+json', json: { status, title: 'Synthetic failure' } });
      if (url.origin !== origin) { unexpected.push('off-origin'); return route.abort(); }
      if (req.method() === 'GET') {
        if (path === 'location') return route.fulfill({ json: location });
        const rows: Record<string, unknown[]> = { parts: [part], balances: [balance],
          orders: [{ id: id(6), orderNumber: 'RO-00000001' }], reservations: reservation ? [reservation] : [],
          adjustments: [{ ...adjustment, approvedBy: approved ? 'manager' : null }],
          movements: [{ id: id(7), balanceId: balance.id, kind: 'receipt', quantity: 10, atUtc: '2026-01-01T12:00:00Z', reference: 'DELIVERY-1' }] };
        if (!(path in rows)) { unexpected.push(path); return route.abort(); }
        return route.fulfill({ json: { items: rows[path], pageNumber: Number(url.searchParams.get('pageNumber') ?? 1), pageSize: 10, totalCount: rows[path].length } });
      }
      const headers = await req.allHeaders();
      const key = headers['idempotency-key'];
      if (req.method() !== 'POST' || !key || !headers['x-xsrf-token']?.startsWith('synthetic-csrf-') || ![ 'balances/' + balance.id + '/reservations',
        'reservations/' + id(8) + '/release', 'adjustments/' + adjustment.id + '/approve',
        'balances/' + balance.id + '/adjustments', 'receipts', 'parts' ].includes(path)) {
        unexpected.push(req.method() + ' ' + path); return route.abort();
      }
      const body = req.postDataJSON() as Record<string, unknown>;
      state.writes.push({ path, body, key });
      if (state.fail) return problem(state.fail);
      if (path.endsWith('/reservations')) reservation = { id: id(8), balanceId: balance.id, orderId: id(6), quantity: Number(body['quantity']), released: false, version: balance.version };
      if (path.endsWith('/release') && reservation) reservation = { ...reservation, released: true };
      if (path.endsWith('/approve')) approved = true;
      return route.fulfill({ json: { reservation, adjustment: { ...adjustment, approvedBy: approved ? 'manager' : null } } });
    });
    await use(state);
    if (unexpected.length) throw new Error('Unexpected inventory requests: ' + unexpected.join(', '));
  }, { auto: true }]
});

test('reserve and release with current versions, then review movement history', async ({ page, stock }) => {
  await page.goto('/inventory'); await page.getByRole('button', { name: 'Balances' }).click();
  await page.getByRole('button', { name: 'Reserve', exact: true }).click();
  await page.getByLabel('Open repair order *').selectOption(id(6));
  await page.getByLabel('Quantity *').fill('2'); await page.getByRole('button', { name: 'Confirm' }).click();
  await expect(page.getByText('Inventory change saved.')).toBeVisible();
  expect(stock.writes[0].body).toEqual({ orderId: id(6), locationId: location.id, quantity: 2, version: balance.version });
  await page.getByRole('button', { name: 'Reservations' }).click();
  await page.getByRole('button', { name: 'Release', exact: true }).click(); await page.getByRole('button', { name: 'Confirm' }).click();
  await expect(page.getByText('Released', { exact: true })).toBeVisible();
  expect(stock.writes[1].body).toEqual({ locationId: location.id, version: balance.version });
  await page.getByRole('button', { name: 'Movement history' }).click(); await expect(page.getByText('DELIVERY-1')).toBeVisible();
});

test('conflicts preserve input and retry key; independent approval is gated', async ({ page, stock }) => {
  stock.fail = 409;
  await page.goto('/inventory'); await page.getByRole('button', { name: 'Balances' }).click();
  await page.getByRole('button', { name: 'Reserve', exact: true }).click();
  await page.getByLabel('Open repair order *').selectOption(id(6)); await page.getByLabel('Quantity *').fill('3');
  await page.getByRole('button', { name: 'Confirm' }).click();
  await expect(page.getByRole('alert')).toContainText('Stock changed'); await expect(page.getByLabel('Quantity *')).toHaveValue('3');
  await page.getByRole('button', { name: 'Confirm' }).click();
  await expect.poll(() => stock.writes.length).toBe(2); expect(stock.writes[0].key).toBe(stock.writes[1].key);
  await page.getByRole('button', { name: 'Cancel' }).click(); await page.getByRole('button', { name: 'Adjustments' }).click();
  await expect(page.getByRole('button', { name: 'Approve' })).toBeVisible();
});

test('inventory manager requests a reasoned write-off without approval access', async ({ page, auth, stock }) => {
  auth.employee = { ...auth.employee!, userId: 'stock-user', roles: ['inventory-manager'],
    permissions: ['workspace.read','account.self','inventory.read','inventory.history','inventory.catalog','inventory.receive','inventory.adjust','inventory.reserve'] };
  await page.goto('/inventory'); await page.getByRole('button', { name: 'Balances' }).click();
  await page.getByRole('button', { name: 'Request adjustment' }).click();
  await page.getByLabel('Quantity *').fill('-1'); await page.getByLabel('Reason *').fill('Damaged count');
  await page.getByRole('button', { name: 'Confirm' }).click();
  await expect(page.getByText('Inventory change saved.')).toBeVisible();
  expect(stock.writes[0].body).toEqual({ locationId: location.id, quantity: -1, damaged: false, reason: 'Damaged count', version: balance.version });
  await page.getByRole('button', { name: 'Adjustments' }).click();
  await expect(page.getByText('Different approver required')).toBeVisible(); await expect(page.getByRole('button', { name: 'Approve' })).toHaveCount(0);
});

test('direct refresh and mobile keyboard navigation retain permission boundaries', async ({ page, auth }) => {
  auth.employee = { ...auth.employee!, roles: ['inventory-manager'], permissions: ['workspace.read','account.self','inventory.read','inventory.catalog','inventory.receive','inventory.history','inventory.adjust'] };
  await page.setViewportSize({ width: 390, height: 800 }); await page.goto('/inventory'); await page.reload();
  await expect(page.getByText('TEST-FILTER')).toBeVisible();
  const register = page.getByRole('button', { name: 'Register part' }); await register.focus(); await page.keyboard.press('Enter');
  await expect(page.getByLabel('SKU *')).toBeVisible(); await page.getByRole('button', { name: 'Cancel' }).focus(); await page.keyboard.press('Enter');
  await expect(page.getByLabel('SKU *')).toHaveCount(0); await expect(page.getByRole('button', { name: 'Reservations' })).toHaveCount(0);
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
});

test('records a bounded receipt and registers a part with synthetic data', async ({ page, auth, stock }) => {
  auth.employee = { ...auth.employee!, userId: 'stock-user', roles: ['inventory-manager'],
    permissions: ['workspace.read','account.self','inventory.read','inventory.catalog','inventory.receive'] };
  await page.goto('/inventory'); await page.getByRole('button', { name: 'Register part' }).click();
  await page.getByLabel('SKU *').fill('SYNTH-2'); await page.getByLabel('Description *').fill('Synthetic second part');
  await page.getByLabel('Base unit *').fill('each'); await page.getByRole('button', { name: 'Confirm' }).click();
  await expect(page.getByText('Inventory change saved.')).toBeVisible();
  expect(stock.writes[0].body).toEqual({ sku: 'SYNTH-2', description: 'Synthetic second part', unit: 'each' });
  await page.getByRole('button', { name: 'Record receipt' }).click();
  await page.getByLabel('Part *').selectOption(part.id); await page.getByLabel('Quantity *').fill('4');
  await page.getByLabel('Internal delivery reference *').fill('DELIVERY-2');
  await page.getByRole('button', { name: 'Confirm' }).click();
  await expect.poll(() => stock.writes.length).toBe(2);
  expect(stock.writes[1].body).toEqual({ partId: part.id, locationId: location.id, quantity: 4, reference: 'DELIVERY-2' });
});
test('logout clears inventory and protected refresh requires sign-in', async ({ page }) => {
  await page.goto('/inventory'); await expect(page.getByText('TEST-FILTER')).toBeVisible();
  await page.getByRole('button', { name: 'Log out' }).click();
  await expect(page.getByLabel('User Login:')).toBeVisible();
  await page.goto('/inventory'); await expect(page.getByLabel('User Login:')).toBeVisible();
  await expect(page.getByText('TEST-FILTER')).toHaveCount(0);
});