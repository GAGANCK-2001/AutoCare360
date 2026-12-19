import { test, expect } from './repair-order-api.fixture';

test('converts checked-in intake and opens the authorized order details', async ({ page, orders }) => {
  await page.goto('/service-requests');
  const row = page.getByRole('row').filter({ hasText: 'SR-00000001' });
  await row.getByRole('button', { name: 'Convert', exact: true }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByText('SR-00000001')).toBeVisible();
  await expect(dialog.getByText(/Ada Lane/)).toBeVisible();
  await dialog.getByRole('button', { name: 'Confirm conversion' }).click();
  await expect(page).toHaveURL(/\/repair-orders\?orderId=/);
  await expect(page.getByRole('dialog').getByRole('heading', { name: /RO-00000002/ })).toBeVisible();
  expect(orders.calls).toHaveLength(1);
  expect(orders.calls[0].key).toMatch(/^[a-f0-9-]{36}$/);
  expect(orders.calls[0].version).toBe('v1');
  await page.reload();
  await expect(page.getByRole('dialog').getByText('Inspect warning')).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog')).toBeHidden();
});

test('uncertain conversion retries with the same key and version', async ({ page, orders }) => {
  await page.goto('/service-requests');
  await page.getByRole('row').filter({ hasText: 'SR-00000001' }).getByRole('button', { name: 'Convert', exact: true }).click();
  const dialog = page.getByRole('dialog');
  orders.failNext(0);
  await dialog.getByRole('button', { name: 'Confirm conversion' }).click();
  await expect(dialog.getByRole('alert')).toContainText('same key');
  orders.failNext(500);
  await dialog.getByRole('button', { name: 'Confirm conversion' }).click();
  await expect(dialog.getByRole('alert')).toContainText('same key');
  await dialog.getByRole('button', { name: 'Confirm conversion' }).click();
  await expect(page).toHaveURL(/\/repair-orders\?orderId=/);
  expect(orders.calls).toHaveLength(3);
  expect(new Set(orders.calls.map(x => x.key + ':' + x.version)).size).toBe(1);
});

test('conflict requires a refresh and never resubmits a converted request', async ({ page, orders, requests }) => {
  await page.goto('/service-requests');
  await page.getByRole('row').filter({ hasText: 'SR-00000001' }).getByRole('button', { name: 'Convert', exact: true }).click();
  requests.rows[0].status = 'Converted';
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('button', { name: 'Confirm conversion' }).click();
  await expect(dialog.getByRole('alert')).toContainText('already converted');
  await expect(dialog.getByRole('button', { name: 'Confirm conversion' })).toBeDisabled();
  await dialog.getByRole('button', { name: 'Refresh request' }).click();
  await expect(dialog.getByRole('alert')).toContainText('now Converted');
  expect(orders.calls).toHaveLength(1);
});

test('list pagination and error recovery use supported parameters only', async ({ page, orders }) => {
  orders.failNext(500);
  await page.goto('/repair-orders');
  await expect(page.getByRole('alert')).toContainText('temporarily unavailable');
  await page.getByRole('button', { name: 'Try again' }).click();
  await expect(page.getByRole('row').filter({ hasText: 'RO-00000001' })).toBeVisible();
  await page.getByLabel('Rows per page').selectOption('5');
  await page.getByRole('button', { name: 'RO-00000001' }).click();
  await expect(page.getByRole('dialog').getByText('Open')).toBeVisible();
  await expect(page.getByRole('dialog').getByText(/Order history is not exposed/)).toBeVisible();
});

test('permission gates hide conversion and deny direct order access', async ({ page, auth }) => {
  if (auth.employee) auth.employee = { ...auth.employee, permissions: auth.employee.permissions.filter(x => !x.startsWith('repair-orders.')) };
  await page.goto('/service-requests');
  await expect(page.getByRole('row').filter({ hasText: 'SR-00000001' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Convert', exact: true })).toHaveCount(0);
  await expect(page.getByRole('navigation').getByRole('button', { name: 'Repair orders' })).toHaveCount(0);
  await page.goto('/repair-orders');
  await expect(page.getByRole('heading', { name: 'Access denied' })).toBeVisible();
});

test('mobile confirmation is keyboard dismissible', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/service-requests');
  await page.getByRole('row').filter({ hasText: 'SR-00000001' }).getByRole('button', { name: 'Convert', exact: true }).click();
  await expect(page.getByRole('dialog')).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog')).toBeHidden();
});
