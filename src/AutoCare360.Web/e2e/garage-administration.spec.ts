import { expect } from '@playwright/test';
import { authTest as test, signIn } from './auth-api.fixture';

test('administrator reads garage and searches only through scoped API requests', async ({ page }) => {
  const workshopRequests: URLSearchParams[] = [];
  await page.route('**/api/v1/garage-administration/garage?**', route => {
    const params = new URL(route.request().url()).searchParams;
    workshopRequests.push(params);
    const pageNumber = Number(params.get('pageNumber'));
    const pageSize = Number(params.get('pageSize'));
    const workshops = Array.from({ length: 11 }, (_, i) => ({
      id: `north-${i + 1}`, code: `NORTH-${i + 1}`, name: `North workshop ${i + 1}`, timeZoneId: null,
    }));
    return route.fulfill({ json: { id: 'tenant-north', code: 'NORTH', name: 'North Garage', isActive: true,
      workshops: { items: workshops.slice((pageNumber - 1) * pageSize, pageNumber * pageSize), pageNumber, pageSize, totalCount: workshops.length },
    } });
  });
  const received: URLSearchParams[] = [];
  await page.route('**/api/v1/garage-administration/employees?**', route => {
    const params = new URL(route.request().url()).searchParams;
    received.push(params);
    return route.fulfill({ json: { items: params.get('search') ? [] : [
      { id: 'employee-north', userLogin: 'admin', displayName: 'North Administrator', state: 'Active', roles: ['administrator'] },
    ], pageNumber: 1, pageSize: 10, totalCount: params.get('search') ? 0 : 1 } });
  });
  await page.goto('/garage-administration');
  await expect(page.getByRole('heading', { name: 'Garage administration' })).toBeVisible();
  await expect(page.getByText('North Garage')).toBeVisible();
  await expect(page.getByText('11 workshops')).toBeVisible();
  await expect(page.getByText('North workshop 1 (NORTH-1)', { exact: true })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Previous workshops' })).toBeDisabled();
  await page.getByRole('button', { name: 'Next workshops' }).click();
  await expect(page.getByText('North workshop 11 (NORTH-11)', { exact: true })).toBeVisible();
  await expect(page.getByText('North workshop 1 (NORTH-1)', { exact: true })).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Next workshops' })).toBeDisabled();
  await page.getByRole('button', { name: 'Previous workshops' }).click();
  await expect(page.getByText('North workshop 1 (NORTH-1)', { exact: true })).toBeVisible();
  expect(workshopRequests.map(params => params.get('pageNumber'))).toEqual(['1', '2', '1']);
  expect(workshopRequests.every(params => !params.has('tenantId'))).toBe(true);
  await expect(page.getByText('North Administrator')).toBeVisible();
  await page.getByLabel('Search employees').fill('missing');
  await page.getByLabel('Account status').selectOption('Active');
  await page.getByRole('button', { name: 'Search', exact: true }).click();
  await expect(page.getByText('No employees match the selected filters.')).toBeVisible();
  expect(received.at(-1)?.get('search')).toBe('missing');
  expect(received.at(-1)?.get('state')).toBe('Active');
  expect(received.every(params => !params.has('tenantId'))).toBe(true);
});

test.describe('non administrator', () => {
  test.use({ anonymous: true });
  test('cannot open garage administration route', async ({ page }) => {
    let requests = 0;
    await page.route('**/api/v1/garage-administration/**', route => { requests++; return route.abort(); });
    await page.goto('/garage-administration');
    await signIn(page, 'technician');
    await expect(page.getByRole('heading', { name: 'Access denied' })).toBeVisible();
    expect(requests).toBe(0);
  });
});
