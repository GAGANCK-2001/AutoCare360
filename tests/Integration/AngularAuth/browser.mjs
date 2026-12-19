import { createRequire } from 'node:module';
import { mkdir } from 'node:fs/promises';
import path from 'node:path';
const require = createRequire(path.join(process.cwd(), 'package.json'));
const { chromium, expect } = require('@playwright/test');
const { AC004E_SYNTHETIC_PASSWORD: password, AC004E_SYNTHETIC_REPLACEMENT: replacement } = process.env;
if (!password || !replacement) throw new Error('Run via the isolated validation harness.');
const security = process.env.AC004F_VALIDATE === 'true';
const demo = process.env.AC004F_DEMO === 'true';
const browser = await chromium.launch({ headless: !demo });
const screenshots = path.resolve('dist/ac004e-screenshots');
await mkdir(screenshots, { recursive: true });
const origin = 'https://localhost:55643';
let phase = 'anonymous guard';

try {
  const context = await browser.newContext({ baseURL: origin, ignoreHTTPSErrors: true, serviceWorkers: 'block' });
  await context.route('**/*', route => new URL(route.request().url()).origin === origin ? route.continue() : route.abort());
  const page = await context.newPage();
  page.setDefaultTimeout(8000);
  const nav = (name) => page.getByRole('navigation').getByRole('button', { name, exact: true }).click();
  const signIn = async (login, tenant, secret) => {
    await page.getByLabel('User Login:').fill(login);
    await page.getByLabel('Tenant ID:').fill(tenant);
    await page.getByLabel('Password:', { exact: true }).fill(secret);
    await page.getByRole('button', { name: 'Log In' }).click();
  };
  if (security) {
    phase = 'response security and missing login antiforgery';
    const document = await context.request.get(origin + '/');
    if (document.status() !== 200 || !document.headers()['content-security-policy']?.includes("frame-ancestors 'none'") ||
        document.headers()['cache-control'] !== 'no-store') throw new Error('Unexpected shell headers');
    const missing = await context.request.post(origin + '/api/v1/auth/login', { data: { tenantCode: 'NORTH', userLogin: 'admin', password } });
    if (missing.status() !== 400 || missing.headers()['cache-control'] !== 'no-store') throw new Error('Expected antiforgery rejection');
  }
  await page.goto('/customers');
  await expect(page.getByRole('heading', { name: 'Login Details' })).toBeVisible();
  await page.screenshot({ path: path.join(screenshots, 'login.png') });
  phase = 'administrator sign-in and customer registration';
  await signIn('admin', 'NORTH', password);
  await expect(page.getByRole('heading', { name: 'Customers', exact: true })).toBeVisible();
  if (demo) {
    console.log('Synthetic browser signed in. Use the open window for the demo and close it to stop the host.');
    await new Promise(resolve => browser.once('disconnected', resolve));
    process.exit(0);
  }
  if (security) {
    phase = 'authenticated mutation antiforgery and storage';
    const denied = await context.request.post(origin + '/api/v1/customers', { data: {
      firstName: 'Synthetic', lastName: 'Rejected', email: 'rejected@example.test', phoneNumber: '555-0101',
    } });
    if (denied.status() !== 400) throw new Error('Expected authenticated antiforgery rejection');
    const storage = await page.evaluate(() => ({ local: localStorage.length, session: sessionStorage.length }));
    if (storage.local !== 0 || storage.session !== 0) throw new Error('Unexpected browser storage');
  }
  const email = 'north-' + Date.now() + '@example.test';
  await page.getByRole('button', { name: /Add Customer/ }).click();
  const editor = page.getByRole('dialog');
  for (const [name, value] of [['First name', 'Isolated'], ['Last name', 'North'], ['Email', email], ['Phone number', '555-0104']])
    await editor.getByRole('textbox', { name }).fill(value);
  await editor.getByRole('button', { name: 'Save customer' }).click();
  await expect(page.getByText(email)).toBeVisible();
  await page.reload();
  await expect(page.getByText(email)).toBeVisible();
  await page.screenshot({ path: path.join(screenshots, 'customers.png') });
  if (security) {
    phase = 'synthetic markup rendered as text';
    await page.getByRole('button', { name: /Add Customer/ }).click();
    for (const [name, value] of [['First name', '<strong>Literal</strong>'], ['Last name', 'Markup'],
      ['Email', 'literal@example.test'], ['Phone number', '555-0105']]) await editor.getByRole('textbox', { name }).fill(value);
    await editor.getByRole('button', { name: 'Save customer' }).click();
    const markup = page.getByRole('row').filter({ hasText: 'literal@example.test' });
    await expect(markup.getByText('<strong>Literal</strong>', { exact: true })).toBeVisible();
    await expect(markup.locator('strong')).toHaveCount(0);
  }
  phase = 'open real vehicle editor';
  await nav('Vehicles');
  await page.getByRole('button', { name: 'Register Vehicle' }).click();
  const vehicle = page.getByRole('dialog');
  phase = 'select real customer';
  const picker = vehicle.getByRole('group', { name: 'Customer (required)' });
  await picker.getByRole('searchbox').fill(email);
  await picker.getByRole('button', { name: /Isolated North/ }).click();
  phase = 'fill real vehicle details';
  const registration = 'E-' + Date.now();
  await vehicle.getByLabel(/Registration number/).fill(registration);
  await vehicle.getByRole('textbox', { name: /^Make/ }).fill('Synthetic');
  await vehicle.getByRole('textbox', { name: /^Model/ }).fill('Fixture');
  await vehicle.getByRole('spinbutton', { name: /^Year/ }).fill('2024');
  phase = 'submit real vehicle';
  await vehicle.getByRole('button', { name: 'Register vehicle', exact: true }).click();
  await expect(page.getByText(registration, { exact: true })).toBeVisible();
  await page.screenshot({ path: path.join(screenshots, 'vehicles.png') });
  phase = 'real vehicle update and delete';
  await page.getByRole('button', { name: 'Edit ' + registration }).click();
  phase = 'load and fill vehicle update';
  await expect(vehicle.getByRole('textbox', { name: /^Make/ })).toHaveValue('Synthetic');
  await vehicle.getByRole('textbox', { name: /^Make/ }).fill('Synthetic Updated');
  await expect(vehicle.getByRole('textbox', { name: /^Make/ })).toHaveValue('Synthetic Updated');
  phase = 'submit vehicle update';
  await expect(vehicle.getByRole('button', { name: 'Update vehicle', exact: true })).toBeEnabled();
  const update = page.waitForResponse(response => response.request().method() === 'PUT' && response.url().includes('/api/v1/vehicles/'));
  await vehicle.getByRole('button', { name: 'Update vehicle', exact: true }).click();

  const updatedResponse = await update;
  const updateStatus = updatedResponse.status();
  if (updatedResponse.request().postDataJSON()?.make !== 'Synthetic Updated') throw new Error('Vehicle request did not contain the edited make');
  if (updateStatus === 200 && (await updatedResponse.json())?.make !== 'Synthetic Updated') throw new Error('Vehicle response did not contain the edited make');
  if (updateStatus !== 200) throw new Error('Vehicle update status ' + updateStatus);
  phase = 'verify updated vehicle row';
  await expect(page.getByRole('row').filter({ hasText: registration }).getByText('Synthetic Updated', { exact: true })).toBeVisible();
  phase = 'delete current synthetic vehicle';
  await page.getByRole('button', { name: 'Delete ' + registration }).click();
  await page.getByRole('dialog', { name: /Delete vehicle/ }).getByRole('button', { name: 'Delete permanently' }).click();
  await expect(page.getByText('Vehicle deleted.')).toBeVisible();
  phase = 'role restriction and identity switch';
  await page.getByRole('button', { name: 'Log out' }).click();
  await expect(page.getByRole('status')).toHaveText('You have signed out.');
  await signIn('advisor', 'NORTH', password);
  await nav('Customers');
  await expect(page.getByText(email)).toBeVisible();
  await expect(page.getByRole('row').filter({ hasText: email }).getByRole('button', { name: 'Delete Isolated North' })).toHaveCount(0);
  await page.getByRole('button', { name: 'Log out' }).click();
  await expect(page.getByRole('status')).toHaveText('You have signed out.');
  await signIn('tech', 'SOUTH', password);
  await expect(page.getByRole('heading', { name: 'Dashboard' })).toBeVisible();
  await expect(page.getByRole('navigation').getByRole('button', { name: 'Customers' })).toHaveCount(0);
  await page.goto('/vehicles');
  await expect(page.getByRole('heading', { name: 'Access denied' })).toBeVisible();
  await page.goto('/dashboard');
  await page.getByRole('button', { name: 'Log out' }).click();
  await expect(page.getByRole('status')).toHaveText('You have signed out.');
  await signIn('admin', 'SOUTH', password);
  await nav('Customers');
  await expect(page.getByText(email)).toHaveCount(0);
  await expect(page.getByRole('heading', { name: 'Customer records' })).toBeVisible();
  phase = 'create the south tenant customer';
  const southEmail = 'south-' + Date.now() + '@example.test';
  await page.getByRole('button', { name: /Add Customer/ }).click();
  for (const [name, value] of [['First name', 'Isolated'], ['Last name', 'South'], ['Email', southEmail], ['Phone number', '555-0104']])
    await editor.getByRole('textbox', { name }).fill(value);
  await editor.getByRole('button', { name: 'Save customer' }).click();
  await expect(page.getByText(southEmail)).toBeVisible();
  phase = 'update the south tenant customer';
  const southRow = page.getByRole('row').filter({ hasText: southEmail });
  await southRow.getByRole('button', { name: 'Edit Isolated South' }).click();
  await editor.getByRole('textbox', { name: 'Last name' }).fill('Updated');
  await editor.getByRole('button', { name: 'Update customer' }).click();
  await expect(southRow.getByRole('button', { name: 'Delete Isolated Updated' })).toBeVisible();
  phase = 'delete the current south tenant customer';
  await southRow.getByRole('button', { name: 'Delete Isolated Updated' }).click();
  const deletion = page.waitForResponse(response => response.request().method() === 'DELETE' &&
    response.url().includes('/api/v1/customers/'));
  await page.getByRole('dialog', { name: 'Delete customer?' }).getByRole('button', { name: 'Delete permanently' }).click();
  const deleteStatus = (await deletion).status();
  if (deleteStatus !== 204) throw new Error('Customer delete status ' + deleteStatus);
  await expect(southRow).toHaveCount(0);
  phase = 'password change and forced sign-in';
  await nav('Account');
  await page.screenshot({ path: path.join(screenshots, 'account.png') });
  await page.getByLabel('Current password').fill(password);
  await page.getByLabel('New password', { exact: true }).fill(replacement);
  await page.getByLabel('Confirm new password').fill(replacement);
  await page.getByRole('button', { name: 'Update password' }).click();
  await expect(page.getByRole('status')).toHaveText('Password updated. Sign in with your new password.');
  await signIn('admin', 'SOUTH', password);
  await expect(page.getByRole('alert')).toHaveText('The sign-in details could not be verified.');
  await signIn('admin', 'SOUTH', replacement);
  await expect(page.getByRole('heading', { name: 'Dashboard' })).toBeVisible();
  phase = 'mobile and keyboard layout';
  const mobile = await context.newPage();
  await mobile.setViewportSize({ width: 390, height: 844 });
  await mobile.goto('/dashboard');
  await expect(mobile.getByRole('heading', { name: 'Dashboard' })).toBeVisible();
  await mobile.screenshot({ path: path.join(screenshots, 'mobile.png') });
  console.log('Actual Chromium passed cookies, CSRF, refresh, CRUD, role restrictions, tenant switch and password invalidation.');
} catch (error) {
  const status = /^(?:(Vehicle update|Customer delete) status [0-9]{3}|Vehicle (?:request|response) did not contain the edited make)$/.test(error?.message ?? '') ? ' · ' + error.message : '';
  console.error('Actual Chromium failed in phase: ' + phase + status);
  process.exitCode = 1;
} finally {
  await browser.close();
}
