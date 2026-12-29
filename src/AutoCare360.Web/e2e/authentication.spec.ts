import { expect } from '@playwright/test';
import { test } from './customer-api.fixture';
import { signIn } from './auth-api.fixture';

test.use({ anonymous: true });

test('sign-in errors stay local, throttling is visible and refresh restores a valid session', async ({ page, auth, api }) => {
  await page.goto('/customers');
  await expect(page).toHaveURL(/returnUrl=/);
  await signIn(page, 'administrator', 'NORTH', 'invalid');
  await expect(page.getByRole('alert')).toHaveText('The sign-in details could not be verified.');
  auth.loginStatus = 429;
  await signIn(page);
  await expect(page.getByRole('alert')).toContainText('Too many sign-in attempts');
  auth.loginStatus = 0;
  await signIn(page);
  await expect(page.getByRole('heading', { name: 'Customers', exact: true })).toBeVisible();
  await page.reload();
  await expect(page.getByText('ada@example.test')).toBeVisible();
  expect(api.requests.length).toBeGreaterThan(0);
});

for (const role of ['administrator', 'workshop-manager', 'service-advisor', 'technician', 'multi']) {
  test('server grants drive navigation and actions for ' + role, async ({ page, api }) => {
    await page.goto('/');
    await signIn(page, role);
    await expect(page.getByRole('heading', { name: 'Dashboard', exact: true })).toBeVisible();
    const nav = page.getByRole('navigation');
    await expect(nav.getByRole('button', { name: 'Garage administration', exact: true })).toHaveCount(role === 'administrator' ? 1 : 0);
    if (role === 'technician') {
      await expect(nav.getByRole('button', { name: 'Customers' })).toHaveCount(0);
      await page.goto('/customers');
      await expect(page.getByRole('heading', { name: 'Access denied' })).toBeVisible();
      expect(api.requests).toHaveLength(0);
      return;
    }
    await nav.getByRole('button', { name: 'Customers' }).click();
    await expect(page.getByRole('button', { name: /Add Customer/ })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Edit Ada Lane' })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Delete Ada Lane' })).toHaveCount(role === 'administrator' ? 1 : 0);
  });
}

test('password change, logout and tenant switch clear the old workspace', async ({ page, context, api }) => {
  await page.goto('/');
  await signIn(page);
  await page.getByRole('navigation').getByRole('button', { name: 'Account' }).click();
  await page.getByLabel('Current password').fill('synthetic-only');
  await page.getByLabel('New password', { exact: true }).fill('synthetic-replacement');
  await page.getByLabel('Confirm new password').fill('synthetic-replacement');
  await page.getByRole('button', { name: 'Update password' }).click();
  await expect(page.getByRole('status')).toHaveText('Password updated. Sign in with your new password.');
  await signIn(page, 'administrator', 'NORTH', 'synthetic-replacement');
  await page.getByRole('navigation').getByRole('button', { name: 'Customers' }).click();
  await expect(page.getByText('ada@example.test')).toBeVisible();
  const secondTab = await context.newPage();
  await secondTab.goto('/customers');
  await expect(secondTab.getByText('ada@example.test')).toBeVisible();
  await page.getByRole('button', { name: 'Log out' }).click();
  await expect(secondTab.getByRole('heading', { name: 'Login Details' })).toBeVisible();
  await expect(page.getByRole('status')).toHaveText('You have signed out.');
  await page.goBack();
  await expect(page.getByRole('heading', { name: 'Login Details' })).toBeVisible();
  api.rows.splice(0);
  await signIn(page, 'administrator', 'SOUTH', 'synthetic-replacement');
  await page.getByRole('navigation').getByRole('button', { name: 'Customers' }).click();
  await expect(page.getByText('Synthetic South')).toBeVisible();
  await expect(page.getByText('No customers match these filters.')).toBeVisible();
  await expect(page.getByText('ada@example.test')).toHaveCount(0);
});

test('session expiry clears an open operational workspace', async ({ page, auth, api }) => {
  await page.goto('/');
  await signIn(page);
  await page.getByRole('navigation').getByRole('button', { name: 'Customers' }).click();
  await expect(page.getByText('ada@example.test')).toBeVisible();
  auth.employee = null;
  await page.route('**/api/v1/customers?**', route => route.fulfill({
    status: 401, contentType: 'application/problem+json', body: '{"status":401}',
  }));
  await page.getByLabel('Search customers').fill('Ada');
  await expect(page.getByRole('heading', { name: 'Login Details' })).toBeVisible();
  await expect(page.getByRole('status')).toContainText('session ended');
  await expect(page.getByText('ada@example.test')).toHaveCount(0);
});
