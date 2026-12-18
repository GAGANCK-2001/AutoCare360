import type { Locator, Page } from '@playwright/test';
import { ada, bea, cy, fox, expect, test } from './customer-api.fixture';

const row = (page: Page, name: string) => page.getByRole('row').filter({ hasText: name });
const editor = (page: Page) => page.getByRole('dialog', { name: /^(Add|Edit) customer$/ });
const heading = (page: Page) => page.getByRole('heading', { name: 'Customers', exact: true });

async function openCustomers(page: Page) {
  await page.goto('/customers');
  await expect(heading(page)).toBeVisible();
  await expect(row(page, ada.email)).toBeVisible();
}

async function fillEditor(dialog: Locator, email: string) {
  await dialog.getByRole('textbox', { name: 'First name' }).fill('Grace');
  await dialog.getByRole('textbox', { name: 'Last name' }).fill('Synthetic');
  await dialog.getByRole('textbox', { name: 'Email' }).fill(email);
  await dialog.getByRole('textbox', { name: 'Phone number' }).fill('555-0110');
}

async function openDelete(page: Page, customer = ada) {
  await page.getByRole('button', { name: 'Delete ' + customer.firstName + ' ' + customer.lastName }).click();
  const dialog = page.getByRole('dialog', { name: 'Delete customer?' });
  await expect(dialog).toBeVisible();
  return dialog;
}

async function previewLogin(page: Page) {
  await page.goto('/');
  await page.getByLabel('User Login:').fill('Synthetic Preview');
  await page.getByLabel('Password:', { exact: true }).fill('preview-only');
  await page.getByLabel('Tenant ID:').fill('TEST');
  await page.getByRole('button', { name: 'Log In' }).click();
  await expect(page).toHaveURL(/\/dashboard$/);
  await expect(page.getByText('Synthetic Preview', { exact: true })).toBeVisible();
}

test('preview login opens the dashboard and the Customers navigation loads records', async ({ page, api }) => {
  await previewLogin(page);
  await page.getByRole('navigation').getByRole('button', { name: 'Customers' }).click();
  await expect(page).toHaveURL(/\/customers$/);
  await expect(row(page, ada.email)).toBeVisible();
  expect(api.requests.some(request => request.method === 'GET' && !request.id)).toBe(true);
});

test('direct customer route and refresh load the customer list', async ({ page, api }) => {
  await openCustomers(page);
  await page.reload();
  await expect(heading(page)).toBeVisible();
  await expect(row(page, ada.email)).toBeVisible();
  expect(api.requests.filter(request => request.method === 'GET' && !request.id)).toHaveLength(2);
});

test('registers and edits a customer through the typed forms', async ({ page, api }) => {
  await openCustomers(page);
  await page.getByRole('button', { name: /Add Customer/ }).click();
  const form = editor(page);
  await fillEditor(form, 'grace@example.test');
  await form.getByRole('button', { name: 'Save customer' }).click();
  await expect(page.getByText('Customer added.')).toBeVisible();
  await expect(row(page, 'grace@example.test')).toBeVisible();
  await page.getByRole('button', { name: 'Dismiss' }).click();
  await expect(page.getByText('Customer added.')).toBeHidden();
  await expect(heading(page)).toBeFocused();
  await page.getByRole('button', { name: 'Edit Grace Synthetic' }).click();
  const lastName = form.getByRole('textbox', { name: 'Last name' });
  await expect(lastName).toHaveValue('Synthetic');
  await lastName.fill('Updated');
  await form.getByRole('button', { name: 'Update customer' }).click();
  await expect(page.getByText('Customer updated.')).toBeVisible();
  await expect(row(page, 'grace@example.test')).toContainText('Updated');
  expect(api.requests.filter(request => ['POST', 'PUT'].includes(request.method)).map(request => request.method))
    .toEqual(['POST', 'PUT']);
});

test('shows required fields and rejects malformed email before sending a request', async ({ page, api }) => {
  await openCustomers(page);
  await page.getByRole('button', { name: /Add Customer/ }).click();
  const form = editor(page);
  await expect(form.locator('input[required]')).toHaveCount(4);
  await form.getByRole('button', { name: 'Save customer' }).click();
  await expect(form.getByText('This field is required.')).toHaveCount(4);
  await fillEditor(form, 'bad-email');
  await form.getByRole('button', { name: 'Save customer' }).click();
  await expect(form.getByText('Enter a valid email address.')).toBeVisible();
  expect(api.requests.some(request => request.method === 'POST')).toBe(false);
});

