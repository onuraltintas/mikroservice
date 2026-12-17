import { vi } from 'vitest';
import { CachedFetcher, applyBrand, brandForHost, buildRobots, buildSitemap, cmsPreviewTarget, enrichHead, pageCanonical, publicOrigin, webManifest } from './server-site';

const allowed = ['eduivme.com', 'maxkoc.com', 'localhost'];

describe('server site helpers (O11)', () => {
  it('builds origins only for accepted hosts', () => {
    expect(publicOrigin('maxkoc.com', allowed)).toBe('https://maxkoc.com');
    expect(publicOrigin('EDUIVME.COM:443', allowed)).toBe('https://eduivme.com');
    expect(publicOrigin('evil.example', allowed)).toBe('https://maxkoc.com');
    expect(publicOrigin('localhost:4000', allowed)).toBe('http://localhost:4000');
    expect(publicOrigin(undefined, allowed)).toBe('https://maxkoc.com');
  });

  it('lets crawlers into the public site only and points them to the sitemap', () => {
    const robots = buildRobots('https://maxkoc.com');
    // 29.11.2026: the public pages are at the root of maxkoc.com.
    expect(robots).toContain('Allow: /\n');
    expect(robots).toContain('Disallow: /coaching-portal');
    expect(robots).toContain('Disallow: /bulten/onay');
    expect(robots).toContain('Disallow: /bulten/ayril');
    expect(robots).toContain('Disallow: /dashboard');
    expect(robots).toContain('Sitemap: https://maxkoc.com/sitemap.xml');
    // 29.11.2026: the pages' read-only content stays readable for crawlers; the rest of /api does not.
    expect(robots).toContain('Disallow: /api');
    expect(robots).toContain('Allow: /api/coaching/cms/pages/');
    expect(robots).toContain('Allow: /api/site/sites/maxkoc/contact-details$');
  });

  // eduivme.com is the parent brand's own site since 19.11.2026; its robots.txt is tested below.
  it('closes the parent, teacher, institution and management addresses to search engines (B5)', () => {
    for (const origin of ['https://veli.maxkoc.com', 'https://ogretmen.eduivme.com', 'https://kurum.eduivme.com', 'https://admin.eduivme.com'])
      expect(buildRobots(origin)).toBe('User-agent: *\nDisallow: /\n');
    expect(buildRobots('http://localhost:4000')).toContain('Disallow: /coaching-portal');
  });

  it('lists the fixed pages and the published CMS pages and posts', () => {
    const xml = buildSitemap('https://maxkoc.com', [
      { kind: 'Page', slug: 'kurumlar', lastModified: '2026-10-20T08:00:00Z' },
      { kind: 'Page', slug: 'sikca-sorulan-sorular', lastModified: '2026-10-20T08:00:00Z' },
      { kind: 'Blog', slug: 'lgs-hazirlik', lastModified: '2026-10-17T08:00:00Z' },
      { kind: 'Blog', slug: '../bad<slug>', lastModified: '2026-10-17T08:00:00Z' },
      { kind: 'Block', slug: 'hero', lastModified: '2026-10-17T08:00:00Z' },
      { kind: 'Page', slug: 'blog', lastModified: '2026-10-17T08:00:00Z' }
    ]);
    for (const path of ['/', '/sss', '/blog', '/iletisim', '/bulten', '/legal/privacy', '/legal/kvkk'])
      expect(xml).toContain(`<loc>https://maxkoc.com${path}</loc>`);
    expect(xml).toContain('<loc>https://maxkoc.com/kurumlar</loc><lastmod>2026-10-20</lastmod>');
    expect(xml).toContain('<loc>https://maxkoc.com/blog/lgs-hazirlik</loc><lastmod>2026-10-17</lastmod>');
    expect(xml).not.toContain('/coaching');
    expect(xml.match(/<loc>https:\/\/maxkoc\.com\/blog<\/loc>/g)?.length).toBe(1);
    expect(xml).not.toContain('bad');
    expect(xml).not.toContain('hero');
    expect(xml).not.toContain('sikca-sorulan-sorular');
    expect(xml.startsWith('<?xml')).toBe(true);
  });

  it('recognises the CMS pages that get their own link preview', () => {
    expect(cmsPreviewTarget('/blog/lgs-hazirlik')).toEqual({ kind: 'blog', slug: 'lgs-hazirlik', path: '/blog/lgs-hazirlik' });
    expect(cmsPreviewTarget('/kurumlar/')).toEqual({ kind: 'pages', slug: 'kurumlar', path: '/kurumlar' });
    for (const path of ['/blog', '/blog/<x>', '/sss', '/iletisim', '/bulten', '/coaching', '/sikca-sorulan-sorular', '/legal/privacy'])
      expect(cmsPreviewTarget(path)).toBeNull();
  });

  it('publishes only a valid GA4 id and replaces the default preview with the escaped page preview', () => {
    const shell = '<html><head><title>Eduİvme</title><meta name="description" content="Varsayılan"><meta property="og:title" content="Eduİvme Koçluk"></head><body></body></html>';
    expect(enrichHead(shell, { gaMeasurementId: 'G-ABC123' })).toContain('<meta name="eduivme-ga4-id" content="G-ABC123"></head>');
    expect(enrichHead(shell, { gaMeasurementId: '"><script>' })).toBe(shell);

    const html = enrichHead(shell, { preview: { title: 'LGS "hazırlık" <rehberi>', description: 'Özet', url: 'https://eduivme.com/coaching/blog/lgs',
      image: 'https://eduivme.com/og-coaching.png', type: 'article' } });
    expect(html).toContain('<title>LGS &quot;hazırlık&quot; &lt;rehberi&gt;</title>');
    expect(html).toContain('<meta property="og:type" content="article">');
    expect(html).toContain('<link rel="canonical" href="https://eduivme.com/coaching/blog/lgs">');
    expect(html).not.toContain('Varsayılan');
    expect(html.match(/og:title/g)).toHaveLength(1);
  });

  it('writes the canonical address of eduivme.com and maxkoc.com pages into the HTML (04.12.2026)', () => {
    expect(pageCanonical('https://eduivme.com', '/legal/privacy')).toBe('https://eduivme.com/legal/privacy');
    expect(pageCanonical('https://www.eduivme.com', '/legal/privacy/')).toBe('https://eduivme.com/legal/privacy');
    expect(pageCanonical('https://maxkoc.com', '/')).toBe('https://maxkoc.com/');
    expect(pageCanonical('https://www.maxkoc.com', '/blog/lgs')).toBe('https://maxkoc.com/blog/lgs');
    expect(pageCanonical('https://ogretmen.eduivme.com', '/auth/login')).toBeNull();
    expect(pageCanonical('https://maxkoc.com', '//evil.example/x')).toBeNull();

    const shell = '<html><head><title>eduivme</title><link rel="canonical" href="https://eduivme.com/"></head><body></body></html>';
    const html = enrichHead(shell, { canonical: 'https://eduivme.com/legal/"privacy"' });
    expect(html.match(/rel="canonical"/g)).toHaveLength(1);
    expect(html).toContain('<link rel="canonical" href="https://eduivme.com/legal/&quot;privacy&quot;"></head>');
    // A CMS preview's own canonical wins.
    const preview = enrichHead(shell, { canonical: 'https://maxkoc.com/x', preview: { title: 'T', description: null, url: 'https://maxkoc.com/blog/lgs', image: null, type: 'article' } });
    expect(preview).toContain('href="https://maxkoc.com/blog/lgs"');
    expect(preview).not.toContain('https://maxkoc.com/x');
  });

  it('caches API answers and gives up quickly when the API does not answer', async () => {
    const fetcher = vi.fn(async () => new Response(JSON.stringify({ data: [{ kind: 'Page', slug: 'a', lastModified: '2026-10-01' }] }), { status: 200 }));
    const cached = new CachedFetcher(60_000, 1000, fetcher as unknown as typeof fetch);
    expect(await cached.json('http://api/sitemap')).toHaveLength(1);
    await cached.json('http://api/sitemap');
    expect(fetcher).toHaveBeenCalledTimes(1);

    const failing = new CachedFetcher(60_000, 1000, (async () => { throw new Error('down'); }) as unknown as typeof fetch);
    expect(await failing.json('http://api/sitemap')).toBeNull();
    const notFound = new CachedFetcher(60_000, 1000, (async () => new Response('{}', { status: 404 })) as unknown as typeof fetch);
    expect(await notFound.json('http://api/x')).toBeNull();
  });

  it('gives maxkoç addresses their own icons and preview defaults, every other address eduivme', () => {
    expect(brandForHost('maxkoc.com')).toBe('maxkoc');
    expect(brandForHost('veli.maxkoc.com:443')).toBe('maxkoc');
    expect(brandForHost('ogretmen.eduivme.com')).toBe('eduivme');
    expect(brandForHost('localhost:4000')).toBe('eduivme');
    const shell = '<head><title>eduivme</title><meta property="og:site_name" content="eduivme"><meta property="og:image" content="/brand/og-eduivme.png">'
      + '<link rel="icon" type="image/svg+xml" href="brand/eduivme.svg"><link rel="icon" href="brand/eduivme.ico" sizes="32x32"><link rel="apple-touch-icon" href="brand/eduivme-180.png"></head>';
    expect(applyBrand(shell, 'eduivme')).toBe(shell);
    const maxkoc = applyBrand(shell, 'maxkoc');
    expect(maxkoc).toContain('href="brand/maxkoc.svg"');
    expect(maxkoc).toContain('href="brand/maxkoc.ico"');
    expect(maxkoc).toContain('href="brand/maxkoc-180.png"');
    expect(maxkoc).toContain('content="/brand/og-maxkoc.png"');
    expect(maxkoc).toContain('<title>maxkoç</title>');
    expect(maxkoc).not.toContain('eduivme');
    expect(maxkoc).toContain('<link rel="manifest" href="/manifest.webmanifest">');
  });

  it('can be added to the home screen on the maxkoç addresses only, each opening its own panel', () => {
    type Manifest = { name: string; start_url: string; display: string; icons: { src: string; sizes: string; purpose: string }[] };
    const student = webManifest('maxkoc.com') as Manifest; const parent = webManifest('veli.maxkoc.com:443') as Manifest;
    expect([student.name, student.start_url, student.display]).toEqual(['maxkoç', '/coaching-portal', 'standalone']);
    expect([parent.name, parent.start_url]).toEqual(['maxkoç veli', '/coaching-portal/parent']);
    expect(student.icons.map(icon => `${icon.sizes} ${icon.purpose}`)).toEqual(['192x192 any', '192x192 maskable', '512x512 any', '512x512 maskable']);
    for (const host of ['eduivme.com', 'ogretmen.eduivme.com', 'localhost:4000', undefined]) expect(webManifest(host)).toBeNull();
  });
});

