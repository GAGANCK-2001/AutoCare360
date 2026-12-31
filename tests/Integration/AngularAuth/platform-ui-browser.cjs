// Browser-only check of built static assets. This host has no SQL or identity provider.
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require('../../..//src/AutoCare360.Web/node_modules/playwright');

async function main() {
  const root = path.resolve(__dirname, '../../../src/AutoCare360.Api/wwwroot');
  let authenticated = false;
  const server = http.createServer((req, res) => {
    const pathname = new URL(req.url, 'http://localhost').pathname;
    if (pathname === '/api/v1/auth/platform/session') {
      res.writeHead(authenticated ? 200 : 401, { 'Content-Type': 'application/json' });
      res.end(authenticated ? '{"authenticated":true}' : '{}');
      return;
    }
    const file = pathname === '/platform' || pathname === '/' ? 'index.html' : pathname.slice(1);
    if (!/^[a-zA-Z0-9_.-]+$/.test(file)) { res.writeHead(404).end(); return; }
    const full = path.join(root, file);
    if (!fs.existsSync(full)) { res.writeHead(404).end(); return; }
    const type = file.endsWith('.html') ? 'text/html' : file.endsWith('.js') ? 'text/javascript' :
      file.endsWith('.css') ? 'text/css' : 'application/octet-stream';
    res.writeHead(200, { 'Content-Type': type });
    fs.createReadStream(full).pipe(res);
  });
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  let browser;
  try {
    browser = await chromium.launch({ headless: true, channel: 'chrome' });
    const page = await browser.newPage();
    const origin = `http://127.0.0.1:${server.address().port}`;
    await page.goto(origin + '/');
    if (await page.getByRole('link', { name: 'Platform administration sign in' }).getAttribute('href') !== '/platform')
      throw new Error('Platform entry point missing');
    const url = origin + '/platform';
    await page.goto(url);
    await page.getByText('Sign in with your platform identity.').waitFor();
    const link = await page.getByRole('link', { name: 'Sign in to platform' }).getAttribute('href');
    if (link !== '/api/v1/auth/platform/sign-in-ui') throw new Error('Unexpected sign-in link');
    authenticated = true;
    await page.reload();
    await page.getByText('Signing in does not itself grant platform access.').waitFor();
    if (await page.getByRole('link', { name: 'Sign in to platform' }).count()) throw new Error('Unexpected sign-in link after authentication');
    console.log('PLATFORM_UI_STATIC_BROWSER=PASS');
  } finally {
    await browser?.close();
    await new Promise(resolve => server.close(resolve));
  }
}
main().catch(() => { console.error('PLATFORM_UI_STATIC_BROWSER=FAIL'); process.exitCode = 1; });
