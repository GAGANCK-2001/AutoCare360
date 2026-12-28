import { test as base, type Page } from '@playwright/test';
import type { Employee } from '../src/app/auth/auth.service';

const authPrefix = '/api/v1/auth/';
const all = ['workspace.read', 'account.self', 'customers.read', 'customers.write', 'customers.delete',
  'vehicles.read', 'vehicles.write', 'vehicles.delete', 'users.read'];
const readerWriter = all.filter(permission => !permission.endsWith('.delete') && permission !== 'users.read');
export const syntheticEmployee: Employee = {
  userId: 'employee-north', tenantId: 'tenant-north', displayName: 'Synthetic North',
  tenantCode: 'NORTH', roles: ['administrator'], permissions: all,
};

interface AuthFixture {
  employee: Employee | null;
  loginStatus: number;
  password: string;
}

export const authTest = base.extend<{ auth: AuthFixture; anonymous: boolean }>({
  anonymous: [false, { option: true }],
  auth: [async ({ context, baseURL, anonymous }, use) => {
    const origin = new URL(baseURL!).origin;
    const auth: AuthFixture = { employee: anonymous ? null : syntheticEmployee, loginStatus: 0, password: 'synthetic-only' };
    const unknown: string[] = [];
    let token = 0;
    const cookie = () => ({ 'set-cookie': 'XSRF-TOKEN=synthetic-csrf-' + ++token + '; Path=/; SameSite=Strict' });
    await context.route('**/api/v1/auth/**', async route => {
      const request = route.request();
      const url = new URL(request.url());
      if (url.origin !== origin || !url.pathname.startsWith(authPrefix)) return route.fallback();
      const path = url.pathname.slice(authPrefix.length);
      const problem = (status: number) => route.fulfill({
        status, contentType: 'application/problem+json', body: JSON.stringify({ title: 'Synthetic response', status }),
      });
      if (request.method() === 'GET' && path === 'csrf') return route.fulfill({ status: 204, headers: cookie() });
      if (request.method() === 'GET' && path === 'me') return auth.employee ? route.fulfill({ json: auth.employee }) : problem(401);
      if (request.method() !== 'POST' || !['login', 'logout', 'password/change'].includes(path)) {
        unknown.push(path);
        return route.abort('blockedbyclient');
      }
      const headers = await request.allHeaders();
      if (headers['x-xsrf-token'] !== 'synthetic-csrf-' + token) return problem(400);
      if (path === 'login') {
        if (auth.loginStatus) return problem(auth.loginStatus);
        const body = request.postDataJSON() as { password: string; userLogin: string; tenantCode: string };
        if (body.password !== auth.password || !['NORTH', 'SOUTH'].includes(body.tenantCode)) return problem(401);
        const roles = body.userLogin === 'multi' ? ['technician', 'service-advisor'] : [body.userLogin];
        const permissions = roles.includes('administrator') ? all : roles.some((role: string) =>
          role === 'service-advisor' || role === 'workshop-manager') ? readerWriter : ['workspace.read', 'account.self'];
        auth.employee = { ...syntheticEmployee, roles, permissions, tenantCode: body.tenantCode,
          tenantId: 'tenant-' + body.tenantCode.toLowerCase(), userId: body.userLogin + '-' + body.tenantCode,
          displayName: 'Synthetic ' + (body.tenantCode === 'NORTH' ? 'North' : 'South') };
        return route.fulfill({ json: auth.employee, headers: cookie() });
      }
      if (path === 'password/change') {
        if (!auth.employee) return problem(401);
        const body = request.postDataJSON() as { password: string; userLogin: string; tenantCode: string };
        if (body.currentPassword !== auth.password) return problem(400);
        auth.password = body.newPassword;
      }
      auth.employee = null;
      return route.fulfill({ status: 204, headers: cookie() });
    });
    await use(auth);
    if (unknown.length) throw new Error('Unexpected auth routes: ' + unknown.join(', '));
  }, { auto: true }],
});

export async function signIn(page: Page, role = 'administrator', tenant = 'NORTH', password = 'synthetic-only') {
  await page.getByLabel('User Login:').fill(role);
  await page.getByLabel('Password:', { exact: true }).fill(password);
  await page.getByLabel('Tenant ID:').fill(tenant);
  await page.getByRole('button', { name: 'Log In' }).click();
}
