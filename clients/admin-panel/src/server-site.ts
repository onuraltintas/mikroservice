/**
 * Roadmap O11: what the web server adds for search engines and link previews of the public Coaching site.
 * Pure helpers (tested in server-site.spec.ts); server.ts wires them to Express.
 */

import { siteForHost } from '../shared/eduivme-sites';
import { MAXKOC_PATHS, maxkocBlogPost, maxkocPage, modernCoachingPath } from './app/features/coaching-cms/coaching-public-paths';

export interface SitemapEntry { kind: 'Page' | 'Blog' | string; slug: string; lastModified: string }
export interface SocialPreview { title: string; description: string | null; url: string; image: string | null; type: 'website' | 'article' }

const GA_ID_PATTERN = /^G-[A-Z0-9]{4,15}$/;
const SLUG_PATTERN = /^[a-z0-9]+(?:-[a-z0-9]+)*$/;
// Public legal documents both sites link from every footer (27.11.2026: listed in the sitemaps).
const LEGAL_PATHS = ['/legal/privacy', '/legal/kvkk'];
/**
 * CMS pages whose address the site sends elsewhere (27.11.2026): the starter "Sıkça sorulan sorular" page is shown by
 * the dedicated FAQ page. The server answers these with a permanent redirect and the sitemap leaves them out, so search
 * engines see one address per page. Keep in step with the redirectTo routes in app.routes.ts.
 */
export const CMS_PAGE_REDIRECTS: Readonly<Record<string, string>> = { 'sikca-sorulan-sorular': MAXKOC_PATHS.faq };

/**
 * Where a public path permanently moves to, or null (29.11.2026: maxkoç's pages moved from /coaching to the root of
 * maxkoc.com). The query string stays with the caller; this only answers for the path.
 */
export function permanentRedirect(path: string): string | null {
  const page = /^\/([a-z0-9]+(?:-[a-z0-9]+)*)\/?$/.exec(path);
  if (page && CMS_PAGE_REDIRECTS[page[1]]) return CMS_PAGE_REDIRECTS[page[1]];
  return modernCoachingPath(path);
}

/** Addresses of maxkoc.com that are not CMS pages, so a CMS page with one of these slugs is never linked. */
export const MAXKOC_RESERVED = new Set(['sss', 'blog', 'iletisim', 'bulten', 'legal', 'auth', 'dashboard', 'coaching', 'coaching-portal',
  'other-site', 'staff', 'api', 'hubs', 'health', 'brand', 'urunler']);

const STATIC_PATHS = [MAXKOC_PATHS.home, MAXKOC_PATHS.faq, MAXKOC_PATHS.blog, MAXKOC_PATHS.contact, MAXKOC_PATHS.newsletter, ...LEGAL_PATHS];
// Alan adı planı (18.11.2026): the public Coaching pages live on maxkoc.com.
/** Brand decision 18.11.2026: maxkoç is the Koçluk product (students and parents); every other address is eduivme. */
export type SiteBrand = 'maxkoc' | 'eduivme';
export const SITE_BRAND_NAME: Readonly<Record<SiteBrand, string>> = { maxkoc: 'maxkoç', eduivme: 'eduivme' };

export function brandForHost(host: string | undefined): SiteBrand {
  const site = siteForHost((host ?? '').split(':')[0]);
  return site === 'student' || site === 'parent' ? 'maxkoc' : 'eduivme';
}

