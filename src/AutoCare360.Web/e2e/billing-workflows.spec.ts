import { test, expect, order } from './billing-api.fixture';

test('draft, issue, partial payment and reversal use server balances', async ({ page, billing }) => {
  await page.goto('/billing');
  await page.getByRole('button', { name: 'Prepare draft' }).click();
  await page.getByRole('radio').check();
  await page.getByRole('button', { name: 'Confirm draft' }).click();
  await expect(page.getByText('Total USD 32.4', { exact: false })).toBeVisible();
  await page.getByRole('button', { name: 'Issue invoice' }).click();
  await page.getByRole('button', { name: 'Confirm issue' }).click();
  await expect(page.getByRole('heading', { name: 'INV-00000001' })).toBeVisible();
  await page.getByRole('button', { name: 'Record payment' }).click();
  await page.getByLabel('Amount (USD)').fill('10');
  await page.getByLabel('Controlled reference').fill('SYNTH-PAY');
  await page.getByLabel('Received time (local)').fill('2020-01-01T12:00');
  billing.fail = 0;
  await page.getByRole('button', { name: 'Confirm payment' }).click();
  await expect(page.getByRole('alert')).toContainText('Network unavailable');
  await expect(page.getByLabel('Controlled reference')).toHaveValue('SYNTH-PAY');
  await page.getByRole('button', { name: 'Confirm payment' }).click();
  await expect(page.getByText('Outstanding 22.4', { exact: false })).toBeVisible();
  await page.getByRole('button', { name: 'Reverse payment' }).click();
  await page.getByLabel('Reason').fill('Synthetic correction');
  await page.getByRole('button', { name: 'Confirm reverse' }).click();
  await expect(page.getByText('Reversed', { exact: false })).toBeVisible();
  expect(billing.row.outstanding).toBe(32.4);
});

test('eligible order selection and permission boundaries survive refresh', async ({ page, billing, auth }) => {
  auth.employee = { ...auth.employee!, permissions: ['workspace.read','account.self','billing.read'] };
  await page.goto('/billing');
  await expect(page.getByRole('heading', { name: 'Invoices' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Prepare draft' })).toBeHidden();
  await expect(page.getByText(order.orderId)).toBeHidden();
  expect(billing.keys).toHaveLength(0);
});

test('mobile keyboard selection and conflict preserve the draft', async ({ page, billing }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/billing');
  await page.getByRole('button', { name: 'Prepare draft' }).focus();
  await page.keyboard.press('Enter');
  await page.getByRole('radio').focus(); await page.keyboard.press('Space');
  billing.fail = 409;
  await page.getByRole('button', { name: 'Confirm draft' }).click();
  await expect(page.getByRole('alert')).toContainText('record changed');
  await expect(page.getByRole('radio')).toBeChecked();
  await page.getByRole('button', { name: 'Confirm draft' }).click();
  await expect(page.getByRole('heading', { name: 'Invoice draft' })).toBeVisible();
  await expect(page).toHaveURL(new RegExp('/billing\\?invoiceId=' + billing.row.id));
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Invoice draft' })).toBeVisible();
});

test('a pending issue cannot be submitted twice', async ({ page, billing }) => {
  await page.goto('/billing');
  await page.getByRole('button', { name: 'Prepare draft' }).click();
  await page.getByRole('radio').check();
  await page.getByRole('button', { name: 'Confirm draft' }).click();
  await page.getByRole('button', { name: 'Issue invoice' }).click();
  let release!: () => void, started!: () => void;
  const waiting = new Promise<void>(resolve => release = resolve);
  const observed = new Promise<void>(resolve => started = resolve);
  billing.pending = async () => { started(); await waiting; };
  const confirm = page.getByRole('button', { name: 'Confirm issue' });
  try {
    await confirm.click(); await observed;
    await expect(confirm).toBeDisabled();
  } finally { release(); }
  await expect(page.getByRole('heading', { name: 'INV-00000001' })).toBeVisible();
  expect(billing.keys).toHaveLength(2);
});
