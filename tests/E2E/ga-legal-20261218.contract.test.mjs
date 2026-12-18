import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

// 18.12.2026: Google Analytics runs on all six sites, so the shared cookie, privacy and KVKK texts stop saying it is Koçluk-only.
// docs/legal/publish-ga-legal-20261218.sql publishes them; it is run on the server separately.
const read = path => readFile(new URL(`../../${path}`, import.meta.url), 'utf8');
const sql = await read('docs/legal/publish-ga-legal-20261218.sql');
const pages = new Map([...sql.matchAll(/\('([a-z0-9-]+)','([^']*)',replace\(\$legal\$([\s\S]*?)\$legal\$, '__YAYIN_GÜNÜ__', :'publish_day'\),'([0-9a-f]{32})'\)/g)]
  .map(m => [m[1], { title: m[2], content: m[3], previous: m[4] }]));
const shared = await read('clients/shared/analytics/site-analytics.ts');

test('three shared pages are republished, each guarded by its live text', () => {
  assert.deepEqual([...pages.keys()], ['privacy', 'kvkk', 'cookies']);
  for (const page of pages.values()) assert.match(page.content, /^__YAYIN_GÜNÜ__ — /);
  assert.match(sql, /WHERE c\.slug=p\."Slug" AND md5\(substr\(p\."Content", strpos\(p\."Content", E'\\n'\)\+1\)\)=c\.previous_md5;/);
  assert.match(sql, /INSERT INTO identity\."PlatformLegalPageRevisions"/);
});

test('no page still limits Google Analytics to Koçluk pages', () => {
  for (const [slug, page] of pages) {
    assert.doesNotMatch(page.content, /Koçluk tanıtım, giriş, kayıt ve yasal metin sayfalarında/, slug);
    assert.match(page.content, /Google Analytics/, slug);
  }
  for (const slug of ['privacy', 'kvkk'])
    assert.match(pages.get(slug).content, /yalnız onayla çalışır[\s\S]*yurt dışında işlenir ve 14 ay saklanır/, slug);
});

test('the cookie policy covers every measured site and matches the code', async () => {
  const cookies = pages.get('cookies').content;
  for (const site of ['eduivme.com', 'maxkoc.com', 'masterhizliokuma.com', 'maxkampus.com', 'maxogren.eduivme.com']) assert.ok(cookies.includes(site), site);
  const key = shared.match(/export const CONSENT_STORAGE_KEY = '([^']+)'/)[1];
  assert.ok(cookies.includes(`tarayıcıda ${key} kaydında tutulur`));
  assert.match(cookies, /yalnız çerez bandında "Kabul et" seçildiğinde kullanılır, "Reddet" seçildiğinde yüklenmez/);
  assert.match(cookies, /reklam çerezi kullanılmaz/);
  assert.ok(cookies.includes('maxogren.goal'));
  assert.match(await read('clients/admin-panel/projects/maxogren/src/app/goal.ts'), /const PENDING = 'maxogren\.goal';/);
});
