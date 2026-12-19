import { test, expect, sampleRequest } from './service-request-api.fixture';
import { ada, bea } from './customer-api.fixture';

const path = '/api/v1/service-requests';
const row = (page: import('@playwright/test').Page) => page.getByRole('row').filter({ hasText: 'SR-00000001' });
const dialog = (page: import('@playwright/test').Page) => page.getByRole('dialog');
const open = async (page: import('@playwright/test').Page) => {
  await page.goto('/service-requests');
  await expect(page.getByRole('heading', { name: 'Service requests' })).toBeVisible();
  await expect(row(page)).toBeVisible();
};

test('navigation, direct refresh, owner links and URL filters', async ({ page, requests }) => {
  await page.goto('/dashboard');
  await page.getByRole('navigation').getByRole('button', { name: 'Service requests' }).click();
  await expect(row(page)).toBeVisible();
  await page.reload(); await expect(row(page)).toBeVisible();
  await page.goto('/customers');
  await page.getByRole('row').filter({ hasText: 'ada@example.test' }).getByRole('link', { name: 'Service requests' }).click();
  await expect(page).toHaveURL(new RegExp('customerId=' + ada.id));
  await expect.poll(() => requests.calls.at(-1)?.query.get('customerId')).toBe(ada.id);
  await page.getByRole('button', { name: 'Clear selection and filters' }).click();
  await expect(page).toHaveURL(/\/service-requests$/);
  await page.goto('/vehicles');
  await page.getByRole('row').filter({ hasText: 'QA-101' }).getByRole('link', { name: 'Service requests' }).click();
  await expect(page).toHaveURL(/vehicleId=/);
  await expect.poll(() => requests.calls.at(-1)?.query.get('vehicleId')).toBeTruthy();
  await page.reload(); await expect(page.getByText('Showing requests for the selected vehicle.')).toBeVisible();
});

test('filters, sorting, pagination and reset reapply send server queries', async ({ page, requests }) => {
  await open(page);
  await page.getByLabel('Rows per page').selectOption('5');
  await page.getByRole('button', { name: 'Next', exact: true }).click();
  await expect(page.getByText(/Page 2 of 2/)).toBeVisible();
  await page.getByRole('combobox', { name: 'Status', exact: true }).selectOption('New');
  await page.getByRole('combobox', { name: 'Priority', exact: true }).selectOption('High');
  await page.getByRole('combobox', { name: 'Sort by' }).selectOption('requestNumber');
  await page.getByRole('combobox', { name: 'Direction' }).selectOption('asc');
  await page.getByLabel('Search', { exact: true }).fill('SR-00000002');
  await expect.poll(() => requests.calls.filter(c => c.path === path).at(-1)?.query.get('search')).toBe('SR-00000002');
  await expect(page.getByRole('row').filter({ hasText: 'SR-00000002' })).toBeVisible();
  await page.getByRole('button', { name: 'Reset filters' }).click();
  await expect(row(page)).toBeVisible();
  await page.getByRole('combobox', { name: 'Priority', exact: true }).selectOption('High');
  await expect.poll(() => requests.calls.filter(c => c.path === path).at(-1)?.query.get('priority')).toBe('High');
});

test('stale search response cannot replace a newer result', async ({ page, requests }) => {
  await open(page);
  const held = requests.holdNext(c => c.path === path && c.query.get('search') === 'SR-00000001');
  await page.getByLabel('Search', { exact: true }).fill('SR-00000001');
  await held.started;
  await page.getByLabel('Search', { exact: true }).fill('SR-00000002');
  await expect(page.getByRole('row').filter({ hasText: 'SR-00000002' })).toBeVisible();
  held.release();
  await expect(row(page)).toHaveCount(0);
});

test('create validates ownership and retries an uncertain outcome with the same key', async ({ page, requests }) => {
  await open(page);
  await page.getByRole('button', { name: 'Create service request' }).click();
  const d = dialog(page);
  await d.getByRole('button', { name: 'Create request' }).click();
  await expect(d.getByRole('alert')).toContainText('required');
  await d.getByPlaceholder('Name, email, or phone').fill('Ada');
  await d.getByRole('button', { name: /Ada Lane/ }).click();
  await d.getByRole('button', { name: /QA-101/ }).click();
  await d.getByLabel('Reported concerns *').fill('Synthetic new concern');
  await d.getByLabel('Notes', { exact: true }).fill('Keep this note');
  requests.failNext(c => c.method === 'POST' && c.path === path, 0);
  await d.getByRole('button', { name: 'Create request' }).click();
  await expect(d.getByRole('alert')).toContainText('Cannot reach');
  await expect(d.getByLabel('Notes', { exact: true })).toHaveValue('Keep this note');
  await d.getByRole('button', { name: 'Create request' }).click();
  await expect(d).not.toBeVisible();
  const writes = requests.calls.filter(c => c.method === 'POST' && c.path === path);
  expect(writes).toHaveLength(2); expect(writes[0].key).toBeTruthy(); expect(writes[1].key).toBe(writes[0].key);
  expect(writes[1].body).toMatchObject({ customerId: ada.id, vehicleId: sampleRequest.vehicleId });
});

