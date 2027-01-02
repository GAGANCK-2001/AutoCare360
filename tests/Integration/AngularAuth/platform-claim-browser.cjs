// Built Angular UI with synthetic HTTP responses; no SQL or real provider.
const http = require('node:http'); const fs = require('node:fs'); const path = require('node:path');
const assert = require('node:assert/strict'); const { chromium } = require('../../../src/AutoCare360.Web/node_modules/playwright');
let phase = 'setup';
async function main() {
  const root = path.resolve(__dirname, '../../../artifacts/platform-workspace-build/browser');
  const garage = '11111111-1111-4111-8111-111111111111'; let selected = false; let claim = null; let revision = 'revision-1'; let version = 0; const actions = [];
  const server = http.createServer((req, res) => { const file = req.url === '/platform' ? 'index.html' : req.url.slice(1); if (!/^[A-Za-z0-9_.-]+$/.test(file) || !fs.existsSync(path.join(root, file))) { res.writeHead(404).end(); return; } res.setHeader('Content-Type', file.endsWith('.html') ? 'text/html' : file.endsWith('.js') ? 'text/javascript' : 'text/css'); fs.createReadStream(path.join(root, file)).pipe(res); });
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve)); let browser;
  try {
    browser = await chromium.launch({ headless: true, channel: 'chrome' }); const page = await browser.newPage(); const errors = [];
    await page.route('**/api/**', async route => { try {
      const req = route.request(); const url = new URL(req.url()); const p = url.pathname; const json = body => route.fulfill({ json: body });
      if (p.endsWith('/auth/platform/session')) return json({ authenticated: true });
      if (p.endsWith('/auth/platform/csrf')) return route.fulfill({ json: {}, headers: { 'Set-Cookie': 'XSRF-TOKEN=synthetic; Path=/; SameSite=Strict' } });
      if (p === '/api/v1/platform/garages') return json({ items: [{ id: garage, code: 'N', name: 'Synthetic North', isActive: true }], pageNumber: 1, pageSize: 20, totalCount: 1 });
      if (p.endsWith('/workspace/garage/' + garage)) { selected = true; return json({}); }
      if (p.endsWith('/workspace/garage')) return json({ garageId: garage });
      assert(selected); assert.equal(req.headers()['x-platform-garage'], garage);
      if (req.method() === 'GET') {
        if (p.endsWith('/workspace/customers')) return json({ items: [], pageNumber: 1, pageSize: 10, totalCount: 0 });
        if (p.endsWith('/claims/eligible-orders')) return json([{ repairOrderId: 'order-1', orderNumber: 'RO-1', revisionId: revision, amount: 100, currency: 'USD' }]);
        if (p.endsWith('/approved-revision')) return json({ revisionId: revision });
        if (p.endsWith('/claims/claim-1')) return json(claim);
        if (p.endsWith('/workspace/claims')) return json({ items: claim ? [claim] : [], pageNumber: 1, pageSize: 10, totalCount: claim ? 1 : 0 });
      }
      assert.equal(req.headers()['x-xsrf-token'], 'synthetic'); const body = req.postDataJSON();
      if (p.endsWith('/repair-orders/order-1/claims')) {
        assert(req.headers()['idempotency-key']); assert.equal(body.revisionId, revision);
        claim = { ...body, id: 'claim-1', claimNumber: 'CL-1', status: 'Draft', submissions: [], decisions: [], history: [] }; actions.push('create');
      } else {
        assert.equal(body.version, claim.version);
        const action = p.split('/').pop(); actions.push(action);
        if (action === 'draft') Object.assign(claim, body.intake);
        if (action === 'submit' || action === 'submissions') {
          assert.equal(body.consent.recipient, claim.insurer); assert.equal(body.consent.revisionId, revision); assert.equal(body.consent.scope, 'Estimate');
          if (action === 'submissions') assert(req.headers()['idempotency-key']);
          claim.status = 'Submitted'; claim.submissions.push({ id: 'submission-' + version, sequence: claim.submissions.length + 1, amount: 100, currency: 'USD' });
        }
        if (action === 'review') claim.status = 'UnderReview';
        if (action === 'decisions') { assert(claim.submissions.some(s => s.id === body.submissionId)); claim.status = body.outcome; }
        if (action === 'close') { assert(body.reason); claim.status = 'Closed'; }
      }
      claim.version = 'v' + (++version); return json(claim);
    } catch { errors.push('contract'); return route.fulfill({ status: 500, json: {} }); } });
    phase = 'select'; await page.goto(`http://127.0.0.1:${server.address().port}/platform`); await page.getByRole('button', { name: 'Select', exact: true }).click(); await page.getByRole('button', { name: 'Claims', exact: true }).click();
    phase = 'create'; await page.getByRole('button', { name: 'Create claim', exact: true }).click(); await page.getByLabel('Approved repair order').selectOption('order-1'); await page.getByLabel('Incident summary').fill('Synthetic incident'); await page.getByLabel('Incident date', { exact: true }).fill('2026-01-01'); await page.getByLabel('Insurer reference').fill('INSURER'); await page.getByRole('button', { name: 'Confirm', exact: true }).click();
    phase = 'draft'; await page.getByRole('button', { name: 'Edit claim draft' }).click(); await page.getByLabel('Incident summary').fill('Updated incident'); await page.getByRole('button', { name: 'Confirm', exact: true }).click();
    for (const action of ['Submit claim', 'Amend submission']) {
      phase = action; if (action === 'Amend submission') revision = 'revision-2';
      await page.getByRole('button', { name: action, exact: true }).click(); await page.getByLabel('Confirm verified consent for this recipient and revision').check(); await page.getByLabel('Consent reference').fill('CONSENT'); await page.getByLabel('Verified at (local time)').fill('2026-12-01T12:00'); await Promise.all([page.waitForResponse(r => r.request().method() === 'POST' && r.url().endsWith(action === 'Submit claim' ? '/submit' : '/submissions')), page.getByRole('button', { name: 'Confirm', exact: true }).click()]); await page.getByRole('cell', { name: 'Submitted', exact: true }).waitFor();
    }
    phase = 'review'; await page.getByRole('button', { name: 'Review claim', exact: true }).click(); await page.getByRole('button', { name: 'Confirm', exact: true }).click();
    phase = 'decision'; await page.getByRole('button', { name: 'Record decision' }).click(); await page.locator('select[name="submission"]').selectOption(claim.submissions.at(-1).id); await page.getByLabel('Decision evidence reference').fill('DECISION'); await page.getByRole('button', { name: 'Confirm', exact: true }).click();
    phase = 'close'; await page.getByRole('button', { name: 'Close claim', exact: true }).click(); await page.getByLabel('Reason', { exact: true }).fill('Synthetic closure'); await page.getByRole('button', { name: 'Confirm', exact: true }).click(); await page.getByRole('cell', { name: 'Closed', exact: true }).waitFor();
    assert.deepEqual(errors, []); assert.deepEqual(actions, ['create', 'draft', 'submit', 'submissions', 'review', 'decisions', 'close']); console.log('SYNTHETIC_PLATFORM_CLAIM_BROWSER=PASS');
  } finally { console.log('CLAIM_MOCK_STATE=' + JSON.stringify({ status: claim?.status, actions })); await browser?.close(); await new Promise(resolve => server.close(resolve)); }
}
main().catch(() => { console.error('SYNTHETIC_PLATFORM_CLAIM_BROWSER=FAIL; PHASE=' + phase); process.exitCode = 1; });
