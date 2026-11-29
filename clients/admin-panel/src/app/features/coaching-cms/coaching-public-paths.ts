/**
 * 29.11.2026: maxkoc.com's public pages live at the root of the address (maxkoc.com/, /sss, /blog, /iletisim, /bulten,
 * /<sayfa>), no longer under /coaching. Old /coaching addresses (search results, shared links, e-mails already sent)
 * answer with a permanent redirect to the new one (server.ts) and, inside the app, with a route redirect.
 */
export const MAXKOC_PATHS = {
  home: '/',
  faq: '/sss',
  blog: '/blog',
  contact: '/iletisim',
  newsletter: '/bulten',
  newsletterConfirm: '/bulten/onay',
  newsletterLeave: '/bulten/ayril'
} as const;

export const maxkocBlogPost = (slug: string): string => `/blog/${encodeURIComponent(slug)}`;
export const maxkocPage = (slug: string): string => `/${encodeURIComponent(slug)}`;

/** The FAQ was once a CMS page; that address keeps pointing at the FAQ. */
const LEGACY_PAGE_REDIRECTS: Readonly<Record<string, string>> = { 'sikca-sorulan-sorular': MAXKOC_PATHS.faq };
const SLUG = /^[a-z0-9]+(?:-[a-z0-9]+)*$/;

/**
 * The new address of an old /coaching path (query and fragment kept), or null when the path is not a /coaching one.
 * An unknown /coaching sub-path goes to the home page. Accepts a path or a maxkoc.com address.
 */
export function modernCoachingPath(url: string): string | null {
  const match = /^(https?:\/\/(?:www\.)?maxkoc\.com)?(\/coaching(?:\/[^?#]*)?)([?#].*)?$/i.exec(url.trim());
  if (!match) return null;
  const [, origin = '', path, rest = ''] = match;
  const parts = path.replace(/\/+$/, '').split('/').slice(2).filter(Boolean);
  let target: string = MAXKOC_PATHS.home;
  if (parts.length === 1 && parts[0] === 'faq') target = MAXKOC_PATHS.faq;
  else if (parts.length === 1 && parts[0] === 'blog') target = MAXKOC_PATHS.blog;
  else if (parts.length === 2 && parts[0] === 'blog' && SLUG.test(parts[1])) target = maxkocBlogPost(parts[1]);
  else if (parts.length === 1 && parts[0] === 'iletisim') target = MAXKOC_PATHS.contact;
  else if (parts.length === 1 && parts[0] === 'newsletter') target = MAXKOC_PATHS.newsletter;
  else if (parts.length === 2 && parts[0] === 'newsletter' && parts[1] === 'confirm') target = MAXKOC_PATHS.newsletterConfirm;
  else if (parts.length === 2 && parts[0] === 'newsletter' && parts[1] === 'unsubscribe') target = MAXKOC_PATHS.newsletterLeave;
  else if (parts.length === 2 && parts[0] === 'pages' && SLUG.test(parts[1])) target = LEGACY_PAGE_REDIRECTS[parts[1]] ?? maxkocPage(parts[1]);
  return origin + target + rest;
}

/** A link written in the Koçluk CMS (menu, buttons): old /coaching addresses are shown as their new ones. */
export function coachingPublicHref(url: string | null | undefined): string {
  const value = (url ?? '').trim();
  return modernCoachingPath(value) ?? value;
}
