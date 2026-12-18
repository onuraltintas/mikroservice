/**
 * Google Analytics 4 for the public sites (18.12.2026): one GA4 property per brand, chosen by the address the page is
 * served from. Framework-free, so every web app (admin-panel, maxkampüs, maxöğren, Master Hızlı Okuma, Site Takip) shares
 * the same ids, consent record and loader. Any other address (staging, localhost, panel addresses) gets no id, so nothing
 * loads and no consent banner is shown there.
 */

export type AnalyticsConsent = 'granted' | 'denied';

/** Measurement ids are public: they appear in every page that loads GA. Keys are host names without "www.". */
export const GA_MEASUREMENT_IDS: Readonly<Record<string, string>> = {
  'eduivme.com': 'G-3VSEE4BD1S',
  'maxkoc.com': 'G-N2WRLCDZ57',
  'masterhizliokuma.com': 'G-DJ9PNDMXL5',
  'maxkampus.com': 'G-TJX4H9G45Z',
  'maxogren.com': 'G-TLTG3C396R',
  // 18.12.2026: maxöğren is served from this address until maxogren.com goes live.
  'maxogren.eduivme.com': 'G-TLTG3C396R',
  'onalsitetakip.com': 'G-GTJQE69B97'
};

/** Same key in every app; local storage is per address, so each site keeps its own choice. */
export const CONSENT_STORAGE_KEY = 'eduivme.cookie-consent.v1';
export const GA_ID_PATTERN = /^G-[A-Z0-9]{4,15}$/;

/** The GA4 id of a public site's address (with or without "www."), or null for every other address. */
export function measurementIdForHost(host: string | null | undefined): string | null {
  const name = (host ?? '').trim().toLowerCase().split(':')[0].replace(/\.$/, '').replace(/^www\./, '');
  return GA_MEASUREMENT_IDS[name] ?? null;
}

/** The path of a URL without query or fragment, so tokens in links are never sent. */
export function pathOf(url: string): string {
  return url.split(/[?#]/)[0] || '/';
}

export function readConsent(storage: Pick<Storage, 'getItem'> | null | undefined): AnalyticsConsent | null {
  try {
    const saved = JSON.parse(storage?.getItem(CONSENT_STORAGE_KEY) ?? 'null') as { analytics?: unknown } | null;
    return saved && typeof saved.analytics === 'boolean' ? (saved.analytics ? 'granted' : 'denied') : null;
  } catch { return null; }
}

export function writeConsent(storage: Pick<Storage, 'setItem'> | null | undefined, choice: AnalyticsConsent, now = new Date()): void {
  try { storage?.setItem(CONSENT_STORAGE_KEY, JSON.stringify({ analytics: choice === 'granted', at: now.toISOString() })); } catch { /* storage blocked */ }
}

/** Same-origin address of the gateway's anonymous choice tally (no cookie, IP or identifier is kept there). */
export const CONSENT_CHOICE_PATH = '/api/consent-choice';

/**
 * Counts a first banner choice so the traffic report can estimate visitors who refused analytics. Only the choice, the
 * first path segment and the referring site's host name are sent; the server adds the site and the device type.
 */
export function reportConsentChoice(doc: Document, choice: AnalyticsConsent): void {
  const nav = doc.defaultView?.navigator;
  if (!nav || typeof nav.sendBeacon !== 'function') return;
  const page = (doc.location?.pathname ?? '/').split('/')[1] ?? '';
  let source = '';
  try { source = doc.referrer ? new URL(doc.referrer).hostname : ''; } catch { source = ''; }
  try {
    nav.sendBeacon(CONSENT_CHOICE_PATH, new Blob([JSON.stringify({ choice, page, source })], { type: 'text/plain' }));
  } catch { /* beacon blocked */ }
}

type GtagWindow = Window & { dataLayer?: unknown[]; gtag?: (...args: unknown[]) => void };

/**
 * Loads gtag.js once for the id. Ads storage stays denied and Google signals off; page views are sent by the app itself
 * (send_page_view: false), so each GA4 stream must keep "page changes based on browser history events" off.
 */
export function loadGtag(doc: Document, id: string): boolean {
  const win = doc.defaultView as GtagWindow | null;
  if (!win || !GA_ID_PATTERN.test(id) || win.gtag) return false;
  win.dataLayer = win.dataLayer ?? [];
  win.gtag = function gtag() { (win.dataLayer as unknown[]).push(arguments); };
  win.gtag('consent', 'default', { analytics_storage: 'granted', ad_storage: 'denied', ad_user_data: 'denied', ad_personalization: 'denied' });
  win.gtag('js', new Date());
  win.gtag('config', id, { send_page_view: false, anonymize_ip: true, allow_google_signals: false, allow_ad_personalization_signals: false });
  const script = doc.createElement('script');
  script.async = true;
  script.src = `https://www.googletagmanager.com/gtag/js?id=${encodeURIComponent(id)}`;
  doc.head.appendChild(script);
  return true;
}

export function sendEvent(doc: Document, event: string, params: Record<string, string | number | boolean> = {}): void {
  (doc.defaultView as GtagWindow | null)?.gtag?.('event', event, params);
}

/** A page view for a path; the query is never sent except the campaign tags passed in. */
export function sendPageView(doc: Document, path: string, query = ''): void {
  sendEvent(doc, 'page_view', { page_path: path, page_location: `${doc.location?.origin ?? ''}${path}${query}`, page_title: doc.title });
}

/** After consent is withdrawn: tells gtag and removes the _ga cookies it set. */
export function withdrawConsent(doc: Document): void {
  (doc.defaultView as GtagWindow | null)?.gtag?.('consent', 'update', { analytics_storage: 'denied' });
  const host = doc.location?.hostname ?? '';
  const domains = ['', host, `.${host}`, `.${host.split('.').slice(-2).join('.')}`];
  for (const cookie of (doc.cookie ?? '').split(';')) {
    const name = cookie.split('=')[0].trim();
    if (!name.startsWith('_ga')) continue;
    for (const domain of domains) doc.cookie = `${name}=; Max-Age=0; path=/${domain ? `; domain=${domain}` : ''}`;
  }
}
