import { createRequire } from 'node:module';
import { mkdir } from 'node:fs/promises';
import path from 'node:path';
const require = createRequire(path.join(process.cwd(), 'package.json'));
const { chromium, expect } = require('@playwright/test');
const { AC004E_SYNTHETIC_PASSWORD: password, AC004E_SYNTHETIC_REPLACEMENT: replacement } = process.env;
if (!password || !replacement) throw new Error('Run via the isolated validation harness.');
const security = process.env.AC004F_VALIDATE === 'true';
const demo = process.env.AC004F_DEMO === 'true';
const followup = process.env.AC004F_FOLLOWUP === 'true';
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
  await signIn(demo ? 'manager' : 'admin', 'NORTH', password);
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
  if (followup) {
    await verifyIdentityBoundaries(context, page, signIn, nav);
    // Restore the starting tenant before exercising the existing end-to-end workflows.
    await page.getByRole('button', { name: 'Log out' }).click();
    await expect(page.getByRole('status')).toHaveText('You have signed out.');
    await signIn('admin', 'NORTH', password);
    await expect(page.getByRole('heading', { name: 'Dashboard', exact: true })).toBeVisible();
    await nav('Customers');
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

async function verifyIdentityBoundaries(context, page, signIn, nav) {
  const api = '/api/v1';
  const customers = api + '/customers';
  const vehicles = api + '/vehicles';
  const northEmail = 'followup-north@example.test';
  const southEmail = 'followup-south@example.test';
  const registration = 'F-NORTH';
  const customer = (email, firstName = 'Followup', lastName = 'Fresh') =>
    ({ email, firstName, lastName, phoneNumber: '555-0118' });
  const call = (tab, url, method = 'GET', data, token) => tab.evaluate(async input => {
    const headers = new Headers();
    if (input.data) headers.set('Content-Type', 'application/json');
    if (input.token) headers.set('X-XSRF-TOKEN', input.token);
    const response = await fetch(input.url, { method: input.method, headers,
      body: input.data ? JSON.stringify(input.data) : undefined });
    return { status: response.status, body: response.status === 200 || response.status === 201 ? await response.json() : null };
  }, { url, method, data, token });
  const status = (result, expected) => {
    if (result.status !== expected) throw new Error('Unexpected status in security acceptance check');
    return result.body;
  };
  const csrf = async tab => {
    status(await call(tab, api + '/auth/csrf'), 204);
    const cookie = await tab.evaluate(() => document.cookie.split('; ').find(value => value.startsWith('XSRF-TOKEN=')));
    if (!cookie) throw new Error('Missing browser request token');
    return decodeURIComponent(cookie.slice('XSRF-TOKEN='.length));
  };

  phase = 'real Chromium mismatched CSRF pair and fresh recovery';
  const northToken = await csrf(page);
  const independent = await browser.newContext({ baseURL: origin, ignoreHTTPSErrors: true, serviceWorkers: 'block' });
  let mismatchToken;
  try {
    await independent.route('**/*', route => new URL(route.request().url()).origin === origin ? route.continue() : route.abort());
    const outsider = await independent.newPage();
    await outsider.goto('/');
    mismatchToken = await csrf(outsider);
  } finally {
    await independent.close();
  }
  status(await call(page, customers, 'POST', customer('mismatch-rejected@example.test'), mismatchToken), 400);
  const north = status(await call(page, customers, 'POST', customer(northEmail, 'Followup', 'Initial'), northToken), 201);
  status(await call(page, customers + '/' + north.id, 'PUT', customer(northEmail, 'Rejected', 'Mismatch'), mismatchToken), 400);
  const unchanged = status(await call(page, customers + '/' + north.id), 200);
  if (unchanged.firstName !== 'Followup' || unchanged.lastName !== 'Initial') throw new Error('Rejected update changed the record');
  status(await call(page, customers + '/' + north.id, 'PUT', customer(northEmail), await csrf(page)), 200);
  const vehicle = status(await call(page, vehicles, 'POST', {
    customerId: north.id, registrationNumber: registration, make: 'Synthetic', model: 'Fixture', year: 2024,
  }, await csrf(page)), 201);

  phase = 'two real tabs and persisted logout';
  await page.reload();
  await expect(page.getByText(northEmail, { exact: true })).toBeVisible();
  const second = await context.newPage();
  await second.goto('/customers');
  await expect(second.getByText(northEmail, { exact: true })).toBeVisible();
  await second.getByRole('navigation').getByRole('button', { name: 'Vehicles', exact: true }).click();
  await expect(second.getByText(registration, { exact: true })).toBeVisible();
  await second.getByRole('button', { name: 'Edit ' + registration }).click();
  await expect(second.getByRole('dialog', { name: 'Edit vehicle' })).toBeVisible();
  const oldToken = await csrf(page);
  const cookies = await context.cookies(origin);
  const session = cookies.find(cookie => cookie.name === '__Host-AutoCare360');
  if (!session?.httpOnly || !session.secure) throw new Error('Missing protected session cookie');
  await page.getByRole('button', { name: 'Log out' }).click();
  await expect(page.getByRole('status')).toHaveText('You have signed out.');
  await assertWorkspaceCleared(page);
  await assertWorkspaceCleared(second);
  // Validate the old session in a disposable, separate context. Keep it out of the active tabs.
  const revoked = await browser.newContext({ baseURL: origin, ignoreHTTPSErrors: true, serviceWorkers: 'block' });
  try {
    await revoked.addCookies([{ name: session.name, value: session.value, url: origin, httpOnly: true, secure: true, sameSite: 'Lax' }]);
    for (const endpoint of [api + '/auth/me', customers, vehicles]) {
      const response = await revoked.request.get(endpoint);
      if (response.status() !== 401) throw new Error('Revoked SQL session was accepted');
    }
    const response = await revoked.request.post(customers, { data: customer('revoked-rejected@example.test') });
    if (response.status() !== 401) throw new Error('Revoked session could mutate');
  } finally {
    await revoked.close();
  }

  phase = 'Back, Forward, direct navigation and refresh after logout';
  await second.goBack();
  await assertWorkspaceCleared(second);
  await second.goForward();
  await assertWorkspaceCleared(second);
  for (const route of ['/customers', '/vehicles']) {
    await second.goto(route);
    await assertWorkspaceCleared(second);
    await second.reload();
    await assertWorkspaceCleared(second);
  }

  phase = 'stale prior identity token and different tenant isolation';
  await signIn('admin', 'SOUTH', password);
  await expect(page.getByRole('heading', { name: 'Dashboard', exact: true })).toBeVisible();
  await nav('Customers');
  await expect(page.getByText('No customers match these filters.')).toBeVisible();
  await expect(page.getByText(northEmail, { exact: true })).toHaveCount(0);
  await assertWorkspaceCleared(second);
  const southToken = await csrf(page);
  status(await call(page, customers, 'POST', customer('stale-rejected@example.test'), oldToken), 400);
  const south = status(await call(page, customers, 'POST', customer(southEmail, 'Fresh', 'South'), southToken), 201);
  status(await call(page, customers + '/' + south.id, 'PUT', customer(southEmail, 'Rejected', 'Stale'), oldToken), 400);
  const southUnchanged = status(await call(page, customers + '/' + south.id), 200);
  if (southUnchanged.firstName !== 'Fresh' || southUnchanged.lastName !== 'South') throw new Error('Stale update changed the record');
  status(await call(page, customers + '/' + north.id), 404);
  status(await call(page, vehicles + '/' + vehicle.id), 404);
  await nav('Vehicles');
  await expect(page.getByText('No vehicles match these filters.')).toBeVisible();
  await expect(page.getByText(registration, { exact: true })).toHaveCount(0);
  await second.close();
  console.log('Real Chromium verified mismatched and stale antiforgery pairs, fresh writes, cross-tab logout, revoked-session 401s, protected history/navigation and tenant switch.');

  async function assertWorkspaceCleared(tab) {
    await expect(tab.getByRole('heading', { name: 'Login Details' })).toBeVisible();
    await expect(tab.getByRole('navigation', { name: 'Main navigation' })).toHaveCount(0);
    await expect(tab.getByRole('dialog')).toHaveCount(0);
    await expect(tab.getByText(northEmail, { exact: true })).toHaveCount(0);
    await expect(tab.getByText(registration, { exact: true })).toHaveCount(0);
  }
}
