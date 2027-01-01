// Isolated static browser test: no SQL, real identity provider, or application host.
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require('../../../src/AutoCare360.Web/node_modules/playwright');
let phase = 'start-server';

async function main() {
  const root = process.argv[2] ? path.resolve(process.argv[2]) : path.resolve(__dirname, '../../../artifacts/platform-workspace-build/browser');
  const garageId = '11111111-1111-4111-8111-111111111111';
  let selected = false;
  const server = http.createServer((req, res) => {
    const url = new URL(req.url, 'http://localhost');
    const json = (status, value, headers = {}) => { res.writeHead(status, { 'Content-Type': 'application/json', ...headers }); res.end(JSON.stringify(value)); };
    if (url.pathname === '/api/v1/auth/platform/session') return json(200, { authenticated: true });
    if (url.pathname === '/api/v1/platform/garages') {
      const pageNumber = Number(url.searchParams.get('pageNumber'));
      return json(200, { items: pageNumber === 1 ? [{ id: garageId, code: 'NORTH', name: 'Synthetic North', isActive: true }] : [], pageNumber, pageSize: 20, totalCount: 21 });
    }
    if (url.pathname === '/api/v1/auth/platform/csrf') return json(200, {}, { 'Set-Cookie': 'XSRF-TOKEN=synthetic; Path=/; SameSite=Strict' });
    if (url.pathname === `/api/v1/platform/workspace/garage/${garageId}` && req.method === 'POST') {
      if (req.headers['x-xsrf-token'] !== 'synthetic') return json(400, {});
      selected = true; return json(200, {});
    }
    if (url.pathname === '/api/v1/platform/workspace/garage') return json(selected ? 200 : 404, { garageId });
    if (url.pathname === '/api/v1/platform/workspace/customers') {
      if (!selected || req.headers['x-platform-garage'] !== garageId) return json(403, {});
      return json(200, { items: [], pageNumber: 1, pageSize: 10, totalCount: 0 });
    }
    const file = url.pathname === '/platform' ? 'index.html' : url.pathname.slice(1);
    if (!/^[a-zA-Z0-9_.-]+$/.test(file) || !fs.existsSync(path.join(root, file))) { res.writeHead(404).end(); return; }
    const type = file.endsWith('.html') ? 'text/html' : file.endsWith('.js') ? 'text/javascript' : file.endsWith('.css') ? 'text/css' : 'application/octet-stream';
    res.writeHead(200, { 'Content-Type': type }); fs.createReadStream(path.join(root, file)).pipe(res);
  });
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  let browser;
  try {
    phase = 'launch-browser';
    browser = await chromium.launch({ headless: true, channel: 'chrome' });
    const page = await browser.newPage();
    phase = 'load-platform';
    await page.goto(`http://127.0.0.1:${server.address().port}/platform`);
    await page.getByRole('heading', { name: 'Select a garage' }).waitFor();
    phase = 'select-garage';
    await page.getByRole('button', { name: 'Select', exact: true }).click();
    await page.getByText('Selected garage: Synthetic North').waitFor();
    phase = 'next-garage-page';
    await page.getByRole('button', { name: 'Next', exact: true }).first().click();
    await page.getByText('Page 2; 21 garages total.').waitFor();
    console.log('SYNTHETIC_PLATFORM_SELECTION_BROWSER=PASS');
  } finally {
    await browser?.close();
    await new Promise(resolve => server.close(resolve));
  }
}
main().catch(() => { console.error('SYNTHETIC_PLATFORM_SELECTION_BROWSER=FAIL; PHASE=' + phase); process.exitCode = 1; });
