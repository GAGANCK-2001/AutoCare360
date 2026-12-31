// Runs only as a child of the opt-in isolated validation host. Never log URLs,
// request/response bodies, browser errors, or any values supplied in the environment.
const { chromium } = require('../../../src/AutoCare360.Web/node_modules/playwright');
let stage = 'browser startup';
(async () => {
  let browser;
  try {
    browser = await chromium.launch({ headless: true, executablePath: process.env.AC360_BROWSER });
    const context = await browser.newContext(); // Certificate validation is enabled.
    const page = await context.newPage();
    let callback;
    page.on('request', request => {
      const url = new URL(request.url());
      if (url.origin === 'https://localhost:55643' && url.pathname === '/api/v1/auth/platform/callback') callback = url.href;
    });
    stage = 'sign-in';
    await page.goto('https://localhost:55643/api/v1/auth/platform/sign-in');
    if (new URL(page.url()).origin !== 'https://localhost:8443') throw Error('provider');
    await page.locator('#username').fill(process.env.AC360_DEMO_USER);
    await page.locator('#password').fill(process.env.AC360_DEMO_PASSWORD);
    await page.locator('#kc-login').click();
    await page.waitForURL('https://localhost:55643/api/v1/auth/platform/session');
    stage = 'session';
    if (!callback || !(await page.locator('body').innerText()).includes('"authenticated":true')) throw Error('session');
    console.log('SIGN_IN_CALLBACK_VALIDATED_SESSION=PASS');
    const request = (url, options = {}) => page.evaluate(async ({ url, options }) => {
      const response = await fetch(url, { ...options, redirect: 'manual' });
      return response.status;
    }, { url, options });
    stage = 'replay';
    const replay = await request(callback);
    if (replay !== 401) throw Error('replay');
    console.log('CALLBACK_REPLAY_DENIED=PASS');
    stage = 'directory denial';
    const denied = await request('https://localhost:55643/api/v1/platform/garages');
    if (denied !== 401 && denied !== 403) throw Error('policy');
    console.log('PRODUCTION_PLATFORM_DIRECTORY_POLICY_DENIES=PASS');
    stage = 'logout';
    const csrf = await request('https://localhost:55643/api/v1/auth/csrf');
    if (csrf !== 204) throw Error('csrf');
    const cookie = (await context.cookies()).find(c => c.name === 'XSRF-TOKEN');
    if (!cookie) throw Error('csrf cookie');
    const logout = await request('https://localhost:55643/api/v1/auth/platform/logout', { method: 'POST', headers: { 'X-XSRF-TOKEN': decodeURIComponent(cookie.value) } });
    if (logout !== 204) throw Error('logout');
    const session = await request('https://localhost:55643/api/v1/auth/platform/session');
    if (session !== 401) throw Error('logout session');
    console.log('LOGOUT_AND_SESSION_DENIAL=PASS');
  } catch (_) {
    console.log('BROWSER_CHECK_FAILED_AT=' + stage);
    process.exitCode = 1;
  } finally {
    if (browser) await browser.close();
  }
})();
