import { test, expect } from './estimate-api.fixture';
import type { Page } from '@playwright/test';

async function draft(page: Page, orderId: string) {
  await page.goto('/estimates?orderId=' + orderId);
  await page.getByRole('button', { name: 'Draft estimate' }).click();
  await page.getByLabel('Description *').fill('Synthetic labor');
  await page.getByLabel('Unit rate *').fill('100');
  await page.getByRole('button', { name: 'Save revision' }).click();
  await expect(page.getByRole('heading', { name: 'EST-00000001' })).toBeVisible();
}
async function submit(page: Page) {
  await page.getByRole('button', { name: 'Submit estimate' }).click();
  await expect(page.getByText('Submitted', { exact: true })).toBeVisible();
}

test('edits draft, displays server totals, and preserves submitted revision on replacement', async ({ page, orders, estimates }) => {
  await draft(page, orders.rows[0].id);
  await page.getByRole('button', { name: 'Edit draft' }).click();
  await page.getByLabel('Unit rate *').fill('200');
  await page.getByRole('button', { name: 'Save revision' }).click();
  await expect(page.getByText(/USD · Net/)).toContainText('220');
  await submit(page);
  await expect(page.getByRole('button', { name: 'Edit draft' })).toHaveCount(0);
  await page.getByRole('button', { name: 'Create replacement revision' }).click();
  await page.getByLabel('Unit rate *').fill('300');
  await page.getByRole('button', { name: 'Save revision' }).click();
  await expect(page.getByRole('combobox', { name: 'Revision' }).locator('option')).toHaveCount(2);
  await page.getByRole('combobox', { name: 'Revision' }).selectOption({ index: 0 });
  await expect(page.getByText(/USD · Net/)).toContainText('220');
  expect(estimates.rows[0].revisions[0].pricing.total).toBe(220);
  expect(estimates.calls.map(c => c.path.split('/').at(-1))).toEqual(['estimates', 'draft', 'submit', 'revise']);
  await page.reload();
  await expect(page.getByRole('heading', { name: 'EST-00000001' })).toBeVisible();
});

test('uncertain create retries with the same key and keeps input after configuration errors', async ({ page, orders, estimates }) => {
  await page.goto('/estimates?orderId=' + orders.rows[0].id);
  await page.getByRole('button', { name: 'Draft estimate' }).click();
  await page.getByLabel('Description *').fill('Synthetic retry');
  await page.getByLabel('Unit rate *').fill('10');
  estimates.failNext(503);
  await page.getByRole('button', { name: 'Save revision' }).click();
  await expect(page.getByRole('alert')).toContainText('pricing');
  await expect(page.getByLabel('Description *')).toHaveValue('Synthetic retry');
  estimates.failNext(0);
  await page.getByRole('button', { name: 'Save revision' }).click();
  await expect(page.getByRole('alert')).toContainText('Connection');
  const hold = estimates.holdNext();
  await page.getByRole('button', { name: 'Save revision' }).click();
  await hold.started;
  await expect(page.getByRole('button', { name: 'Save revision' })).toBeDisabled();
  hold.release();
  await expect(page.getByRole('heading', { name: 'EST-00000001' })).toBeVisible();
  expect(new Set(estimates.calls.map(c => c.key)).size).toBe(1);
  expect(estimates.rows).toHaveLength(1);
});

test('decline requires evidence and reason; stale decisions retain input', async ({ page, orders, estimates }) => {
  await draft(page, orders.rows[0].id); await submit(page);
  await page.getByRole('button', { name: 'Record decline' }).click();
  await page.getByRole('button', { name: 'Record decision' }).click();
  await expect(page.getByRole('alert')).toContainText('reference');
  await page.getByLabel('Controlled evidence reference *').fill('SYNTHETIC');
  await page.getByLabel('Verified at (local time) *').fill('2099-01-01T00:00:00');
  await page.getByRole('button', { name: 'Record decision' }).click();
  await expect(page.getByRole('alert')).toContainText('verification time');
  await expect.poll(() => Date.now()).toBeGreaterThan(new Date(estimates.rows[0].currentRevision.submittedAtUtc!).getTime() + 1000);
  const now = new Date();
  await page.getByLabel('Verified at (local time) *').fill(new Date(now.getTime() - now.getTimezoneOffset() * 60000).toISOString().slice(0, 19));
  await page.getByLabel('Decline reason *').fill('Synthetic scope declined');
  estimates.failNext(409);
  await page.getByRole('button', { name: 'Record decision' }).click();
  await expect(page.getByRole('alert')).toContainText('Refresh');
  await expect(page.getByLabel('Decline reason *')).toHaveValue('Synthetic scope declined');
  await page.getByRole('button', { name: 'Record decision' }).click();
  await expect(page.getByText('Declined', { exact: true })).toBeVisible();
  expect(estimates.calls.at(-1)?.body).toMatchObject({ reason: 'Synthetic scope declined', revisionId: estimates.rows[0].currentRevision.id });
});

test('read-only grants, mobile keyboard navigation and tenant switch hide prior data', async ({ page, orders, estimates, auth }) => {
  await draft(page, orders.rows[0].id);
  if (!auth.employee) throw new Error('Synthetic identity required');
  auth.employee = { ...auth.employee, permissions: auth.employee.permissions.filter(p => !['estimates.draft', 'estimates.submit', 'estimates.decide'].includes(p)) };
  await page.setViewportSize({ width: 390, height: 844 });
  await page.reload();
  await expect(page.getByRole('heading', { name: 'EST-00000001' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Edit draft' })).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Submit estimate' })).toHaveCount(0);
  const region = page.getByRole('region', { name: 'Estimate line amounts' });
  await region.focus(); await expect(region).toBeFocused();
  auth.employee = { ...auth.employee, tenantId: 'tenant-south', tenantCode: 'SOUTH' };
  await page.reload();
  await expect(page.getByRole('heading', { name: 'EST-00000001' })).toHaveCount(0);
  await expect(page.getByRole('alert')).toContainText('no longer available');
  expect(estimates.rows).toHaveLength(1);
});
