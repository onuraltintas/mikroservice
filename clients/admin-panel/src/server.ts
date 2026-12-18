import {
  AngularNodeAppEngine,
  createNodeRequestHandler,
  isMainModule,
  writeResponseToNodeResponse,
} from '@angular/ssr/node';
import express from 'express';
import { join } from 'node:path';
import { googleAuthOpenerPolicy, resolveServerAllowedHosts, serverTrustProxyHeaders } from './server-config';
import { CachedFetcher, SITE_BRAND_NAME, SitemapEntry, SocialPreview, brandForHost, buildRobots, buildEduivmeSitemap, buildSitemap, cmsPreviewTarget, enrichHead, isEduivmeSiteHost, isMaxkocSiteHost, pageCanonical, permanentRedirect, productPagePreviewTarget, publicOrigin, webManifest } from './server-site';
import { measurementIdForHost } from '../../shared/analytics/site-analytics';

const browserDistFolder = join(import.meta.dirname, '../browser');

const app = express();
app.use((req, res, next) => {
  const policy = googleAuthOpenerPolicy(req.path);
  if (policy) res.setHeader('Cross-Origin-Opener-Policy', policy);
  next();
});
const allowedHosts = resolveServerAllowedHosts(process.env['ADMIN_PANEL_ADDITIONAL_ALLOWED_HOSTS']);
const angularApp = new AngularNodeAppEngine({
  allowedHosts,
  trustProxyHeaders: serverTrustProxyHeaders,
});

// Roadmap O11: robots.txt, sitemap.xml, link previews of CMS pages and the GA4 id for the browser.
// SITE_API_ORIGIN is the internal API gateway (for example http://api-gateway:8080); without it the sitemap lists only
// the fixed pages and previews use the site-wide defaults. GA4: each public address has its own id (shared/analytics);
// GA4_MEASUREMENT_ID, when set, is used for every address instead (after consent in the browser either way).
const siteApiOrigin = (process.env['SITE_API_ORIGIN'] ?? '').replace(/\/+$/, '');
const gaMeasurementId = process.env['GA4_MEASUREMENT_ID'] ?? '';
const sitemapFetcher = new CachedFetcher(60 * 60 * 1000, 3000);
const previewFetcher = new CachedFetcher(10 * 60 * 1000, 1500);
const requestOrigin = (req: express.Request) => publicOrigin(req.get('x-forwarded-host') ?? req.get('host'), allowedHosts);
const requestBrand = (req: express.Request) => brandForHost(req.get('x-forwarded-host') ?? req.get('host'));

// Browsers ask every address for /favicon.ico: maxkoç addresses answer with the maxkoç icon, the others with eduivme's.
app.get('/favicon.ico', (req, res) => {
  res.setHeader('Cache-Control', 'public, max-age=86400');
  res.sendFile(join(browserDistFolder, 'brand', `${requestBrand(req)}.ico`));
});

// 29.11.2026: maxkoç's pages moved from maxkoc.com/coaching/... to the root. Old addresses (search results, shared links,
// newsletter e-mails already sent) answer with a permanent redirect to the new one; the query string stays.
app.use((req, res, next) => {
  if ((req.method !== 'GET' && req.method !== 'HEAD') || !isMaxkocSiteHost(new URL(requestOrigin(req)).hostname)) return next();
  const target = permanentRedirect(req.path);
  if (!target || target === req.path) return next();
  const query = req.originalUrl.indexOf('?');
  res.redirect(301, query >= 0 ? target + req.originalUrl.slice(query) : target);
});

// 17.12.2026: lets a phone add maxkoç to its home screen as an app.
app.get('/manifest.webmanifest', (req, res) => {
  const manifest = webManifest(req.get('x-forwarded-host') ?? req.get('host'));
  if (!manifest) { res.status(404).setHeader('Cache-Control', 'no-store'); res.type('text/plain').send('Not found'); return; }
  res.setHeader('Cache-Control', 'public, max-age=3600');
  res.type('application/manifest+json').send(JSON.stringify(manifest));
});

app.get('/robots.txt', (req, res) => {
  res.setHeader('Cache-Control', 'public, max-age=3600');
  res.type('text/plain').send(buildRobots(requestOrigin(req)));
});

app.get('/sitemap.xml', async (req, res) => {
  if (isEduivmeSiteHost(new URL(requestOrigin(req)).hostname)) {
    const pages = siteApiOrigin ? await sitemapFetcher.json<{ slug: string; lastModified: string }[]>(`${siteApiOrigin}/api/site/sitemap`) : null;
    res.setHeader('Cache-Control', 'public, max-age=3600');
    res.type('application/xml').send(buildEduivmeSitemap(requestOrigin(req), pages ?? []));
    return;
  }
  const entries = siteApiOrigin ? await sitemapFetcher.json<SitemapEntry[]>(`${siteApiOrigin}/api/coaching/cms/sitemap`) : null;
  res.setHeader('Cache-Control', 'public, max-age=3600');
  res.type('application/xml').send(buildSitemap(requestOrigin(req), entries ?? []));
});

