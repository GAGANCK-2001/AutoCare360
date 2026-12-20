import { test, expect, source } from './delivery-api.fixture';

async function prepare(page: import('@playwright/test').Page) {
  await page.goto('/vehicle-deliveries');
  await page.getByRole('button', { name: 'Eligible orders' }).click();
  await page.getByRole('button', { name: 'Prepare delivery' }).click();
  await page.getByRole('button', { name: 'Confirm prepare' }).click();
  await expect(page.getByText('Status:', { exact: false })).toContainText('Ready');
}
test('prepares and completes verified handover with terminal state', async ({ page, delivery }) => {
  await prepare(page);
  await page.getByRole('button', { name: 'Complete handover' }).click();
  await page.getByRole('button', { name: 'Confirm complete' }).click();
  await expect(page.getByRole('alert')).toContainText('required');
  await page.getByLabel('Recipient category').selectOption('Representative');
  await page.getByLabel('Verification method').selectOption('Written');
  await page.getByLabel('Controlled reference').fill('SYNTH-VERIFY');
  await page.getByLabel('Verified at').fill('2020-01-01T12:00');
  await page.getByLabel('Final odometer').fill('42');
  await page.getByLabel('Condition').fill('Good');
  await page.getByLabel('Handover items').fill('Keys\nDocuments');
  delivery.fail = 0;
  await page.getByRole('button', { name: 'Confirm complete' }).click();
  await expect(page.getByRole('alert')).toContainText('Network unavailable');
  await expect(page.getByLabel('Controlled reference')).toHaveValue('SYNTH-VERIFY');
  await page.getByRole('button', { name: 'Confirm complete' }).click();
  await expect(page.getByText('Status:', { exact: false })).toContainText('Completed');
  expect(delivery.keys[1]).toBe(delivery.keys[2]);
  await expect(page.getByRole('button', { name: 'Complete handover' })).toBeHidden();
  await page.reload(); await expect(page.getByText('Recorded handover')).toBeVisible();
});
test('cancellation conflict requires deliberate reload and keeps reason', async ({ page, delivery }) => {
  await prepare(page);
  await page.getByRole('button', { name: 'Cancel delivery' }).click();
  await page.getByLabel('Reason').fill('Pickup changed');
  delivery.fail = 409;
  await page.getByRole('button', { name: 'Confirm cancel' }).click();
  await expect(page.getByRole('alert')).toContainText('source changed');
  await expect(page.getByLabel('Reason')).toHaveValue('Pickup changed');
  await expect(page.getByRole('button', { name: 'Confirm cancel' })).toBeDisabled();
  page.once('dialog', dialog => dialog.accept());
  await page.getByRole('button', { name: 'Reload current sources' }).click();
  await page.getByRole('button', { name: 'Cancel delivery' }).click();
  await page.getByLabel('Reason').fill('Pickup cancelled');
  await page.getByRole('button', { name: 'Confirm cancel' }).click();
  await expect(page.getByText('Status:', { exact: false })).toContainText('Cancelled');
  await expect(page.getByRole('button', { name: 'Cancel delivery' })).toBeHidden();
});
test('permission gates and mobile keyboard navigation', async ({ page, auth, delivery }) => {
  auth.employee = { ...auth.employee!, permissions: ['workspace.read','account.self','vehicle-delivery.read'] };
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/vehicle-deliveries');
  await expect(page.getByText('No deliveries found.')).toBeVisible();
  await page.getByRole('button', { name: 'Eligible orders' }).click();
  await expect(page.getByRole('button', { name: 'Prepare delivery' })).toBeHidden();
  expect(delivery.keys).toHaveLength(0);
  auth.employee = { ...auth.employee, permissions: [...auth.employee.permissions, 'vehicle-delivery.prepare'] };
  await page.reload();
  const browse = page.getByRole('button', { name: 'Eligible orders' });
  await browse.focus(); await page.keyboard.press('Enter');
  const prepareButton = page.getByRole('button', { name: 'Prepare delivery' });
  await prepareButton.focus(); await page.keyboard.press('Enter');
  await expect(page.getByText(source.orderId, { exact: false }).first()).toBeVisible();
  await expect(page.getByLabel('Planned pickup')).toBeVisible();
});
test('pending prepare cannot be submitted twice', async ({ page, delivery }) => {
  await page.goto('/vehicle-deliveries');
  await page.getByRole('button', { name: 'Eligible orders' }).click();
  await page.getByRole('button', { name: 'Prepare delivery' }).click();
  let release!: () => void, started!: () => void;
  const wait = new Promise<void>(r => release = r), observed = new Promise<void>(r => started = r);
  delivery.pending = async () => { started(); await wait; };
  const confirm = page.getByRole('button', { name: 'Confirm prepare' });
  try { await confirm.click(); await observed; await expect(confirm).toBeDisabled(); } finally { release(); }
  await expect(page.getByText('Status:', { exact: false })).toContainText('Ready');
  expect(delivery.keys).toHaveLength(1);
});