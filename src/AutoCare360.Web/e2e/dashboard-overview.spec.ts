import { expect, test } from './repair-order-api.fixture';

test('dashboard shows linked workshop records and navigates to their pages', async ({ page, orders }) => {
  await page.goto('/dashboard');
  const section = page.getByRole('region', { name: 'Recent repair orders' }).first();
  await expect(section.getByText(orders.rows[0].orderNumber)).toBeVisible();
  await expect(section.getByText('Ada Lane')).toBeVisible();
  await expect(section.getByText('QA-101')).toBeVisible();
  await section.getByRole('link', { name: 'Ada Lane' }).click();
  await expect(page).toHaveURL(/\/customers$/);
  await page.goBack();
  await page.getByRole('region', { name: 'Recent repair orders' }).first().getByRole('link', { name: 'QA-101' }).click();
  await expect(page).toHaveURL(/\/vehicles\?customerId=/);
  await page.goBack();
  await page.getByRole('region', { name: 'Recent repair orders' }).first().getByRole('link', { name: orders.rows[0].orderNumber }).click();
  await expect(page).toHaveURL(/\/repair-orders\?orderId=/);
  await expect(page.getByRole('dialog', { name: 'Repair order details' })).toBeVisible();
});