describe('eduivme.com (19.11.2026)', () => {
  it('lets search engines read the site and lists the home page and the product pages', async () => {
    const { buildEduivmeSitemap, isEduivmeSiteHost, productPagePreviewTarget } = await import('./server-site');
    expect(isEduivmeSiteHost('eduivme.com')).toBe(true);
    expect(isEduivmeSiteHost('www.eduivme.com')).toBe(true);
    expect(isEduivmeSiteHost('admin.eduivme.com')).toBe(false);
    const robots = buildRobots('https://eduivme.com');
    expect(robots).toContain('Allow: /');
    expect(robots).toContain('Disallow: /dashboard');
    expect(robots).toContain('Sitemap: https://eduivme.com/sitemap.xml');
    expect(robots).toContain('Allow: /api/site/home$');
    expect(robots).toContain('Allow: /api/platform/legal-pages/privacy$');
    const xml = buildEduivmeSitemap('https://eduivme.com', [
      { slug: 'kurs-yonetimi', lastModified: '2026-11-19T06:00:00Z' },
      { slug: '../kotu', lastModified: '2026-11-19T06:00:00Z' }
    ]);
    expect(xml).toContain('<loc>https://eduivme.com/</loc>');
    expect(xml).toContain('<loc>https://eduivme.com/legal/privacy</loc>');
    expect(xml).toContain('<loc>https://eduivme.com/legal/kvkk</loc>');
    expect(xml).toContain('<loc>https://eduivme.com/urunler/kurs-yonetimi</loc><lastmod>2026-11-19</lastmod>');
    expect(xml).not.toContain('kotu');
    expect(productPagePreviewTarget('/urunler/kurs-yonetimi')).toBe('kurs-yonetimi');
    expect(productPagePreviewTarget('/urunler/../x')).toBeNull();
  });
});