async function socialPreview(req: express.Request): Promise<SocialPreview | null> {
  const productPage = productPagePreviewTarget(req.path);
  if (productPage && siteApiOrigin && isEduivmeSiteHost(new URL(requestOrigin(req)).hostname)) {
    const view = await previewFetcher.json<{ page: { title: string; body?: string | null; seoTitle?: string | null; seoDescription?: string | null } }>(
      `${siteApiOrigin}/api/site/pages/${productPage}`);
    if (!view?.page) return null;
    const origin = requestOrigin(req);
    return { title: view.page.seoTitle || `${view.page.title} | eduivme`, description: view.page.seoDescription || view.page.body || null,
      url: `${origin}/urunler/${productPage}`, image: `${origin}/brand/og-eduivme.png`, type: 'website' };
  }
  const target = isMaxkocSiteHost(new URL(requestOrigin(req)).hostname) ? cmsPreviewTarget(req.path) : null;
  if (!target || !siteApiOrigin) return null;
  const entry = await previewFetcher.json<{ title: string; slug: string; summary?: string | null; seoTitle?: string | null;
    seoDescription?: string | null; coverImageUrl?: string | null }>(`${siteApiOrigin}/api/coaching/cms/${target.kind}/${target.slug}`);
  if (!entry) return null;
  const origin = requestOrigin(req);
  const brand = requestBrand(req);
  const image = entry.coverImageUrl && /^\/api\/coaching\/cms\/media\/[0-9a-f-]{36}$/i.test(entry.coverImageUrl) ? `${origin}${entry.coverImageUrl}` : `${origin}/brand/og-${brand}.png`;
  return { title: entry.seoTitle || `${entry.title} | ${SITE_BRAND_NAME[brand]}`, description: entry.seoDescription || entry.summary || null,
    url: `${origin}${target.path}`, image, type: target.kind === 'blog' ? 'article' : 'website' };
}

/**
 * Example Express Rest API endpoints can be defined here.
 * Uncomment and define endpoints as necessary.
 *
 * Example:
 * ```ts
 * app.get('/api/{*splat}', (req, res) => {
 *   // Handle API request
 * });
 * ```
 */

/**
 * Serve static files from /browser
 */
app.use(
  express.static(browserDistFolder, {
    maxAge: '1y',
    index: false,
    redirect: false,
    setHeaders: (res, path) => {
      if (path.endsWith('.html')) res.setHeader('Cache-Control', 'no-store');
    },
  }),
);

/**
 * Handle all other requests by rendering the Angular application.
 */
app.use((req, res, next) => {
  if (/\.(?:js|css|map|woff2?|ttf|ico|png|jpe?g|svg|webp)$/i.test(req.path)) {
    res.status(404).setHeader('Cache-Control', 'no-store');
    res.type('text/plain').send('Not found');
    return;
  }
  res.setHeader('Cache-Control', 'no-store');
  angularApp
    .handle(req)
    .then(async (response) => {
      // Live test 16.11.2026 (#46): an address no route was prepared for answered "Cannot GET …" on a white page. The
      // application's own shell is sent instead (status 404); in the browser its router shows the "sayfa bulunamadı" page.
      if (!response) return res.status(404).sendFile(join(browserDistFolder, 'index.csr.html'), { headers: { 'Cache-Control': 'no-store' } }, error => { if (error) next(); });
      if (!(response.headers.get('content-type') ?? '').includes('text/html')) {
        return writeResponseToNodeResponse(response, res);
      }
      const canonical = response.status === 200 ? pageCanonical(requestOrigin(req), req.path) : null;
      const html = enrichHead(await response.text(), { gaMeasurementId: gaMeasurementId || measurementIdForHost(req.get('x-forwarded-host') ?? req.get('host')), preview: await socialPreview(req), brand: requestBrand(req), canonical });
      const headers = new Headers(response.headers);
      headers.delete('content-length');
      return writeResponseToNodeResponse(new Response(html, { status: response.status, statusText: response.statusText, headers }), res);
    })
    .catch(next);
});

/**
 * Start the server if this module is the main entry point, or it is ran via PM2.
 * The server listens on the port defined by the `PORT` environment variable, or defaults to 4000.
 */
if (isMainModule(import.meta.url) || process.env['pm_id']) {
  const port = process.env['PORT'] || 4000;
  app.listen(port, (error) => {
    if (error) {
      throw error;
    }

    console.log(`Node Express server listening on http://localhost:${port}`);
  });
}

/**
 * Request handler used by the Angular CLI (for dev-server and during build) or Firebase Cloud Functions.
 */
export const reqHandler = createNodeRequestHandler(app);
