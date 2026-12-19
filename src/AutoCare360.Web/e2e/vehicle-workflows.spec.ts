import type { Locator, Page } from '@playwright/test';
import { ada, bea, fox } from './customer-api.fixture';
import { expect, sampleVehicle, test } from './vehicle-api.fixture';

const vehiclesPath = '/api/v1/vehicles';
const customersPath = '/api/v1/customers';
const vehicleUrl = '/vehicles?customerId=' + ada.id;
const table = (page: Page) => page.getByRole('region', { name: 'Vehicles table' });
const reg = (page: Page, number: string) => table(page).getByRole('cell', { name: number, exact: true });
const editor = (page: Page) => page.getByRole('dialog', { name: /^(Register|Edit) vehicle$/ });
const filter = (page: Page) => page.getByRole('group', { name: 'Customer filter', exact: true });

async function openVehicles(page: Page, path = '/vehicles', expectedRegistration = 'QA-101') {
  await page.goto(path);
  await expect(page.getByRole('heading', { name: 'Vehicles', exact: true })).toBeVisible();
  await expect(reg(page, expectedRegistration)).toBeVisible();
}

async function openRegistration(page: Page) {
  await page.getByRole('button', { name: 'Register Vehicle', exact: true }).click();
  const dialog = editor(page);
  await expect(dialog).toBeVisible();
  return dialog;
}

async function populate(dialog: Locator, registration: string) {
  await dialog.getByRole('textbox', { name: /^Registration number/ }).fill(registration);
  await dialog.getByRole('textbox', { name: /^Make/ }).fill('Toyota');
  await dialog.getByRole('textbox', { name: /^Model/ }).fill('Corolla');
  await dialog.getByRole('spinbutton', { name: /^Year/ }).fill('2024');
}

async function choose(picker: Locator, search: string, name: string) {
  await picker.getByRole('searchbox').fill(search);
  await picker.getByRole('button', { name: new RegExp(name) }).press('Enter');
  await expect(picker.getByText(name, { exact: true })).toBeVisible();
}

async function openDelete(page: Page, registration: string) {
  const button = page.getByRole('button', { name: 'Delete ' + registration, exact: true });
  await button.click();
  const dialog = page.getByRole('dialog', { name: 'Delete vehicle?' });
  await expect(dialog).toBeVisible();
  return dialog;
}

test('dashboard navigation and registration shortcut open the Vehicles workspace', async ({ page, vehicles }) => {
  await page.goto('/dashboard');
  await page.getByRole('navigation').getByRole('button', { name: 'Vehicles', exact: true }).click();
  await expect(page).toHaveURL(/\/vehicles$/);
  await expect(reg(page, 'QA-101')).toBeVisible();
  await page.getByRole('link', { name: 'AutoCare360 dashboard' }).click();
  await page.getByRole('link', { name: /Register Vehicle/ }).click();
  await expect(editor(page)).toBeVisible();
  await expect(page).toHaveURL(/\/vehicles(?:\?add=1)?$/);
  expect(vehicles.calls.some(call => call.path === vehiclesPath && call.method === 'GET')).toBe(true);
});

test('customer picker pages search results and selects by keyboard', async ({ page, vehicles }) => {
  await openVehicles(page);
  const dialog = await openRegistration(page);
  const picker = dialog.getByRole('group', { name: 'Customer (required)' });
  await picker.getByRole('searchbox').fill('555-01');
  await expect(picker.getByText('Page 1 of 2')).toBeVisible();
  await picker.getByRole('button', { name: 'Next customers' }).click();
  await expect(picker.getByText('Page 2 of 2')).toBeVisible();
  await picker.getByRole('button', { name: /Fox Wren/ }).press('Enter');
  await expect(picker.getByText('Fox Wren', { exact: true })).toBeVisible();
  await populate(dialog, ' qa-107 ');
  await dialog.getByRole('button', { name: 'Register vehicle', exact: true }).click();
  await expect(reg(page, 'QA-107')).toBeVisible();
  expect(vehicles.calls.find(call => call.method === 'POST')?.body)
    .toMatchObject({ customerId: fox.id, registrationNumber: 'QA-107' });
  expect(vehicles.calls.filter(call => call.path === customersPath).map(call => call.query.get('pageNumber')))
    .toEqual(['1', '2']);
});