test('shows a duplicate-email conflict and retains entered values', async ({ page, api }) => {
  await openCustomers(page);
  await page.getByRole('button', { name: /Add Customer/ }).click();
  const form = editor(page);
  await fillEditor(form, ada.email);
  await form.getByRole('button', { name: 'Save customer' }).click();
  await expect(form.getByRole('alert')).toContainText('email address already exists');
  await expect(form.getByRole('textbox', { name: 'First name' })).toHaveValue('Grace');
  await expect(form.getByRole('textbox', { name: 'Email' })).toHaveValue(ada.email);
  expect(api.rows).toHaveLength(6);
});

test('searches, combines field filters, sorts, and navigates paginated results', async ({ page, api }) => {
  await openCustomers(page);
  await page.getByRole('searchbox', { name: 'Search customers' }).fill('Lane');
  await expect(page.getByText('2 results', { exact: true })).toBeVisible();
  await page.getByRole('searchbox', { name: 'First name' }).fill('Bea');
  await expect(page.getByText('1 result', { exact: true })).toBeVisible();
  await expect(row(page, bea.email)).toBeVisible();
  await expect(row(page, ada.email)).toBeHidden();
  await page.getByRole('button', { name: 'Reset filters' }).click();
  await expect(page.getByText('6 results', { exact: true })).toBeVisible();
  await page.getByRole('combobox', { name: 'Sort by' }).selectOption('firstName');
  await page.getByRole('combobox', { name: 'Direction' }).selectOption('asc');
  await page.getByRole('combobox', { name: 'Rows per page' }).selectOption({ label: '5' });
  await expect(page.getByText(/Showing 1–5 of 6 customers/)).toBeVisible();
  await expect(page.locator('tbody tr').first()).toContainText(ada.email);
  await page.getByRole('button', { name: 'Next' }).click();
  await expect(page.getByText(/Showing 6–6 of 6 customers/)).toBeVisible();
  await expect(row(page, fox.email)).toBeVisible();
  await expect(page.getByRole('button', { name: 'Next' })).toBeDisabled();
  await page.getByRole('button', { name: 'Previous' }).click();
  await expect(row(page, ada.email)).toBeVisible();
  expect(api.requests.some(({ params }) => params.get('sortBy') === 'firstName' &&
    params.get('sortDirection') === 'asc' && params.get('pageNumber') === '2')).toBe(true);
});

test('reset lets the same debounced search and sort trigger new requests', async ({ page, api }) => {
  await openCustomers(page);
  const search = page.getByRole('searchbox', { name: 'Search customers' });
  const sort = page.getByRole('combobox', { name: 'Sort by' });
  const reset = page.getByRole('button', { name: 'Reset filters' });
  for (let attempt = 1; attempt <= 2; attempt++) {
    await search.fill(ada.email);
    await expect(page.getByText('1 result', { exact: true })).toBeVisible();
    expect(api.requests.filter(({ params }) => params.get('search') === ada.email)).toHaveLength(attempt);
    await reset.click();
    await expect(page.getByText('6 results', { exact: true })).toBeVisible();
    await sort.selectOption('firstName');
    await expect.poll(() => api.requests.filter(({ params }) => params.get('sortBy') === 'firstName').length)
      .toBe(attempt);
    await expect(page.locator('tbody tr').first()).toContainText(fox.email);
    await reset.click();
    await expect(sort).toHaveValue('createdAtUtc');
    await expect(page.getByText('6 results', { exact: true })).toBeVisible();
  }
});

test('deletes a customer and removes the row', async ({ page, api }) => {
  await openCustomers(page);
  const dialog = await openDelete(page);
  await dialog.getByRole('button', { name: 'Delete permanently' }).click();
  await expect(page.getByText('Customer deleted.')).toBeVisible();
  await expect(dialog).toBeHidden();
  await expect(row(page, ada.email)).toBeHidden();
  expect(api.requests.filter(request => request.method === 'DELETE').map(request => request.id)).toEqual([ada.id]);
});

test('cancelled deletion keeps the row and sends no delete', async ({ page, api }) => {
  await openCustomers(page);
  const dialog = await openDelete(page);
  await dialog.getByRole('button', { name: 'Cancel' }).click();
  await expect(dialog).toBeHidden();
  await expect(row(page, ada.email)).toBeVisible();
  expect(api.requests.some(request => request.method === 'DELETE')).toBe(false);
});

test('shows a vehicle relationship conflict and keeps the customer', async ({ page, api }) => {
  api.blockedDeletes.add(ada.id);
  await openCustomers(page);
  const dialog = await openDelete(page);
  await dialog.getByRole('button', { name: 'Delete permanently' }).click();
  await expect(dialog.getByRole('alert')).toContainText('while vehicles are associated');
  await expect(dialog).toBeVisible();
  expect(api.rows).toContainEqual(ada);
});

