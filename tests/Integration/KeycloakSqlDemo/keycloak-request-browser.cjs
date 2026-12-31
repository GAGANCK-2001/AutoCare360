// Isolated test child. Never print URLs, responses, credentials, codes or tokens.
const { chromium } = require('../../../src/AutoCare360.Web/node_modules/playwright');
(async () => {
  let browser;
  try {
    browser = await chromium.launch({ headless: true, executablePath: process.env.AC360_BROWSER });
    const context = await browser.newContext(); // Normal certificate validation remains enabled.
    const page = await context.newPage();
    await page.goto('https://localhost:55643/api/v1/auth/platform/sign-in');
    if (new URL(page.url()).origin !== 'https://localhost:8443') throw Error();
    await page.locator('#username').fill(process.env.AC360_DEMO_USER);
    await page.locator('#password').fill(process.env.AC360_DEMO_PASSWORD);
    await page.locator('#kc-login').click();
    await page.waitForURL('https://localhost:55643/api/v1/auth/platform/session');
    if (!(await page.locator('body').innerText()).includes('"authenticated":true')) throw Error();
    const send = (path, method = 'POST', csrf = true) => page.evaluate(async ({ path, method, nonce, csrf }) => {
      const headers = { 'X-Test-Nonce': nonce };
      const token = document.cookie.split('; ').find(x => x.startsWith('XSRF-TOKEN='));
      if (csrf && token) headers['X-XSRF-TOKEN'] = decodeURIComponent(token.split('=', 2)[1]);
      const response = await fetch(path, { method, headers, redirect: 'manual' });
      return response.status;
    }, { path, method, csrf, nonce: process.env.AC360_REQUEST_NONCE });
    if (await send('/fixture/csrf', 'GET') !== 204) throw Error();
    if (await send('/fixture/denied', 'POST', false) !== 400) throw Error();
    if (await send('/fixture/denied') !== 204) throw Error();
    if (await send('/fixture/wait-grant', 'GET') !== 204) throw Error();
    if (await send('/fixture/select') !== 204) throw Error();
    if (await send('/fixture/create') !== 204) throw Error();
    if (await send('/fixture/replay') !== 204) throw Error();
    if (await send('/fixture/invalid') !== 400) throw Error();
    if (await send('/fixture/conflict') !== 409) throw Error();
    if (await send('/fixture/cross') !== 404) throw Error();
    if (await send('/fixture/select-south') !== 204) throw Error();
    if (await send('/fixture/check-in') !== 404) throw Error();
    if (await send('/fixture/select') !== 204) throw Error();
    if (await send('/fixture/check-in') !== 204) throw Error();
    if (await send('/fixture/check-in') !== 409) throw Error();
    if (await send('/fixture/convert') !== 204) throw Error();
    if (await send('/fixture/convert-replay') !== 204) throw Error();
    if (await send('/fixture/select-south') !== 204) throw Error();
    if (await send('/fixture/estimate-create') !== 404) throw Error();
    if (await send('/fixture/select') !== 204) throw Error();
    if (await send('/fixture/estimate-create') !== 204) throw Error();
    if (await send('/fixture/estimate-replay') !== 204) throw Error();
    if (await send('/fixture/estimate-draft') !== 204) throw Error();
    if (await send('/fixture/estimate-submit') !== 204) throw Error();
    if (await send('/fixture/estimate-approve') !== 204) throw Error();
    if (await send('/fixture/done') !== 204) throw Error();
    if (await send('/fixture/replay') !== 403) throw Error();
    if (await send('/fixture/convert-replay') !== 403) throw Error();
    if (await send('/fixture/estimate-replay') !== 403) throw Error();
    if (await send('/fixture/logout') !== 204) throw Error();
    console.log('KEYCLOAK_REQUEST_BROWSER=PASS');
  } catch (_) { console.log('KEYCLOAK_REQUEST_BROWSER=FAIL'); process.exitCode = 1; }
  finally { if (browser) await browser.close(); }
})();
