import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { readFile } from 'node:fs/promises';
import { extname, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from '@playwright/test';

// ADR-002 F1/F4 (09.12.2026): the production build of the panel in a real browser with isolated API fixtures. Covers what
// unit tests cannot: Ketcher (React, Indigo in WebAssembly, its styles under /vendor/ketcher) loads from the built bundle
// and gives back SMILES, and an HTML5 activity runs in the preview frame without access to the panel.
const root = fileURLToPath(new URL('../../', import.meta.url));
const dist = resolve(root, 'clients/admin-panel/dist/admin-panel/browser');
const admin = '5b8f1a2c-3d4e-4f60-8a9b-0c1d2e3f4a5b';
const types = { '.html': 'text/html', '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.png': 'image/png',
  '.woff2': 'font/woff2', '.woff': 'font/woff', '.ttf': 'font/ttf', '.ico': 'image/x-icon', '.json': 'application/json', '.wasm': 'application/wasm' };
const activityPage = `<!doctype html><html lang="tr"><body><p id="ran">bekliyor</p><script>
  document.getElementById('ran').textContent = 'Etkinlik çalıştı';
  let reach = 'panele erişebiliyor';
  try { void parent.document.title; } catch { reach = 'panele erişemiyor'; }
  let cookie = 'çerez okunabiliyor';
  try { void document.cookie; } catch { cookie = 'çerez okunamıyor'; }
  document.body.insertAdjacentHTML('beforeend', '<p id="reach">' + reach + '</p><p id="cookie">' + cookie + '</p>');
</script></body></html>`;

function token() {
  const encode = value => Buffer.from(JSON.stringify(value)).toString('base64url');
  return `${encode({ alg: 'HS256' })}.${encode({ sub: admin, role: ['SystemAdmin'], permission: ['Permissions.Content.Author', 'Permissions.Content.Review'],
    given_name: 'Deniz', family_name: 'Yazar', email: 'yazar@example.test', amr: ['pwd', 'mfa'], exp: Math.floor(Date.now() / 1000) + 900 })}.fixture`;
}

const version = { versionNo: 1, schemaVersion: 1, status: 'Draft', contentHash: 'h', createdBy: admin, createdAt: '2026-12-09T10:00:00Z', updatedAt: null,
  publishedAt: null, publishedBy: null, lastEditedBy: null, submittedBy: null, submittedAt: null, reviewedBy: null, reviewedAt: null, reviewNote: null };
const item = (id, type, title, body) => ({ id, libraryId: 'lib', type, title, sourceKind: 'Original', sourceUrl: null, license: 'eduivme', createdBy: admin,
  createdAt: version.createdAt, updatedAt: null, revision: 1, publishedVersionNo: null, isRetired: false, versions: [version],
  working: { contentItemId: id, version, body }, reviewIssues: [],
  classification: { classification: { lessonId: null, unitId: null, topicId: null, primaryOutcomeId: null, secondaryOutcomeIds: [], grade: null, difficulty: null,
    bloom: null, examCodes: [], tags: [] }, lesson: null, unit: null, topic: null, outcomes: [], curriculumUnavailable: false } });
const items = {
  q1: item('q1', 'Question', 'Etanol', { stem: { type: 'doc', content: [{ type: 'paragraph', content: [{ type: 'text', text: 'Etanolü çizin.' }] }] },
    parts: [{ id: 'p1', points: 1, interaction: { type: 'molecule', answer: 'CCO', check: 'sameStructure' } }] }),
  a1: item('a1', 'Html5Activity', 'Kesir etkinliği', { assetId: 'as1', aspectRatio: '16:9', description: { type: 'doc', content: [] } })
};

async function withPanel(action) {
  let sandboxBase = '';
  const server = createServer(async (request, response) => {
    const url = new URL(request.url, 'http://127.0.0.1');
    if (url.pathname.startsWith('/sandbox/')) {
      assert.equal(url.searchParams.get('t'), 'signed', 'The frame opens the signed address the API gave.');
      response.writeHead(200, { 'content-type': 'text/html; charset=utf-8' }); response.end(activityPage); return;
    }
    const path = resolve(dist, '.' + decodeURIComponent(url.pathname));
    if (path !== dist && !path.startsWith(dist + sep)) { response.writeHead(403).end(); return; }
    const file = extname(path) ? path : resolve(dist, 'index.csr.html');
    try { const data = await readFile(file); response.writeHead(200, { 'content-type': types[extname(file)] ?? 'application/octet-stream' }); response.end(data); }
    catch { response.writeHead(404).end(); }
  });
  await new Promise(done => server.listen(0, '127.0.0.1', done));
  const port = server.address().port;
  // The sandbox runs on another origin in production; "localhost" is another origin than "127.0.0.1".
  sandboxBase = `http://localhost:${port}`;
  let browser;
  try {
    browser = await chromium.launch({ headless: true, ...(process.env.CONTENT_SMOKE_CHROMIUM_EXECUTABLE_PATH ? { executablePath: process.env.CONTENT_SMOKE_CHROMIUM_EXECUTABLE_PATH } : {}) });
    const page = await browser.newPage({ viewport: { width: 1366, height: 900 }, locale: 'tr-TR', timezoneId: 'Europe/Istanbul' });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    const consoleErrors = [];
    page.on('console', message => { if (message.type() === 'error') consoleErrors.push(message.text().slice(0, 500)); });
    page.on('requestfailed', request => consoleErrors.push(`failed ${request.url().slice(0, 200)}`));
    page.on('response', response => { if (response.status() >= 400) consoleErrors.push(`${response.status()} ${new URL(response.url()).pathname}`); });
    page.setDefaultTimeout(20000);
    const calls = [];
    await page.route('**/api/**', route => {
      const request = route.request(); const path = new URL(request.url()).pathname; const method = request.method();
      calls.push(`${method} ${path}`);
      const json = body => route.fulfill({ json: body });
      if (path === '/api/auth/refresh-token') return json({ accessToken: token(), tokenType: 'Bearer', expiresInMinutes: 15 });
      const content = path.match(/^\/api\/content\/v1(\/.*)$/)?.[1];
      if (content === '/me') return json({ canAuthor: true, canReview: true, canPublish: false, canManageLibraries: false, allowSelfApproval: false });
      if (content === '/libraries') return json([{ id: 'lib', code: 'ortak', name: 'Ortak', ownerType: 'Platform', isActive: true }]);
      const id = content?.match(/^\/items\/([a-z0-9]+)$/)?.[1];
      if (id && items[id] && method === 'GET') return json(items[id]);
      if (content?.match(/^\/items\/[a-z0-9]+\/statistics$/)) return json([]);
      if (content === '/assets/as1/package') return json({ assetId: 'as1', kind: 'Html5', entryFile: 'index.html', fileCount: 3, totalBytes: 2048, mainLibrary: null, title: 'Kesirler' });
      if (content === '/assets/as1/sandbox-url' && method === 'POST')
        return json({ url: `${sandboxBase}/sandbox/as1/index.html?t=signed`, expiresAt: new Date(Date.now() + 600000).toISOString(), kind: 'Html5' });
      if (content?.startsWith('/curriculum/')) return json([]);
      if (content === '/ai/status') return json({ enabled: false });
      if (path.includes('/notifications')) return json(path.endsWith('/unread-count') ? { count: 0 } : { items: [], totalCount: 0, pageNumber: 1, pageSize: 20 });
      return json({ success: true, data: null });
    });
    page.__consoleErrors = consoleErrors;
    await action(page, `http://127.0.0.1:${port}`, calls);
    assert.deepEqual(errors, []);
  } finally { await browser?.close(); await new Promise(done => server.close(done)); }
}

test('Ketcher opens from the production build, draws the stored answer and gives back SMILES', { timeout: 120000 }, async () => {
  await withPanel(async (page, base) => {
    await page.goto(`${base}/dashboard/icerik/q1`);
    const smiles = page.locator('app-molecule-input input[maxlength="5000"]');
    await smiles.waitFor();
    assert.equal(await smiles.inputValue(), 'CCO');
    await page.getByRole('img', { name: 'Molekül yapısı: CCO' }).waitFor();

    await page.locator('button', { hasText: 'Çizerek yaz (Ketcher)' }).click();
    await page.waitForFunction(() => !!globalThis.ketcher, null, { timeout: Number(process.env.KETCHER_WAIT ?? 90000) })
      .catch(async error => { throw new Error(`${error.message}\n${await page.locator('app-ketcher-editor').innerText().catch(() => '')}\n${page.__consoleErrors?.join('\n')}`); });
    await page.locator('app-ketcher-editor [role=status]').waitFor({ state: 'detached', timeout: 30000 })
      .catch(error => { throw new Error(`${error.message}\n${page.__consoleErrors?.join('\n')}`); });
    assert.equal(await page.getByText('Çizim düzenleyicisi açılamadı').count(), 0);
    assert.equal(await page.locator('#ketcher-styles').getAttribute('href').then(href => new URL(href).pathname), '/vendor/ketcher/index.css');
    // Indigo (WebAssembly) answers: the stored answer is on the canvas and comes back as SMILES.
    assert.equal(await page.evaluate(() => globalThis.ketcher.getSmiles()), 'CCO');

    // A drawing change reaches the form: the answer field follows the canvas.
    await page.evaluate(() => globalThis.ketcher.setMolecule('c1ccccc1'));
    await page.waitForFunction(() => /^(c1ccccc1|C1=CC=CC=C1)$/.test(document.querySelector('app-molecule-input input[maxlength="5000"]')?.value ?? ''), null, { timeout: 30000 })
      .catch(async error => { throw new Error(`${error.message}; field: ${await page.locator('app-molecule-input input[maxlength="5000"]').inputValue()}; canvas: ${await page.evaluate(() => globalThis.ketcher.getSmiles())}`); });
    assert.equal(await page.locator('button', { hasText: 'Çizim düzenleyicisini kapat' }).count(), 1);
  });
});

test('an HTML5 activity runs in the preview frame without access to the panel', { timeout: 60000 }, async () => {
  await withPanel(async (page, base, calls) => {
    await page.goto(`${base}/dashboard/icerik/a1`);
    await page.getByText('Kesirler · 3 dosya · 2 KB').waitFor();
    await page.locator('button', { hasText: /^Önizle$/ }).click();
    const frameElement = page.locator('iframe[title="Etkinlik önizlemesi"]');
    await frameElement.waitFor();
    assert.equal(await frameElement.getAttribute('sandbox'), 'allow-scripts allow-popups allow-forms allow-modals');
    assert.equal(await frameElement.getAttribute('referrerpolicy'), 'no-referrer');
    const frame = page.frameLocator('iframe[title="Etkinlik önizlemesi"]');
    await frame.getByText('Etkinlik çalıştı').waitFor();
    assert.equal(await frame.locator('#reach').textContent(), 'panele erişemiyor');
    assert.equal(await frame.locator('#cookie').textContent(), 'çerez okunamıyor');
    assert.ok(calls.includes('POST /api/content/v1/assets/as1/sandbox-url'));
  });
});