for (const action of ['open edit', 'submit edit', 'confirm delete'] as const) {
  test('handles a stale customer on ' + action, async ({ page, api }) => {
    await openCustomers(page);
    if (action !== 'open edit') {
      if (action === 'submit edit') {
        await page.getByRole('button', { name: 'Edit Ada Lane' }).click();
        await expect(editor(page).getByRole('textbox', { name: 'First name' })).toHaveValue('Ada');
      } else {
        await openDelete(page);
      }
    }
    // Simulate a separate user's deletion after this browser observed the record.
    api.rows = api.rows.filter(customer => customer.id !== ada.id);
    if (action === 'open edit') {
      await page.getByRole('button', { name: 'Edit Ada Lane' }).click();
      await expect(editor(page).getByRole('button', { name: 'Update customer' })).toBeDisabled();
    } else if (action === 'submit edit') {
      await editor(page).getByRole('textbox', { name: 'First name' }).fill('Retained');
      await editor(page).getByRole('button', { name: 'Update customer' }).click();
      await expect(editor(page).getByRole('textbox', { name: 'First name' })).toHaveValue('Retained');
    } else {
      await page.getByRole('button', { name: 'Delete permanently' }).click();
    }
    await expect(page.getByRole('dialog').getByRole('alert')).toHaveText('This customer no longer exists.');
  });
}

test('deleting the last record on page two reloads page one', async ({ page, api }) => {
  await openCustomers(page);
  await page.getByRole('combobox', { name: 'Rows per page' }).selectOption({ label: '5' });
  await expect(row(page, ada.email)).toBeHidden();
  await page.getByRole('button', { name: 'Next' }).click();
  await expect(page.getByText(/Showing 6–6 of 6 customers/)).toBeVisible();
  const dialog = await openDelete(page);
  await dialog.getByRole('button', { name: 'Delete permanently' }).click();
  await expect(page.getByText(/Showing 1–5 of 5 customers/)).toBeVisible();
  await expect(row(page, cy.email)).toBeVisible();
  await expect(page.getByRole('button', { name: 'Previous' })).toBeDisabled();
  const deletion = api.requests.findIndex(request => request.method === 'DELETE');
  expect(api.requests.slice(deletion + 1).map(({ params }) => params.get('pageNumber'))).toEqual(['2', '1']);
});

test('keyboard opens the dialog, tabs to confirmation, and Escape restores focus', async ({ page, api }) => {
  await openCustomers(page);
  const toggle = page.getByRole('button', { name: 'Delete Ada Lane' });
  await toggle.focus();
  await page.keyboard.press('Enter');
  const dialog = page.getByRole('dialog', { name: 'Delete customer?' });
  await expect(dialog.getByRole('button', { name: 'Cancel' })).toBeFocused();
  await page.keyboard.press('Tab');
  await expect(dialog.getByRole('button', { name: 'Delete permanently' })).toBeFocused();
  await page.keyboard.press('Escape');
  await expect(dialog).toBeHidden();
  await expect(toggle).toBeFocused();
  expect(api.requests.some(request => request.method === 'DELETE')).toBe(false);
});

test.describe('mobile layout', () => {
  test.use({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true });

  test('keeps the table scroll inside the viewport and opens the registration form', async ({ page, api }) => {
    await openCustomers(page);
    const scroll = page.getByRole('region', { name: 'Customers table' });
    await expect(scroll).toBeVisible();
    const widths = await scroll.evaluate(element => ({
      available: element.clientWidth, table: element.scrollWidth,
      document: document.documentElement.scrollWidth, viewport: window.innerWidth,
    }));
    expect(widths.table).toBeGreaterThan(widths.available);
    expect(widths.document).toBeLessThanOrEqual(widths.viewport);
    await page.getByRole('button', { name: /Add Customer/ }).click();
    const form = editor(page);
    await expect(form).toBeVisible();
    const bounds = await form.boundingBox();
    expect(bounds).not.toBeNull();
    expect(bounds!.x + bounds!.width).toBeLessThanOrEqual(widths.viewport);
    expect(api.requests.some(request => request.method === 'POST')).toBe(false);
  });
});

test('logout returns to login and clears the preview user', async ({ page, api }) => {
  await previewLogin(page);
  await page.getByRole('button', { name: 'Log out' }).click();
  await expect(page).toHaveURL(/\/$/);
  await expect(page.getByRole('heading', { name: 'Login Details' })).toBeVisible();
  expect(await page.evaluate(() => sessionStorage.getItem('autocare360.previewUser'))).toBeNull();
  expect(api.requests).toHaveLength(0);
});