test('validates required fields and registers multiple vehicles for one customer', async ({ page, vehicles }) => {
  await openVehicles(page, vehicleUrl);
  for (const registration of ['QA-107', 'QA-108']) {
    const dialog = await openRegistration(page);
    const submit = dialog.getByRole('button', { name: 'Register vehicle', exact: true });
    await submit.click();
    await expect(dialog.getByText('This field is required.', { exact: true })).toHaveCount(4);
    await populate(dialog, registration);
    await dialog.getByRole('spinbutton', { name: /^Year/ }).fill('1899');
    await submit.click();
    await expect(dialog.getByText(/Enter a whole year/)).toBeVisible();
    await dialog.getByRole('spinbutton', { name: /^Year/ }).fill('2024');
    await submit.click();
    await expect(reg(page, registration)).toBeVisible();
  }
  const creates = vehicles.calls.filter(call => call.method === 'POST');
  expect(creates.map(call => call.body)).toEqual([
    expect.objectContaining({ customerId: ada.id, registrationNumber: 'QA-107' }),
    expect.objectContaining({ customerId: ada.id, registrationNumber: 'QA-108' }),
  ]);
});

test('edits details with the owner displayed read-only', async ({ page, vehicles }) => {
  await openVehicles(page);
  await page.getByRole('button', { name: 'Edit QA-101' }).click();
  const dialog = editor(page);
  await expect(dialog.getByText('Ada Lane', { exact: false })).toBeVisible();
  await expect(dialog.getByRole('searchbox')).toHaveCount(0);
  await dialog.getByRole('textbox', { name: /^Model/ }).fill('Corolla Hybrid');
  await dialog.getByRole('button', { name: 'Update vehicle' }).click();
  await expect(table(page).getByRole('cell', { name: 'Corolla Hybrid', exact: true })).toBeVisible();
  expect(vehicles.calls.find(call => call.method === 'PUT')?.body)
    .toEqual({ registrationNumber: 'QA-101', make: 'Toyota', model: 'Corolla Hybrid', year: 2021 });
});

test('duplicate conflict preserves values and a corrected submission succeeds', async ({ page, vehicles }) => {
  await openVehicles(page, vehicleUrl);
  const dialog = await openRegistration(page);
  await populate(dialog, 'qa-101');
  const pending = vehicles.holdNext(call => call.method === 'POST');
  await dialog.getByRole('button', { name: 'Register vehicle', exact: true }).click();
  await pending.started;
  await expect(dialog.getByRole('button', { name: 'Saving…' })).toBeDisabled();
  await dialog.locator('input').last().press('Enter');
  pending.release();
  await expect(dialog.getByRole('alert')).toContainText('registration number already exists');
  const registration = dialog.getByRole('textbox', { name: /^Registration number/ });
  await expect(registration).toHaveValue('qa-101');
  expect(vehicles.calls.filter(call => call.method === 'POST')).toHaveLength(1);
  await registration.fill('QA-107');
  await dialog.getByRole('button', { name: 'Register vehicle', exact: true }).click();
  await expect(reg(page, 'QA-107')).toBeVisible();
});

test('cancels deletion, then confirms and returns from an empty later page', async ({ page, vehicles }) => {
  await openVehicles(page);
  await page.getByRole('combobox', { name: 'Rows per page' }).selectOption({ label: '5' });
  await expect(page.getByText(/Showing 1–5 of 6/)).toBeVisible();
  await page.getByRole('button', { name: 'Next', exact: true }).click();
  await expect(reg(page, 'QA-101')).toBeVisible();
  let dialog = await openDelete(page, 'QA-101');
  await dialog.getByRole('button', { name: 'Cancel' }).click();
  await expect(reg(page, 'QA-101')).toBeVisible();
  expect(vehicles.calls.filter(call => call.method === 'DELETE')).toHaveLength(0);
  dialog = await openDelete(page, 'QA-101');
  await dialog.getByRole('button', { name: 'Delete permanently' }).click();
  await expect(page.getByText(/Showing 1–5 of 5/)).toBeVisible();
  await expect(reg(page, 'QA-101')).toBeHidden();
  const deleted = vehicles.calls.findIndex(call => call.method === 'DELETE');
  expect(vehicles.calls.slice(deleted + 1).map(call => call.query.get('pageNumber'))).toEqual(['2', '1']);
});