/** The shell carries the eduivme icons and preview defaults; a maxkoç address gets its own. */
export function applyBrand(html: string, brand: SiteBrand): string {
  if (brand === 'eduivme') return html;
  return html
    .replace(/(href=")\/?brand\/eduivme(\.svg|\.ico|-180\.png)"/g, '$1brand/maxkoc$2"')
    .replace('<meta property="og:image" content="/brand/og-eduivme.png">', '<meta property="og:image" content="/brand/og-maxkoc.png">')
    .replace('<meta property="og:site_name" content="eduivme">', '<meta property="og:site_name" content="maxkoç">')
    .replace('<meta property="og:title" content="eduivme">', '<meta property="og:title" content="maxkoç">')
    .replace('<meta name="theme-color" content="#1C2430">', '<meta name="theme-color" content="#1F4E8C">')
    .replace('<title>eduivme</title>', '<title>maxkoç</title>')
    .replace('</head>', '<link rel="manifest" href="/manifest.webmanifest"><meta name="apple-mobile-web-app-title" content="maxkoç"></head>');
}

/**
 * 17.12.2026: maxkoc.com (students) and veli.maxkoc.com (parents) can be added to a phone's home screen as an app. Each
 * opens on its own panel; every other address has no manifest.
 */
export function webManifest(host: string | undefined): object | null {
  const site = siteForHost((host ?? '').split(':')[0]);
  if (site !== 'student' && site !== 'parent') return null;
  const parent = site === 'parent';
  return {
    id: '/', name: parent ? 'maxkoç veli' : 'maxkoç', short_name: parent ? 'maxkoç veli' : 'maxkoç',
    description: parent ? 'Çocuğunun çalışma planını, ödevlerini ve mesajlarını takip et.' : 'Çalışma planın, ödevlerin, denemelerin ve mesajların tek yerde.',
    lang: 'tr', dir: 'ltr', start_url: parent ? '/coaching-portal/parent' : '/coaching-portal', scope: '/', display: 'standalone',
    background_color: '#EDF2F8', theme_color: '#1F4E8C',
    icons: [192, 512].flatMap(size => ['any', 'maskable'].map(purpose =>
      ({ src: `/brand/maxkoc-${size}.png`, sizes: `${size}x${size}`, type: 'image/png', purpose })))
  };
}

export const DEFAULT_PUBLIC_ORIGIN = 'https://maxkoc.com';

/** https origin of a request host the server accepts; anything else falls back to the main site. */
export function publicOrigin(host: string | undefined, allowedHosts: readonly string[]): string {
  const name = (host ?? '').trim().toLowerCase().replace(/:\d+$/, '');
  if (!name || !allowedHosts.includes(name)) return DEFAULT_PUBLIC_ORIGIN;
  return name === 'localhost' || name === '127.0.0.1' ? `http://${(host ?? '').trim().toLowerCase()}` : `https://${name}`;
}

/** eduivme.com and www.eduivme.com: the parent brand's own site (19.11.2026), not one of the panel addresses. */
export function isEduivmeSiteHost(hostname: string | null | undefined): boolean {
  return /^(www\.)?eduivme\.com$/i.test((hostname ?? '').trim().replace(/\.$/, ''));
}

/**
 * 29.11.2026: the public pages are drawn in the browser from these read-only addresses. With all of /api closed, Googlebot
 * saw them empty ("not published", noindex) and Search Console refused to index them. Only these stay open (longest
 * match wins; "$" means the exact address); the rest of /api stays closed.
 */
export const EDUIVME_CONTENT_APIS: readonly string[] = [
  '/api/site/home$', '/api/site/pages/', '/api/site/sites/eduivme/contact-details$',
  '/api/platform/legal-pages/privacy$', '/api/platform/legal-pages/kvkk$'
];
export const COACHING_CONTENT_APIS: readonly string[] = [
  '/api/coaching/cms/blocks', '/api/coaching/cms/navigation', '/api/coaching/cms/pages/', '/api/coaching/cms/blog',
  '/api/billing/v1/catalog/coaching$', '/api/site/sites/maxkoc/contact-details$',
  '/api/platform/legal-pages/privacy$', '/api/platform/legal-pages/kvkk$'
];

/** maxkoc.com and www.maxkoc.com: the public Koçluk site at the root of the address (29.11.2026). */
export function isMaxkocSiteHost(hostname: string | null | undefined): boolean {
  return /^(www\.)?maxkoc\.com$/i.test((hostname ?? '').trim().replace(/\.$/, ''));
}

export function buildRobots(origin: string): string {
  // eduivme.com: its home page and product pages are public; the addresses it forwards are not.
  if (isEduivmeSiteHost(new URL(origin).hostname)) {
    return ['User-agent: *', 'Allow: /', 'Disallow: /api', ...EDUIVME_CONTENT_APIS.map(path => `Allow: ${path}`),
      'Disallow: /auth', 'Disallow: /dashboard', 'Disallow: /bulten', `Sitemap: ${origin}/sitemap.xml`, ''].join('\n');
  }
  // Canlı test B5 (18.11.2026): the public Coaching pages live on maxkoc.com only; the parent, teacher, institution
  // and management addresses have nothing for search engines.
  const site = siteForHost(new URL(origin).hostname);
  if (site !== null && site !== 'student') return ['User-agent: *', 'Disallow: /', ''].join('\n');
  return [
    'User-agent: *',
    'Allow: /',
    'Disallow: /dashboard',
    'Disallow: /coaching-portal',
    'Disallow: /bulten/onay',
    'Disallow: /bulten/ayril',
    'Disallow: /auth',
    'Disallow: /staff',
    'Disallow: /api',
    ...COACHING_CONTENT_APIS.map(path => `Allow: ${path}`),
    `Sitemap: ${origin}/sitemap.xml`,
    ''
  ].join('\n');
}

export function buildSitemap(origin: string, entries: readonly SitemapEntry[]): string {
  const urls: { loc: string; lastmod?: string }[] = STATIC_PATHS.map(path => ({ loc: `${origin}${path}` }));
  for (const entry of entries) {
    if (!SLUG_PATTERN.test(entry.slug)) continue;
    if (entry.kind === 'Page' && (CMS_PAGE_REDIRECTS[entry.slug] || MAXKOC_RESERVED.has(entry.slug))) continue;
    const path = entry.kind === 'Blog' ? maxkocBlogPost(entry.slug) : entry.kind === 'Page' ? maxkocPage(entry.slug) : null;
    if (!path) continue;
    const date = new Date(entry.lastModified);
    urls.push({ loc: `${origin}${path}`, lastmod: Number.isNaN(date.getTime()) ? undefined : date.toISOString().slice(0, 10) });
  }
  const body = urls.map(url => `  <url><loc>${escapeXml(url.loc)}</loc>${url.lastmod ? `<lastmod>${url.lastmod}</lastmod>` : ''}</url>`).join('\n');
  return `<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">\n${body}\n</urlset>\n`;
}

/** eduivme.com's sitemap: the home page and the published product pages (site-service). */
export function buildEduivmeSitemap(origin: string, pages: readonly { slug: string; lastModified: string }[]): string {
  const urls: { loc: string; lastmod?: string }[] = [{ loc: `${origin}/` }, { loc: `${origin}/iletisim` }, ...LEGAL_PATHS.map(path => ({ loc: `${origin}${path}` }))];
  for (const page of pages) {
    if (!SLUG_PATTERN.test(page.slug)) continue;
    const date = new Date(page.lastModified);
    urls.push({ loc: `${origin}/urunler/${page.slug}`, lastmod: Number.isNaN(date.getTime()) ? undefined : date.toISOString().slice(0, 10) });
  }
  const body = urls.map(url => `  <url><loc>${escapeXml(url.loc)}</loc>${url.lastmod ? `<lastmod>${url.lastmod}</lastmod>` : ''}</url>`).join('\n');
  return `<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">\n${body}\n</urlset>\n`;
}

/** The eduivme.com product page a URL shows, for link previews: `/urunler/{slug}`. */
export function productPagePreviewTarget(path: string): string | null {
  const match = /^\/urunler\/([a-z0-9]+(?:-[a-z0-9]+)*)\/?$/.exec(path);
  return match ? match[1] : null;
}

/** The CMS item a maxkoc.com URL shows, for link previews: `/blog/{slug}` or `/{slug}` (29.11.2026). */
export function cmsPreviewTarget(path: string): { kind: 'blog' | 'pages'; slug: string; path: string } | null {
  const post = /^\/blog\/([a-z0-9]+(?:-[a-z0-9]+)*)\/?$/.exec(path);
  if (post) return { kind: 'blog', slug: post[1], path: maxkocBlogPost(post[1]) };
  const page = /^\/([a-z0-9]+(?:-[a-z0-9]+)*)\/?$/.exec(path);
  if (page && !MAXKOC_RESERVED.has(page[1]) && !CMS_PAGE_REDIRECTS[page[1]]) return { kind: 'pages', slug: page[1], path: maxkocPage(page[1]) };
  return null;
}

/**
 * 04.12.2026: canonical address of a public eduivme.com / maxkoc.com page, written into the HTML the server sends.
 * The pages are drawn in the browser; when Googlebot's render failed (29.11, robots.txt still closing /api) it saw
 * no canonical and Search Console reported "Kullanıcı tarafından seçilen standart sayfa olmadan kopya". The address has
 * no query string, no "www." and no trailing slash (except the home page). Other hosts (panels) get none.
 */
export function pageCanonical(origin: string, path: string): string | null {
  const url = new URL(origin);
  if (!isEduivmeSiteHost(url.hostname) && !isMaxkocSiteHost(url.hostname)) return null;
  if (!path.startsWith('/') || path.startsWith('//')) return null;
  const clean = path.length > 1 ? path.replace(/\/+$/, '') : path;
  return `https://${url.hostname.replace(/^www\./i, '')}${clean || '/'}`;
}

/**
 * Adds to the HTML head: the GA4 measurement id the browser reads (only a valid id), the Open Graph / Twitter tags
 * of a CMS page or post replacing the site-wide defaults, and the page's canonical address. Everything is escaped.
 */
export function enrichHead(html: string, options: { gaMeasurementId?: string | null; preview?: SocialPreview | null; brand?: SiteBrand; canonical?: string | null }): string {
  html = applyBrand(html, options.brand ?? 'eduivme');
  let head = '';
  const ga = options.gaMeasurementId?.trim() ?? '';
  if (GA_ID_PATTERN.test(ga)) head += `<meta name="eduivme-ga4-id" content="${ga}">`;
  const preview = options.preview;
  if (preview) {
    html = html.replace(/<meta (?:property|name)="(?:og:[a-z_]+|twitter:[a-z_]+|description)"[^>]*>\s*/g, '')
      .replace(/<title>[^<]*<\/title>/, `<title>${escapeHtml(preview.title)}</title>`)
      .replace(/<link rel="canonical"[^>]*>\s*/g, '');
    const tags: [string, string, string | null][] = [
      ['name', 'description', preview.description], ['property', 'og:type', preview.type], ['property', 'og:title', preview.title],
      ['property', 'og:description', preview.description], ['property', 'og:url', preview.url], ['property', 'og:image', preview.image],
      ['property', 'og:site_name', SITE_BRAND_NAME[options.brand ?? 'eduivme']], ['property', 'og:locale', 'tr_TR'], ['name', 'twitter:card', 'summary_large_image'],
      ['name', 'twitter:title', preview.title], ['name', 'twitter:description', preview.description], ['name', 'twitter:image', preview.image]
    ];
    for (const [attribute, key, value] of tags) if (value) head += `<meta ${attribute}="${key}" content="${escapeHtml(value)}">`;
    head += `<link rel="canonical" href="${escapeHtml(preview.url)}">`;
  } else if (options.canonical) {
    html = html.replace(/<link rel="canonical"[^>]*>\s*/g, '');
    head += `<link rel="canonical" href="${escapeHtml(options.canonical)}">`;
  }
  return head ? html.replace('</head>', `${head}</head>`) : html;
}

export function escapeXml(value: string): string {
  return value.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;').replace(/'/g, '&apos;');
}

export function escapeHtml(value: string): string {
  return value.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

/** A small time-limited cache with a timeout, so a slow API never holds a page or the sitemap for long. */
export class CachedFetcher {
  private readonly cache = new Map<string, { at: number; value: unknown }>();
  constructor(private readonly ttlMs: number, private readonly timeoutMs: number, private readonly fetcher: typeof fetch = fetch) {}

  async json<T>(url: string): Promise<T | null> {
    const cached = this.cache.get(url);
    if (cached && Date.now() - cached.at < this.ttlMs) return cached.value as T | null;
    let value: T | null = null;
    try {
      const response = await this.fetcher(url, { signal: AbortSignal.timeout(this.timeoutMs), headers: { accept: 'application/json' } });
      // Coaching answers { data: … }; site-service (eduivme.com) answers the value itself (live check 19.11.2026).
      const body = response.ok ? await response.json() as unknown : null;
      value = body !== null && typeof body === 'object' && !Array.isArray(body) && 'data' in body
        ? ((body as { data?: T }).data ?? null)
        : (body as T | null);
    } catch { value = null; }
    if (this.cache.size > 500) this.cache.clear();
    this.cache.set(url, { at: Date.now(), value });
    return value;
  }
}
