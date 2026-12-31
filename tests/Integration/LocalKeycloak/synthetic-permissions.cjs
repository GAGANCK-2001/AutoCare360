// Browser output is restricted to fixed status markers; secrets and URLs stay in memory.
const { chromium } = require('../../../src/AutoCare360.Web/node_modules/playwright');
const readline = require('readline');
const input = readline.createInterface({ input: process.stdin });
const control = command => new Promise((resolve, reject) => {
  input.once('line', line => line === 'OK' ? resolve() : reject(Error('control')));
  console.log('CONTROL=' + command);
});
let stage = 'browser startup';
(async () => {
  let browser;
  try {
    browser = await chromium.launch({ headless: true, executablePath: process.env.AC360_BROWSER });
    const context = await browser.newContext();
    const page = await context.newPage();
    stage = 'sign-in';
    await page.goto('https://localhost:55643/api/v1/auth/platform/sign-in');
    if (new URL(page.url()).origin !== 'https://localhost:8443') throw Error('provider');
    await page.locator('#username').fill(process.env.AC360_DEMO_USER);
    await page.locator('#password').fill(process.env.AC360_DEMO_PASSWORD);
    await page.locator('#kc-login').click();
    await page.waitForURL('https://localhost:55643/api/v1/auth/platform/session');
    if (!(await page.locator('body').innerText()).includes('"authenticated":true')) throw Error('session');
    console.log('KEYCLOAK_PLATFORM_SESSION=PASS');
    const request = (path) => page.evaluate(async path => {
      const r = await fetch(path, { redirect: 'manual' });
      return { status: r.status, body: r.ok ? await r.json() : null };
    }, path);
    const list = '/api/v1/platform/garages';
    const detail = list + '/20000000-0000-0000-0000-000000000001';
    const denied = status => status === 401 || status === 403;
    stage = 'without assignment';
    if (!denied((await request(list)).status) || !denied((await request(detail)).status)) throw Error('initial access');
    console.log('NO_ASSIGNMENT_DENIES_LIST_AND_DETAIL=PASS');
    stage = 'different assignment';
    await control('GRANT_OTHER');
    if (!denied((await request(list)).status)) throw Error('other identity');
    console.log('DIFFERENT_IDENTITY_ASSIGNMENT_DENIED=PASS');
    stage = 'assigned access';
    await control('GRANT_CAPTURED');
    const a = await request(list), b = await request(detail);
    if (a.status !== 200 || a.body.totalCount !== 1 || a.body.items?.length !== 1 ||
        a.body.items[0].code !== 'SYN-G' || b.status !== 200 || b.body.code !== 'SYN-G' ||
        b.body.workshops?.totalCount !== 1 || b.body.workshops.items?.[0]?.code !== 'SYN-W') throw Error('data');
    console.log('ASSIGNMENT_READS_SYNTHETIC_LIST_AND_DETAIL=PASS');
    stage = 'employee isolation';
    const employee = await browser.newContext();
    const employeePage = await employee.newPage();
    await employeePage.setExtraHTTPHeaders({ 'X-Synthetic-Employee': 'yes' });
    const probe = await employeePage.goto('https://localhost:55643/api/v1/auth/synthetic-employee-probe');
    if (probe.status() !== 200) throw Error('employee authentication');
    const employeeAccess = await employeePage.goto('https://localhost:55643' + list);
    if (!denied(employeeAccess.status())) throw Error('employee access');
    await employee.close();
    console.log('AUTHENTICATED_EMPLOYEE_FORGED_CLAIMS_DENIED=PASS');
    stage = 'revocation';
    await control('REVOKE');
    if (!denied((await request(list)).status) || !denied((await request(detail)).status)) throw Error('revocation');
    console.log('REMOVED_ASSIGNMENT_DENIES_LIST_AND_DETAIL=PASS');
  } catch (_) {
    console.log('SYNTHETIC_CHECK_FAILED_AT=' + stage);
    process.exitCode = 1;
  } finally {
    input.close();
    if (browser) await browser.close();
  }
})();
