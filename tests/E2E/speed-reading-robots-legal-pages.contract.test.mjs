import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';

const read = (path) => readFileSync(new URL(`../../${path}`, import.meta.url), 'utf8');

const robots = read('clients/speed-reading/public/robots.txt');

// The four dedicated legal pages and the exact public API path each one reads.
const LEGAL_PAGES = [
  { component: 'cookies/cookies.component.ts', slug: 'cookies' },
  { component: 'privacy/privacy.component.ts', slug: 'privacy' },
  { component: 'kvkk/kvkk.component.ts', slug: 'kvkk' },
  { component: 'terms/terms.component.ts', slug: 'speed-reading-terms' },
];
// Shared legal documents shown at /legal/<slug> by the generic legal page and listed in the sitemap. Without
// these the page is noindex for Googlebot (07.12.2026: /legal/speed-reading-newsletter-consent).
const SITEMAP_LEGAL_SLUGS = ['speed-reading-newsletter-consent'];
const ALLOWED_API_PATHS = [...LEGAL_PAGES.map(({ slug }) => slug), ...SITEMAP_LEGAL_SLUGS]
  .map((slug) => `/api/platform/legal-pages/${slug}`);
// Read-only content endpoints the public pages (home, navigation, CMS pages such as
// /help, blog, pricing) load; without them crawlers see these pages empty (27.11.2026).
const CONTENT_ALLOW_PREFIXES = [
  '/api/speed-reading/cms/landing',
  '/api/speed-reading/cms/navigation',
  '/api/speed-reading/cms/pages/',
  '/api/speed-reading/cms/blog',
  '/api/speed-reading/subscription-plans',
  '/api/site/sites/masterhizliokuma/contact-details$',
];
const CONTENT_URLS = [
  '/api/site/sites/masterhizliokuma/contact-details',
  '/api/speed-reading/cms/landing?group=home&language=tr',
  '/api/speed-reading/cms/navigation?menu=header',
  '/api/speed-reading/cms/pages/help',
  '/api/speed-reading/cms/blog?page=1',
  '/api/speed-reading/cms/blog/hizli-okuma-nedir-nasil-ogrenilir',
  '/api/speed-reading/subscription-plans',
];
const EXPECTED_ALLOW_LINES = [
  ...ALLOWED_API_PATHS.map((path) => `Allow: ${path}$`),
  ...CONTENT_ALLOW_PREFIXES.map((path) => `Allow: ${path}`),
];