test('customer navigation, selection, clear, history and refresh preserve the correct GUID', async ({ page, vehicles }) => {
  await page.goto('/customers');
  await page.getByRole('link', { name: 'View vehicles for Ada Lane' }).click();
  await expect(page).toHaveURL(new RegExp('customerId=' + ada.id));
  await expect(reg(page, 'QA-101')).toBeVisible();
  await expect(reg(page, 'QA-106')).toBeHidden();
  await choose(filter(page), bea.email, 'Bea Lane');
  await expect(page).toHaveURL(new RegExp('customerId=' + bea.id));
  await expect(reg(page, 'QA-106')).toBeVisible();
  await filter(page).getByRole('button', { name: 'Clear customer' }).click();
  await expect(page).toHaveURL(/\/vehicles$/);
  await expect(reg(page, 'QA-101')).toBeVisible();
  await page.goBack();
  await expect(reg(page, 'QA-106')).toBeVisible();
  await page.goBack();
  await expect(reg(page, 'QA-101')).toBeVisible();
  await page.goForward();
  await expect(reg(page, 'QA-106')).toBeVisible();
  await page.reload();
  await expect(filter(page).getByText('Bea Lane', { exact: true })).toBeVisible();
  await expect(reg(page, 'QA-106')).toBeVisible();
  const listing = vehicles.calls.filter(call => call.path === vehiclesPath && call.method === 'GET');
  expect(listing.map(call => call.query.get('customerId'))).toEqual([ada.id, bea.id, null, bea.id, ada.id, bea.id, bea.id]);
});

