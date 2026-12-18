import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

// 18.12.2026: maxkampus.com and maxogren.com sign-ups accept the shared privacy and KVKK texts, so their scope names both products.
const read = path => readFile(new URL(`../../${path}`, import.meta.url), 'utf8');
const sql = await read('docs/legal/publish-legal-scope-20261218.sql');
const pages = new Map([...sql.matchAll(/\('([a-z0-9-]+)','([^']*)',replace\(\$legal\$([\s\S]*?)\$legal\$, '__YAYIN_GÜNÜ__', :'publish_day'\),'([0-9a-f]{32})'\)/g)]
  .map(m => [m[1], m[3]]));
const scope = 'Eduİvme, Koçluk, Hızlı Okuma, maxkampüs (kurs ve özel ders yönetimi) ve maxöğren hizmetlerinin';

test('privacy and kvkk name every product that asks for them at sign-up', async () => {
  assert.deepEqual([...pages.keys()], ['privacy', 'kvkk']);
  assert.ok(pages.get('privacy').includes(`Bu politika ${scope}`));
  assert.ok(pages.get('kvkk').includes(`Kapsam: ${scope}`));
  const policy = await read('services/identity-service/Identity.Application/LegalPages/RegistrationLegalConsentPolicy.cs');
  assert.match(policy, /PlatformProduct\.CourseManagement => \[\.\. SharedRequiredSlugs/);
  assert.match(policy, /PlatformProduct\.Learning => \[\.\. SharedRequiredSlugs/);
});

test('only the scope sentence changes and each page is guarded by its live text', () => {
  for (const content of pages.values()) {
    assert.match(content, /^__YAYIN_GÜNÜ__ — /);
    assert.match(content, /Sitelerin herkese açık tanıtım, giriş, kayıt ve yasal metin sayfalarında/);
  }
  assert.match(sql, /WHERE c\.slug=p\."Slug" AND md5\(substr\(p\."Content", strpos\(p\."Content", E'\\n'\)\+1\)\)=c\.previous_md5;/);
});