// Groups as Google reads them: consecutive user-agent lines share the rules below them.
function parseGroups(text) {
  const groups = [];
  let current = null;
  for (const raw of text.split(/\r?\n/)) {
    const line = raw.replace(/#.*/, '').trim();
    const match = line.match(/^([A-Za-z-]+)\s*:\s*(.*)$/);
    if (!match) continue;
    const field = match[1].toLowerCase();
    const value = match[2].trim();
    if (field === 'user-agent') {
      if (!current || current.rules.length) {
        current = { agents: [], rules: [] };
        groups.push(current);
      }
      current.agents.push(value.toLowerCase());
    } else if ((field === 'allow' || field === 'disallow') && current) {
      current.rules.push({ allow: field === 'allow', pattern: value, line: `${field === 'allow' ? 'Allow' : 'Disallow'}: ${value}` });
    }
  }
  return groups;
}

// Googlebot obeys only the most specific matching group(s); `*` applies only when
// no group names Googlebot. All groups naming the same agent are merged.
function rulesFor(groups, agent) {
  const named = groups.filter((group) => group.agents.some((name) => name !== '*' && agent.toLowerCase().startsWith(name)));
  const chosen = named.length ? named : groups.filter((group) => group.agents.includes('*'));
  return chosen.flatMap((group) => group.rules);
}

// Longest matching rule wins; on a tie Allow wins. `*` is a wildcard, a trailing `$` anchors the end.
function allows(rules, url) {
  let best = { length: -1, allow: true };
  for (const rule of rules) {
    if (!rule.pattern) continue;
    const anchored = rule.pattern.endsWith('$');
    const body = anchored ? rule.pattern.slice(0, -1) : rule.pattern;
    const regex = new RegExp(
      '^' + body.split('*').map((part) => part.replace(/[.+?^${}()|[\]\\]/g, '\\$&')).join('.*') + (anchored ? '$' : ''),
    );
    if (!regex.test(url)) continue;
    if (rule.pattern.length > best.length || (rule.pattern.length === best.length && rule.allow)) {
      best = { length: rule.pattern.length, allow: rule.allow };
    }
  }
  return best.allow;
}

const STILL_BLOCKED = [
  '/api/',
  '/api/platform/legal-pages',
  '/api/platform/legal-pages/',
  '/api/platform/legal-pages/accessibility-policy',
  '/api/platform/legal-pages/coaching-terms',
  '/api/platform/admin/legal-pages',
  '/api/platform/admin/legal-pages/cookies',
  '/api/platform/admin/legal-pages/privacy',
  '/api/auth/login',
  '/api/users/me',
  '/api/speed-reading/cms/pages',
  '/api/speed-reading/cms/recaptcha',
  '/api/speed-reading/cms/newsletter/subscribe',
  '/api/speed-reading/cms/contact',
  '/api/speed-reading/admin/cms/pages/help',
  '/api/speed-reading/sessions',
  '/api/billing/v1/subscriptions',
  '/api/site/sites/masterhizliokuma/contact',
  '/api/site/sites/masterhizliokuma/newsletter',
  '/api/site/sites/masterhizliokuma/contact-details/extra',
  ...ALLOWED_API_PATHS.flatMap((path) => [`${path}-extra`, `${path}/extra`, `${path}?v=1`, `${path}.json`]),
];

function assertCrawlPolicy(text) {
  const groups = parseGroups(text);
  for (const agent of ['Googlebot', 'Googlebot-Image', '*']) {
    const rules = rulesFor(groups, agent);
    assert.ok(rules.some((rule) => rule.line === 'Disallow: /api/'), `${agent}: the generic API block must stay in place`);
    for (const path of ALLOWED_API_PATHS) {
      assert.equal(allows(rules, path), true, `${agent} must be allowed to fetch ${path}`);
    }
    for (const path of CONTENT_URLS) {
      assert.equal(allows(rules, path), true, `${agent} must be allowed to fetch ${path}`);
    }
    for (const page of ['/legal/cookies', '/legal/privacy', '/legal/kvkk', '/legal/terms']) {
      assert.equal(allows(rules, page), true, `${agent} must be allowed to fetch ${page}`);
    }
    for (const blocked of STILL_BLOCKED) {
      assert.equal(allows(rules, blocked), false, `${agent}: ${blocked} must stay disallowed`);
    }
  }
  for (const group of groups) {
    const apiAllows = group.rules.filter((rule) => rule.allow && rule.pattern.startsWith('/api')).map((rule) => rule.line);
    assert.deepEqual(apiAllows.slice().sort(), EXPECTED_ALLOW_LINES.slice().sort(), `group ${group.agents.join(', ')} must allow only the legal policy and public content paths under /api/`);
  }
}

test('each dedicated legal page reads its text from its exact shared legal-pages endpoint', () => {
  const service = read('clients/speed-reading/src/app/core/services/platform-legal-pages.service.ts');
  const environment = read('clients/speed-reading/src/environments/environment.prod.ts');

  assert.match(environment, /apiUrl:\s*'\/api'/);
  assert.match(service, /\$\{environment\.apiUrl\}\/platform\/legal-pages/);
  for (const { component, slug } of LEGAL_PAGES) {
    const source = read(`clients/speed-reading/src/app/features/legal/${component}`);
    assert.match(source, new RegExp(`getPage\\('${slug}'\\)`), `${component} must read the ${slug} slug`);
  }
});

test('robots.txt lets Googlebot fetch only the public legal policy and content API paths', () => {
  assertCrawlPolicy(robots);
});

test('the robots check fails when a Googlebot group drops the legal Allow lines', () => {
  const withBareGooglebotGroup = `${robots}\nUser-agent: Googlebot\nDisallow: /api/\n`;
  assert.throws(() => assertCrawlPolicy(withBareGooglebotGroup), /must be allowed to fetch|must allow only/);

  const withWideAllow = robots.replace('Disallow: /api/', 'Disallow: /api/\nAllow: /api/platform/');
  assert.throws(() => assertCrawlPolicy(withWideAllow), /must stay disallowed|must allow only/);
});

test('every /legal/<slug> page in the sitemap can load its text through robots.txt (07.12.2026)', () => {
  const sitemap = read('services/speed-reading-service/SpeedReading.API/Controllers/SitemapController.cs');
  const paths = [...sitemap.matchAll(/"\/legal\/([a-z0-9-]+)"/g)].map((match) => match[1]);
  assert.ok(paths.includes('speed-reading-newsletter-consent'));
  const apiSlug = (slug) => (slug === 'terms' ? 'speed-reading-terms' : slug);
  const rules = rulesFor(parseGroups(robots), 'Googlebot');
  for (const slug of paths) {
    assert.equal(allows(rules, `/api/platform/legal-pages/${apiSlug(slug)}`), true, `/legal/${slug} is in the sitemap; its API must be crawlable`);
  }
});
