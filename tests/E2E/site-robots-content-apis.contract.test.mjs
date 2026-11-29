import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';

/**
 * 29.11.2026: eduivme.com, maxkoc.com and maxkampus.com draw their public pages in the browser from read-only API
 * addresses. With all of /api closed Googlebot saw them empty ("not published", noindex) and Search Console refused to
 * index them. robots.txt opens only those addresses; sign-in, forms, admin and everything else under /api stay closed.
 */
const read = (path) => readFileSync(new URL(`../../${path}`, import.meta.url), 'utf8');

// Google: the longest matching rule wins; on a tie Allow wins. "*" is a wildcard, a trailing "$" anchors the end.
function allows(lines, url) {
  let best = { length: -1, allow: true };
  for (const raw of lines) {
    const match = raw.replace(/#.*/, '').trim().match(/^(Allow|Disallow)\s*:\s*(\S*)$/i);
    if (!match || !match[2]) continue;
    const pattern = match[2];
    const anchored = pattern.endsWith('$');
    const body = anchored ? pattern.slice(0, -1) : pattern;
    const regex = new RegExp('^' + body.split('*').map((part) => part.replace(/[.+?^${}()|[\]\\]/g, '\\$&')).join('.*') + (anchored ? '$' : ''));
    if (!regex.test(url)) continue;
    const allow = match[1].toLowerCase() === 'allow';
    if (pattern.length > best.length || (pattern.length === best.length && allow)) best = { length: pattern.length, allow };
  }
  return best.allow;
}

/** The Allow lines a list constant in server-site.ts produces. */
function serverList(name) {
  const source = read('clients/admin-panel/src/server-site.ts');
  const block = source.match(new RegExp(`export const ${name}: readonly string\\[\\] = \\[([\\s\\S]*?)\\];`));
  assert.ok(block, `${name} must be defined in server-site.ts`);
  return [...block[1].matchAll(/'([^']+)'/g)].map((item) => `Allow: ${item[1]}`);
}

const COMMON_BLOCKED = [
  '/api/auth/login', '/api/auth/refresh-token', '/api/users/me', '/api/site-admin/contact-details', '/api/site-admin/entries',
  '/api/platform/admin/legal-pages/privacy', '/api/platform/legal-pages/coaching-terms', '/api/billing/v1/me', '/api/billing/v1/subscriptions'
];

test('eduivme.com: home, product pages, legal texts and contact details are readable; the rest of /api is not', () => {
  const lines = ['Disallow: /api', ...serverList('EDUIVME_CONTENT_APIS')];
  for (const url of ['/api/site/home', '/api/site/pages/hangi-urun-kime-uygun', '/api/platform/legal-pages/privacy', '/api/platform/legal-pages/kvkk',
    '/api/site/sites/eduivme/contact-details'])
    assert.equal(allows(lines, url), true, `${url} must be readable`);
  for (const url of [...COMMON_BLOCKED, '/api/site/sites/eduivme/contact', '/api/site/sites/eduivme/newsletter', '/api/site/sites/maxkampus/home'])
    assert.equal(allows(lines, url), false, `${url} must stay closed`);
});

test('maxkoc.com: Koçluk content, plans, legal texts and contact details are readable; the rest of /api is not', () => {
  const lines = ['Disallow: /api', ...serverList('COACHING_CONTENT_APIS')];
  for (const url of ['/api/coaching/cms/blocks?group=HomeFaq', '/api/coaching/cms/navigation?menu=Main', '/api/coaching/cms/pages/kurumlar',
    '/api/coaching/cms/blog?pageSize=3', '/api/coaching/cms/blog/lgs-ye-nasil-calisilir', '/api/billing/v1/catalog/coaching',
    '/api/site/sites/maxkoc/contact-details', '/api/platform/legal-pages/privacy'])
    assert.equal(allows(lines, url), true, `${url} must be readable`);
  for (const url of [...COMMON_BLOCKED, '/api/coaching-admin/cms', '/api/coaching/students/me', '/api/site/sites/maxkoc/contact',
    '/api/billing/v1/catalog/course-management'])
    assert.equal(allows(lines, url), false, `${url} must stay closed`);
});

test('maxkampus.com: home, pages, blog, plans, legal texts and contact details are readable; the rest of /api is not', () => {
  const lines = read('clients/admin-panel/projects/maxkampus/public/robots.txt').split(/\r?\n/);
  assert.ok(lines.includes('Disallow: /api/'), 'the generic API block must stay in place');
  for (const url of ['/api/site/sites/maxkampus/home', '/api/site/sites/maxkampus/pages/fiyatlar', '/api/site/sites/maxkampus/posts?take=12',
    '/api/site/sites/maxkampus/posts/yoklama-takibi-ve-devamsizlik', '/api/site/sites/maxkampus/contact-details',
    '/api/billing/v1/catalog/course-management', '/api/platform/legal-pages/course-management-terms', '/api/platform/legal-pages/cookies'])
    assert.equal(allows(lines, url), true, `${url} must be readable`);
  for (const url of [...COMMON_BLOCKED, '/api/auth/course-management/login', '/api/site/sites/maxkampus/contact', '/api/site/sites/maxkampus/notices',
    '/api/course-management/public/teacher-invitations/x', '/api/billing/v1/catalog/coaching'])
    assert.equal(allows(lines, url), false, `${url} must stay closed`);
});
