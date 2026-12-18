// GA4 on the public sites (18.12.2026): one property per brand, loaded after consent; the web apps, their CSP headers and
// images must agree, or analytics silently never loads.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

const read = path => readFileSync(new URL(`../../../${path}`, import.meta.url), 'utf8');

const SITES = {
  'eduivme.com': 'G-3VSEE4BD1S',
  'maxkoc.com': 'G-N2WRLCDZ57',
  'masterhizliokuma.com': 'G-DJ9PNDMXL5',
  'maxkampus.com': 'G-TJX4H9G45Z',
  'maxogren.com': 'G-TLTG3C396R',
  'onalsitetakip.com': 'G-GTJQE69B97'
};

test('every public site has its own GA4 id in the shared map', () => {
  const shared = read('clients/shared/analytics/site-analytics.ts');
  for (const [host, id] of Object.entries(SITES)) assert.match(shared, new RegExp(`'${host.replace(/\./g, '\\.')}': '${id}'`), host);
  // Ads storage stays denied and the app sends page views itself (stream setting "history page changes" is off).
  assert.match(shared, /ad_storage: 'denied'/);
  assert.match(shared, /send_page_view: false/);
});

test('the static sites allow Google Analytics in their CSP', () => {
  for (const file of ['clients/speed-reading/nginx-security-headers.conf', 'clients/site-management/deploy/nginx-security-headers.conf',
    'clients/admin-panel/projects/maxkampus/nginx-security-headers.conf', 'clients/admin-panel/projects/maxogren/nginx-security-headers.conf']) {
    const csp = read(file);
    assert.match(csp, /script-src [^;]*https:\/\/\*\.googletagmanager\.com/, `${file} script-src`);
    assert.match(csp, /connect-src [^;]*https:\/\/\*\.google-analytics\.com[^;]*https:\/\/\*\.analytics\.google\.com/, `${file} connect-src`);
    assert.match(csp, /img-src [^;]*(?:https:(?:;| )|https:\/\/\*\.google-analytics\.com)/, `${file} img-src`);
  }
});

test('each web app shows the consent banner and the images carry the shared code', () => {
  assert.match(read('clients/admin-panel/src/app/app.html'), /<app-cookie-consent \/>/);
  assert.match(read('clients/admin-panel/projects/maxkampus/src/app/app.component.ts'), /<app-cookie-consent \/>/);
  assert.match(read('clients/admin-panel/projects/maxogren/src/app/app.component.ts'), /<app-cookie-consent \/>/);
  assert.match(read('clients/speed-reading/src/app/app.html'), /<app-cookie-consent \/>/);
  assert.match(read('clients/site-management/src/app/app.component.ts'), /<app-cookie-consent \/>/);
  assert.match(read('clients/admin-panel/src/server.ts'), /measurementIdForHost\(/);
  for (const dockerfile of ['clients/admin-panel/Dockerfile', 'clients/admin-panel/Dockerfile.maxkampus', 'clients/admin-panel/Dockerfile.maxogren',
    'clients/speed-reading/Dockerfile', 'clients/site-management/Dockerfile'])
    assert.match(read(dockerfile), /COPY shared\/ \/workspace\/clients\/shared\//, dockerfile);
});

test("Site Takip's cookie policy names the analytics it really uses", () => {
  const cookies = JSON.parse(read('clients/site-management/src/app/core/public-content.defaults.json'))['legal.cerez'];
  const text = cookies.sections.flatMap(section => section.paragraphs).join('\n');
  assert.doesNotMatch(text, /izleme çerezi kullanılmaz/i);
  assert.match(text, /Google Analytics 4/);
  assert.match(text, /yalnız çerez bandında "Kabul et" seçildiğinde/);
  assert.ok(text.includes('eduivme.cookie-consent.v1'));
});
