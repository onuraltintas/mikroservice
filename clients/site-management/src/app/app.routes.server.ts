import { RenderMode, ServerRoute } from '@angular/ssr';
import { LEGAL_DOCUMENTS } from './core/public-seo';

/**
 * Prerendered at build time (static HTML with title, description, canonical and structured data): the public pages
 * that are in sitemap.xml. Sign-in, invitations and /panel stay browser-only (noindex) and get the app shell.
 */
export const serverRoutes: ServerRoute[] = [
  { path: '', renderMode: RenderMode.Prerender },
  { path: 'fiyatlar', renderMode: RenderMode.Prerender },
  { path: 'iletisim', renderMode: RenderMode.Prerender },
  { path: 'yasal/:doc', renderMode: RenderMode.Prerender, getPrerenderParams: async () => LEGAL_DOCUMENTS.map(doc => ({ doc })) },
  { path: '**', renderMode: RenderMode.Client }
];
