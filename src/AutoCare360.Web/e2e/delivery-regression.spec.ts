import { test, expect, source } from './delivery-api.fixture';
import type { Page } from '@playwright/test';

async function prepare(page: Page) {
  await page.goto('/vehicle-deliveries');
  await page.getByRole('button', { name: 'Eligible orders' }).click();
  await expect(page.getByText(source.revisionId, { exact: false })).toBeVisible();
  await page.getByRole('button', { name: 'Prepare delivery' }).click();
  await page.getByRole('button', { name: 'Confirm prepare' }).click();
  await expect(page.getByText('Status:', { exact: false })).toContainText('Ready');
}
async function handover(page: Page) {
  await page.getByRole('button', { name: 'Complete handover' }).click();
  await page.getByLabel('Controlled reference').fill('SYNTH-REGRESSION');
  await page.getByLabel('Verified at').fill('2020-01-01T12:00');
  await page.getByLabel('Final odometer').fill('42');
  await page.getByLabel('Condition').fill('Synthetic good');
  await page.getByLabel('Handover items').fill('Keys');
}

test('changed readiness blocks completion and preserves evidence until deliberate reload', async ({ page, delivery }) => {
  await prepare(page); await handover(page);
  delivery.changedSource = true;
  await page.getByRole('button', { name: 'Confirm complete' }).click();
  await expect(page.getByRole('alert')).toContainText('source changed');
  await expect(page.getByLabel('Controlled reference')).toHaveValue('SYNTH-REGRESSION');
  await expect(page.getByRole('button', { name: 'Confirm complete' })).toBeDisabled();
  page.once('dialog', dialog => dialog.accept());
  await page.getByRole('button', { name: 'Reload current sources' }).click();
  await expect(page.getByRole('button', { name: 'Complete handover' })).toBeVisible();
  expect(delivery.keys).toHaveLength(2);
  await page.getByRole('button', { name: 'Cancel delivery' }).click();
  await page.getByLabel('Reason').fill('Source changed');
  await page.getByRole('button', { name: 'Confirm cancel' }).click();
  await expect(page.getByText('Status:', { exact: false })).toContainText('Cancelled');
});

test('read failure retries and denied writes preserve cancellation details', async ({ page, delivery }) => {
  delivery.fail = 500;
  await page.goto('/vehicle-deliveries');
  await expect(page.getByRole('alert')).toContainText('unavailable');
  await page.getByRole('button', { name: 'Retry' }).click();
  await expect(page.getByText('No deliveries found.')).toBeVisible();
  expect(delivery.reads.filter(path => path === '/api/v1/vehicle-deliveries')).toHaveLength(2);
  await page.getByRole('button', { name: 'Eligible orders' }).click();
  await page.getByRole('button', { name: 'Prepare delivery' }).click();
  await page.getByRole('button', { name: 'Confirm prepare' }).click();
  await page.getByRole('button', { name: 'Cancel delivery' }).click();
  await page.getByLabel('Reason').fill('Synthetic reason');
  delivery.fail = 403;
  await page.getByRole('button', { name: 'Confirm cancel' }).click();
  await expect(page.getByRole('alert')).toContainText('cannot');
  await expect(page.getByLabel('Reason')).toHaveValue('Synthetic reason');
});

test('mobile keyboard workflow retries the same completion key after network failure', async ({ page, delivery }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await prepare(page); await handover(page);
  delivery.fail = 0;
  const submit = page.getByRole('button', { name: 'Confirm complete' });
  await submit.focus(); await page.keyboard.press('Enter');
  await expect(page.getByRole('alert')).toContainText('Network unavailable');
  await submit.focus(); await page.keyboard.press('Enter');
  await expect(page.getByText('Status:', { exact: false })).toContainText('Completed');
  expect(delivery.keys).toHaveLength(3);
  expect(delivery.keys[1]).toBe(delivery.keys[2]);
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
});