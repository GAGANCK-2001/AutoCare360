import { test, expect } from './estimate-api.fixture';
import { mkdirSync } from 'node:fs';
import { resolve } from 'node:path';

test('draft, submit, record acceptance and review a replacement from the repair order', async ({ page, orders, estimates }) => {
  const shot = async (name: string) => {
    if (process.env.AC007C_SCREENSHOTS !== '1') return;
    const dir = resolve(process.cwd(), '../../docs/screenshots/ac-007c');
    mkdirSync(dir, { recursive: true });
    await page.screenshot({ path: resolve(dir, name + '.png'), fullPage: true });
  };
  await page.goto('/repair-orders?orderId=' + orders.rows[0].id);
  await page.getByRole('link', { name: 'View order estimates' }).click();
  await page.getByRole('button', { name: 'Draft estimate' }).click();
  await page.getByLabel('Description *').fill('Synthetic diagnostic labor');
  await page.getByLabel('Unit rate *').fill('100');
  await shot('01-draft');
  await page.getByRole('button', { name: 'Save revision' }).click();
  await expect(page.getByRole('heading', { name: 'EST-00000001' })).toBeVisible();
  await expect(page.getByText(/USD · Net/)).toContainText('110');
  await page.getByRole('button', { name: 'Submit estimate' }).click();
  await expect(page.getByText('Submitted', { exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Record acceptance' }).click();
  await page.getByLabel('Controlled evidence reference *').fill('SYNTHETIC-001');
  const submitted = new Date(estimates.rows[0].currentRevision.submittedAtUtc!).getTime();
  await expect.poll(() => Date.now()).toBeGreaterThan(submitted + 1000);
  const date = new Date();
  const local = new Date(date.getTime() - date.getTimezoneOffset() * 60000).toISOString().slice(0, 19);
  await page.getByLabel('Verified at (local time) *').fill(local);
  await page.getByRole('button', { name: 'Record decision' }).click();
  await expect(page.getByText('Approved', { exact: true })).toBeVisible();
  await shot('02-approved');
  await page.getByRole('button', { name: 'Create replacement revision' }).click();
  await expect(page.getByRole('heading', { name: 'Replacement revision' })).toBeVisible();
  expect(estimates.calls.map(c => c.path.split('/').at(-1))).toEqual(['estimates', 'submit', 'approve']);
  expect(estimates.calls[0].key).toMatch(/^[\da-f-]{36}$/);
  expect(estimates.calls[2].body).toMatchObject({ revisionId: '00000000-0000-4007-8000-000000000001', evidence: { reference: 'SYNTHETIC-001' } });
});