test('search, field filters, sorting and reset reapply send the expected queries', async ({ page, vehicles }) => {
  await openVehicles(page);
  const search = page.getByRole('searchbox', { name: 'Search vehicles' });
  await search.fill('QA-101');
  await expect(page.getByText('1 result', { exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Reset filters' }).click();
  await expect(page.getByText('6 results', { exact: true })).toBeVisible();
  await search.fill('QA-101');
  await expect(page.getByText('1 result', { exact: true })).toBeVisible();
  expect(vehicles.calls.filter(call => call.query.get('search') === 'QA-101')).toHaveLength(2);
  await search.fill('');
  await page.getByRole('searchbox', { name: 'Make', exact: true }).fill('Toy');
  await page.getByRole('searchbox', { name: 'Model', exact: true }).fill('Cor');
  await page.getByRole('spinbutton', { name: 'Year', exact: true }).fill('2021');
  await page.getByRole('combobox', { name: 'Sort by' }).selectOption('registrationNumber');
  await page.getByRole('combobox', { name: 'Direction' }).selectOption('asc');
  await expect(page.getByText('2 results', { exact: true })).toBeVisible();
  await expect(table(page).locator('tbody tr').first()).toContainText('QA-101');
  const last = vehicles.calls.filter(call => call.path === vehiclesPath).at(-1);
  expect(Object.fromEntries(last!.query)).toMatchObject({
    make: 'Toy', model: 'Cor', year: '2021', sortBy: 'registrationNumber', sortDirection: 'asc',
  });
});

for (const endpoint of ['vehicles', 'customers'] as const) {
  test('cancels a delayed ' + endpoint + ' response when the search changes', async ({ page, vehicles }) => {
    await openVehicles(page);
    const isVehicle = endpoint === 'vehicles';
    const path = isVehicle ? vehiclesPath : customersPath;
    const old = isVehicle ? 'QA-101' : ada.email;
    const latest = isVehicle ? 'QA-106' : bea.email;
    const input = isVehicle ? page.getByRole('searchbox', { name: 'Search vehicles' }) : filter(page).getByRole('searchbox');
    const held = vehicles.holdNext(call => call.path === path && call.query.get('search') === old);
    const cancelled = page.waitForEvent('requestfailed', { predicate: request => {
      const url = new URL(request.url());
      return url.pathname === path && url.searchParams.get('search') === old;
    } });
    try {
      await input.fill(old);
      await held.started;
      await input.fill(latest);
      const oldResult = isVehicle ? reg(page, old) : filter(page).getByRole('button', { name: /Ada Lane/ });
      const latestResult = isVehicle ? reg(page, latest) : filter(page).getByRole('button', { name: /Bea Lane/ });
      await expect(latestResult).toBeVisible();
      expect((await cancelled).failure()?.errorText).toContain('ERR_ABORTED');
      held.release();
      await expect(oldResult).toBeHidden();
      await expect(latestResult).toBeVisible();
    } finally {
      held.release();
    }
  });

  for (const fault of ['network', 'server'] as const) {
    test(endpoint + ' recovers after a ' + fault + ' error', async ({ page, vehicles }) => {
      await openVehicles(page);
      const isVehicle = endpoint === 'vehicles';
      const path = isVehicle ? vehiclesPath : customersPath;
      const search = isVehicle ? 'QA-101' : ada.email;
      vehicles.failNext(call => call.path === path && call.query.get('search') === search, fault);
      const input = isVehicle ? page.getByRole('searchbox', { name: 'Search vehicles' }) : filter(page).getByRole('searchbox');
      await input.fill(search);
      await expect(page.getByRole('alert')).toContainText(isVehicle
        ? fault === 'network' ? 'Could not reach AutoCare360' : 'Could not load vehicles'
        : 'Could not search customers');
      await page.getByRole('button', { name: isVehicle ? 'Try again' : 'Retry search', exact: true }).click();
      await expect(isVehicle ? reg(page, 'QA-101') : filter(page).getByRole('button', { name: /Ada Lane/ })).toBeVisible();
      expect(vehicles.calls.filter(call => call.path === path && call.query.get('search') === search)).toHaveLength(2);
    });
  }
}

test('reports stale vehicles during edit and deletion and retains the listed row', async ({ page, vehicles }) => {
  await openVehicles(page);
  vehicles.rows = vehicles.rows.filter(row => row.id !== sampleVehicle.id);
  await page.getByRole('button', { name: 'Edit QA-101' }).click();
  const dialog = editor(page);
  await expect(dialog.getByRole('alert')).toHaveText('This vehicle no longer exists.');
  await expect(dialog.getByRole('button', { name: 'Update vehicle' })).toBeDisabled();
  await dialog.getByRole('button', { name: 'Cancel' }).click();
  const confirmation = await openDelete(page, 'QA-101');
  await confirmation.getByRole('button', { name: 'Delete permanently' }).click();
  await expect(confirmation.getByRole('alert')).toHaveText('This vehicle no longer exists.');
  await confirmation.getByRole('button', { name: 'Cancel' }).click();
  await expect(reg(page, 'QA-101')).toBeVisible();
});

test('reports stale owner selection and missing owner at save', async ({ page, api, vehicles }) => {
  await openVehicles(page);
  const dialog = await openRegistration(page);
  const picker = dialog.getByRole('group', { name: 'Customer (required)' });
  await choose(picker, bea.email, 'Bea Lane');
  api.rows = api.rows.filter(row => row.id !== bea.id);
  await populate(dialog, 'QA-107');
  await dialog.getByRole('button', { name: 'Register vehicle', exact: true }).click();
  await expect(dialog.getByRole('alert')).toContainText('selected customer no longer exists');
  await expect(dialog.getByRole('textbox', { name: /^Registration number/ })).toHaveValue('QA-107');
  expect(vehicles.rows).toHaveLength(6);
  await page.goto('/vehicles?customerId=' + bea.id);
  await expect(filter(page).getByRole('alert')).toHaveText('The selected customer no longer exists.');
});

test.describe('mobile vehicle workspace', () => {
  test.use({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true });

  test('contains horizontal scrolling and restores focus after keyboard dismissal', async ({ page, vehicles }) => {
    await openVehicles(page);
    const widths = await table(page).evaluate(element => ({
      region: element.clientWidth, scroll: element.scrollWidth,
      document: document.documentElement.scrollWidth, viewport: window.innerWidth,
    }));
    expect(widths.scroll).toBeGreaterThan(widths.region);
    expect(widths.document).toBeLessThanOrEqual(widths.viewport);
    const trigger = page.getByRole('button', { name: 'Delete QA-101' });
    await trigger.press('Enter');
    const dialog = page.getByRole('dialog', { name: 'Delete vehicle?' });
    await expect(dialog.getByRole('button', { name: 'Cancel' })).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(dialog.getByRole('button', { name: 'Delete permanently' })).toBeFocused();
    await page.keyboard.press('Escape');
    await expect(dialog).toBeHidden();
    await expect(trigger).toBeFocused();
    expect(vehicles.calls.some(call => call.method === 'DELETE')).toBe(false);
    const registration = await openRegistration(page);
    const bounds = await registration.boundingBox();
    expect(bounds).not.toBeNull();
    expect(bounds!.x + bounds!.width).toBeLessThanOrEqual(widths.viewport);
  });
});
