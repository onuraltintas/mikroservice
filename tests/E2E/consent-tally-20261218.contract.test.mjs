import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

// 18.12.2026: the first cookie-banner choice goes to an anonymous tally on our own gateway; the Telegram traffic report
// uses it to estimate the visitors who refused analytics. The policies say so, and every public site can reach it.
const read = path => readFile(new URL(`../../${path}`, import.meta.url), 'utf8');
const sentence = 'Çerez bandında yapılan ilk seçim (kabul ya da ret), Google\'a gönderilmeden kendi sunucumuzda kimliksiz bir sayaca eklenir';
const notKept = 'IP adresi, tarayıcı kimliği veya kişiyi tanıtan başka bir bilgi bu sayım için saklanmaz.';

test('the shared cookie policy and Site Takip\'s cookie page describe the tally', async () => {
  const sql = await read('docs/legal/publish-consent-tally-20261218.sql');
  const pages = [...sql.matchAll(/\('([a-z0-9-]+)','([^']*)',replace\(\$legal\$([\s\S]*?)\$legal\$, '__YAYIN_GÜNÜ__', :'publish_day'\),'([0-9a-f]{32})'\)/g)];
  assert.deepEqual(pages.map(m => [m[1], m[2]]), [['cookies', 'Çerez ve tarayıcı depolama politikası']]);
  const content = pages[0][3];
  assert.match(content, /^__YAYIN_GÜNÜ__ — ONAL hizmetleri\n/);
  assert.equal(content.split(sentence).length, 2);
  assert.ok(content.includes(notKept));
  assert.match(content, /eduivme\.utm\.v1 kaydında tutulur\. Çerez bandında yapılan ilk seçim/);
  for (const path of ['clients/site-management/src/app/core/public-content.defaults.json',
    'services/site-management-service/SiteManagement.API/Content/public-content.defaults.json']) {
    const analysis = JSON.parse(await read(path))['legal.cerez'].sections.find(s => s.heading === 'Analiz çerezleri');
    assert.ok(analysis.paragraphs.some(p => p.startsWith(sentence) && p.endsWith(notKept)), path);
  }
});

test('every public site sends the tally to the gateway', async () => {
  const helper = await read('clients/shared/analytics/site-analytics.ts');
  const gateway = await read('services/api-gateway/Consent/ConsentChoices.cs');
  assert.match(helper, /CONSENT_CHOICE_PATH = '\/api\/consent-choice'/);
  assert.match(gateway, /public const string Path = "\/api\/consent-choice";/);
  assert.match(await read('services/api-gateway/Program.cs'), /app\.MapConsentChoices\(\);/);
  for (const file of ['infrastructure/caddy/Caddyfile.production.litespeed', 'infrastructure/caddy/Caddyfile.speed-reading.litespeed'])
    assert.match(await read(file), /@consentChoice \{\s+method POST\s+path \/api\/consent-choice\s+\}\s+handle @consentChoice \{\s+reverse_proxy api-gateway:8080/, file);
  for (const file of ['clients/admin-panel/src/app/core/services/site-analytics.service.ts',
    'clients/site-management/src/app/core/analytics/site-analytics.ts',
    'clients/speed-reading/src/app/core/services/site-analytics.service.ts'])
    assert.match(await read(file), /if \(this\.consent\(\) === null\) reportConsentChoice\(this\.document, choice\);/, file);
});