describe('CachedFetcher answer shapes (live check 19.11.2026)', () => {
  it('reads both the Coaching { data } wrapper and site-service\'s bare answers', async () => {
    const answers: Record<string, unknown> = {
      'http://x/coaching': { data: [{ slug: 'a' }] },
      'http://x/site-sitemap': [{ slug: 'kurs-yonetimi', lastModified: '2026-11-19T06:00:00Z' }],
      'http://x/site-page': { page: { title: 'Kurs Yönetimi' } }
    };
    const fetcher = (async (url: string) => new Response(JSON.stringify(answers[url]), { status: 200 })) as unknown as typeof fetch;
    const cached = new CachedFetcher(60_000, 1000, fetcher);
    expect(await cached.json('http://x/coaching')).toEqual([{ slug: 'a' }]);
    expect(await cached.json('http://x/site-sitemap')).toEqual([{ slug: 'kurs-yonetimi', lastModified: '2026-11-19T06:00:00Z' }]);
    expect(await cached.json('http://x/site-page')).toEqual({ page: { title: 'Kurs Yönetimi' } });
  });
});

describe('permanentRedirect (27.11.2026)', () => {
  it('sends the old /coaching addresses and the starter FAQ page to their new addresses (29.11.2026)', async () => {
    const { permanentRedirect } = await import('./server-site');
    expect(permanentRedirect('/coaching/pages/sikca-sorulan-sorular')).toBe('/sss');
    expect(permanentRedirect('/sikca-sorulan-sorular')).toBe('/sss');
    expect(permanentRedirect('/coaching/pages/kurumlar')).toBe('/kurumlar');
    expect(permanentRedirect('/coaching/faq')).toBe('/sss');
    expect(permanentRedirect('/coaching')).toBe('/');
    expect(permanentRedirect('/coaching/newsletter/confirm')).toBe('/bulten/onay');
    expect(permanentRedirect('/coaching/pages/../x')).toBe('/');
    for (const path of ['/', '/sss', '/kurumlar', '/coaching-portal', '/legal/privacy', '/auth/login']) expect(permanentRedirect(path)).toBeNull();
  });
});