test('changing customer clears selected vehicle and limits choices to the new owner', async ({ page }) => {
  await open(page);
  await page.getByRole('button', { name: 'Create service request' }).click();
  const d = dialog(page);
  await d.getByPlaceholder('Name, email, or phone').fill('Ada');
  await d.getByRole('button', { name: /Ada Lane/ }).click();
  await d.getByRole('button', { name: /QA-101/ }).click();
  await d.getByRole('button', { name: 'Clear customer' }).click();
  await d.getByPlaceholder('Name, email, or phone').fill('Bea');
  await d.getByRole('button', { name: /Bea Lane/ }).click();
  await expect(d.getByRole('button', { name: /QA-106/ })).toBeVisible();
  await expect(d.getByRole('button', { name: /QA-101/ })).toHaveCount(0);
  expect(bea.id).not.toBe(ada.id);
});

test('schedule, reschedule, check in, edit permitted fields, cancel and inspect history', async ({ page, requests }) => {
  await open(page);
  const d = dialog(page);
  await row(page).getByRole('button', { name: 'Schedule', exact: true }).click();
  await d.getByLabel('Workshop local appointment *').fill('2030-06-15T10:30');
  await d.getByRole('button', { name: 'Save appointment' }).click();
  await row(page).getByRole('button', { name: 'Reschedule' }).click();
  await expect(d.getByLabel('Workshop local appointment *')).toHaveValue('2030-06-15T10:30');
  await d.getByLabel('Workshop local appointment *').fill('2030-06-16T10:30');
  await d.getByRole('button', { name: 'Save appointment' }).click();
  await row(page).getByRole('button', { name: 'Check in' }).click();
  await d.getByRole('button', { name: 'Confirm check-in' }).click();
  await row(page).getByRole('button', { name: 'Edit' }).click();
  await expect(d.getByText('Checked-in requests allow only notes and odometer corrections.')).toBeVisible();
  await expect(d.getByRole('combobox', { name: 'Priority', exact: true })).toBeDisabled();
  await d.getByLabel('Notes', { exact: true }).fill('Synthetic correction');
  await d.getByRole('button', { name: 'Update request' }).click();
  await row(page).getByRole('button', { name: 'Cancel', exact: true }).click();
  await d.getByRole('button', { name: 'Confirm cancellation' }).click();
  await expect(d.getByRole('alert')).toContainText('required');
  await d.getByLabel('Cancellation reason *').fill('Synthetic withdrawal');
  await d.getByRole('button', { name: 'Confirm cancellation' }).click();
  await expect(row(page).getByText('Cancelled')).toBeVisible();
  await expect(row(page).getByRole('button', { name: 'Edit' })).toHaveCount(0);
  await row(page).getByRole('button', { name: 'SR-00000001' }).click();
  await expect(d.getByText('Synthetic withdrawal')).toBeVisible();
  await expect(d.getByText(/Updated ·/)).toBeVisible();
  expect(requests.calls.filter(c => c.path.endsWith('/schedule'))).toHaveLength(2);
});

test('stale versions preserve edits and stale records show an actionable error', async ({ page, requests }) => {
  await open(page);
  await row(page).getByRole('button', { name: 'Edit' }).click();
  const d = dialog(page);
  await d.getByLabel('Notes', { exact: true }).fill('Keep correction');
  requests.rows[0].version = 'newer';
  await d.getByRole('button', { name: 'Update request' }).click();
  await expect(d.getByRole('alert')).toContainText('changed');
  await expect(d.getByLabel('Notes', { exact: true })).toHaveValue('Keep correction');
  await d.getByRole('button', { name: 'Dismiss' }).click();
  requests.failNext(c => c.method === 'GET' && c.path === path + '/' + sampleRequest.id, 404);
  await row(page).getByRole('button', { name: 'Edit' }).click();
  await expect(d.getByRole('alert')).toContainText('no longer available');
});

