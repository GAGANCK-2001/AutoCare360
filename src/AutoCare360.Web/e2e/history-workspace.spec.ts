import { test, expect } from './history-api.fixture';

test('manager reads minimal history, pages, and switches vehicles', async ({ page, historyApi }) => {
  await page.goto('/service-history');
  await page.getByRole('button', { name: /SYN-101/ }).click();
  await expect(page.getByText('synthetic-delivery')).toBeVisible();
  await expect(page.getByRole('link', { name: 'synthetic-order' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'synthetic-invoice' })).toHaveCount(0);
  await expect(page.getByText(/payment method|recipient|employee id|customer email/i)).toHaveCount(0);
  await page.getByRole('button', { name: 'Next history' }).click();
  await expect(page.getByText('No finalized service history for this vehicle.')).toBeVisible();
  await page.getByRole('button', { name: /SYN-102/ }).click();
  await expect(page.getByText('0 finalized handovers')).toBeVisible();
  expect(historyApi.requests).toHaveLength(3);
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Select a vehicle' })).toBeVisible();
});

test('conflicts and unavailable sources require a fresh read', async ({ page, historyApi }) => {
  await page.goto('/service-history');
  historyApi.status = 409;
  await page.getByRole('button', { name: /SYN-101/ }).click();
  await expect(page.getByRole('alert')).toContainText('changed');
  historyApi.status = 503;
  await page.getByRole('button', { name: 'Load fresh history' }).click();
  await expect(page.getByRole('alert')).toContainText('unavailable');
  historyApi.status = 0;
  await page.getByRole('button', { name: 'Load fresh history' }).click();
  await expect(page.getByText('synthetic-delivery')).toBeVisible();
});

test('denies direct access without the grant', async ({ page, auth, historyApi }) => {
  auth.employee = { ...auth.employee!, permissions: ['workspace.read', 'account.self', 'vehicles.read'] };
  await page.goto('/service-history');
  await expect(page.getByRole('heading', { name: 'Access denied' })).toBeVisible();
  expect(historyApi.requests).toHaveLength(0);
});

test('keyboard and mobile selection remain usable', async ({ page, historyApi }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/service-history');
  await page.getByLabel('Filter registrations on this page').fill('102');
  await expect(page.getByRole('button', { name: /SYN-101/ })).toHaveCount(0);
  const choice = page.getByRole('button', { name: /SYN-102/ });
  await choice.focus(); await page.keyboard.press('Enter');
  await expect(page.getByText('No finalized service history for this vehicle.')).toBeVisible();
  expect(historyApi.requests).toHaveLength(1);
});

test('an older response cannot replace the newly selected vehicle', async ({ page, historyApi }) => {
  let release!: () => void, started!: () => void;
  const wait = new Promise<void>(r => release = r), observed = new Promise<void>(r => started = r);
  historyApi.delayed = async () => { started(); await wait; };
  await page.goto('/service-history');
  await page.getByRole('button', { name: /SYN-101/ }).click();
  await observed;
  try {
    await page.getByRole('button', { name: /SYN-102/ }).click();
    await expect(page.getByText('0 finalized handovers')).toBeVisible();
  } finally { release(); }
  await expect(page.getByRole('heading', { name: 'History for SYN-102' })).toBeVisible();
  await expect(page.getByText('synthetic-delivery')).toHaveCount(0);
});

test('does not render overposted private fields or link to ungranted source modules', async ({ page, auth }) => {
  auth.employee = { ...auth.employee!, permissions: ['workspace.read', 'account.self', 'vehicles.read', 'service-history.read'] };
  await page.goto('/service-history');
  await page.getByRole('button', { name: /SYN-101/ }).click();
  await expect(page.getByText('synthetic-delivery')).toBeVisible();
  await expect(page.locator('.timeline a')).toHaveCount(0);
  await expect(page.locator('.timeline')).not.toContainText(/private|12345/);
  await expect(page.getByRole('link', { name: 'synthetic-order' })).toHaveCount(0);
});

for (const [status, message] of [[401, 'session ended'], [403, 'permission'], [404, 'unavailable'], [500, 'could not be loaded']] as const) {
  test('sanitizes HTTP ' + status + ' and permits a deliberate retry', async ({ page, historyApi }) => {
    historyApi.status = status;
    await page.goto('/service-history');
    await page.getByRole('button', { name: /SYN-101/ }).click();
    if (status === 401) { await expect(page.getByRole('button', { name: 'Log In' })).toBeVisible(); return; }
    await expect(page.getByRole('alert')).toContainText(message);
    await expect(page.getByRole('alert')).not.toContainText('private diagnostic');
    historyApi.status = 0;
    await page.getByRole('button', { name: 'Load fresh history' }).click();
    await expect(page.getByText('synthetic-delivery')).toBeVisible();
  });
}

test('changes page size with a fresh request and returns to the first page', async ({ page, historyApi }) => {
  await page.goto('/service-history');
  await page.getByRole('button', { name: /SYN-101/ }).click();
  await page.getByRole('button', { name: 'Next history' }).click();
  await page.getByLabel('History page size').selectOption('25');
  await expect(page.getByText('History page 1')).toBeVisible();
  expect(historyApi.requests.at(-1)).toContain('pageNumber=1&pageSize=25');
});

test('lookup filter describes its page scope on mobile', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/service-history');
  await expect(page.getByLabel('Filter registrations on this page')).toBeVisible();
  await page.getByRole('button', { name: 'Next vehicles' }).count();
  await expect(page.getByText('Vehicle page 1')).toBeVisible();
});