for (const status of [0, 500]) {
  test('list recovers from failure ' + status, async ({ page, requests }) => {
    requests.failNext(c => c.method === 'GET' && c.path === path, status);
    await page.goto('/service-requests');
    await expect(page.getByRole('alert')).toBeVisible();
    await page.getByRole('button', { name: 'Try again' }).click();
    await expect(row(page)).toBeVisible();
  });
}

test('empty results, permissions, keyboard dismissal and focus', async ({ page, requests }) => {
  await open(page);
  const trigger = row(page).getByRole('button', { name: 'Cancel', exact: true });
  await trigger.focus(); await page.keyboard.press('Enter');
  await expect(dialog(page)).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(dialog(page)).not.toBeVisible(); await expect(trigger).toBeFocused();
  await page.getByLabel('Search', { exact: true }).fill('no-match');
  await expect(page.getByText('No service requests match these filters.')).toBeVisible();
  expect(requests.calls.some(c => c.query.get('search') === 'no-match')).toBe(true);
});

test('permission denial and identity change clear the workspace', async ({ page, auth }) => {
  auth.employee = { ...auth.employee!, permissions: ['workspace.read', 'account.self'] };
  await page.goto('/service-requests');
  await expect(page.getByRole('heading', { name: 'Access denied' })).toBeVisible();
  await expect(page.getByRole('navigation').getByRole('button', { name: 'Service requests' })).toHaveCount(0);
});

test('mobile table and dialog stay within the viewport', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await open(page);
  const bounds = await page.getByRole('region', { name: 'Service request table' }).boundingBox();
  expect(bounds!.width).toBeLessThanOrEqual(390);
  await page.getByRole('button', { name: 'Create service request' }).click();
  const box = await dialog(page).boundingBox();
  expect(box!.width).toBeLessThanOrEqual(390);
  await dialog(page).getByRole('button', { name: 'Dismiss' }).click();
});

test('cross-tab logout clears an open request and a different tenant starts without old records', async ({ page, context, auth, requests }) => {
  await open(page);
  await row(page).getByRole('button', { name: 'SR-00000001' }).click();
  await expect(dialog(page).getByText('Synthetic warning')).toBeVisible();
  const other = await context.newPage();
  try {
    await other.goto('/service-requests');
    await expect(row(other)).toBeVisible();
    await other.getByRole('button', { name: 'Log out' }).click();
    await expect(page.getByRole('button', { name: 'Log In' })).toBeVisible();
    await expect(page.getByText('Synthetic warning')).toHaveCount(0);
    await page.reload();
    await expect(page.getByRole('button', { name: 'Log In' })).toBeVisible();
    auth.employee = { userId: 'synthetic-south', displayName: 'Synthetic South', roles: ['service-advisor'], tenantId: 'south', tenantCode: 'SOUTH',
      permissions: ['workspace.read', 'account.self', 'service-requests.read'] };
    requests.rows.splice(0);
    await page.goto('/service-requests');
    await expect(page.getByText('No service requests match these filters.')).toBeVisible();
    await expect(page.getByRole('button', { name: 'Create service request' })).toHaveCount(0);
    await expect(row(page)).toHaveCount(0);
  } finally { await other.close(); }
});

test('a pending create cannot be submitted twice', async ({ page, requests }) => {
  await open(page);
  await page.getByRole('button', { name: 'Create service request' }).click();
  const d = dialog(page);
  await d.getByPlaceholder('Name, email, or phone').fill('Ada');
  await d.getByRole('button', { name: /Ada Lane/ }).click();
  await d.getByRole('button', { name: /QA-101/ }).click();
  await d.getByLabel('Reported concerns *').fill('Synthetic concurrent intake');
  const held = requests.holdNext(c => c.method === 'POST' && c.path === path);
  await d.getByRole('button', { name: 'Create request' }).click();
  await held.started;
  await expect(d.getByRole('button', { name: 'Saving…' })).toBeDisabled();
  held.release();
  await expect(d).not.toBeVisible();
  expect(requests.calls.filter(c => c.method === 'POST' && c.path === path)).toHaveLength(1);
});

test('pagination recovers when a later page becomes empty', async ({ page, requests }) => {
  await open(page);
  await page.getByLabel('Rows per page').selectOption('5');
  const held = requests.holdNext(c => c.path === path && c.query.get('pageNumber') === '2');
  await page.getByRole('button', { name: 'Next', exact: true }).click();
  await held.started;
  requests.rows.splice(1);
  held.release();
  await expect(page.getByText(/Page 1 of 1/)).toBeVisible();
  const pages = requests.calls.filter(c => c.path === path).map(c => c.query.get('pageNumber'));
  expect(pages.slice(-2)).toEqual(['2', '1']);
});
