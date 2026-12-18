import { DOCUMENT, isPlatformBrowser } from '@angular/common';
import { Injectable, InjectionToken, PLATFORM_ID, inject, signal } from '@angular/core';
import { NavigationEnd, Router } from '@angular/router';
import { filter } from 'rxjs';
import {
  AnalyticsConsent, GA_ID_PATTERN, loadGtag, measurementIdForHost, pathOf, readConsent, reportConsentChoice, sendEvent, sendPageView, withdrawConsent, writeConsent
} from '../../../../../shared/analytics/site-analytics';

export type { AnalyticsConsent } from '../../../../../shared/analytics/site-analytics';

/** Roadmap O11: the campaign tags of the page a visitor landed on, sent with a registration. */
export interface RegistrationUtm { utmSource: string | null; utmMedium: string | null; utmCampaign: string | null }

/** Which paths an app measures and where its banner links to; maxkampüs and maxöğren provide their own. */
export interface SiteAnalyticsConfig { isTracked: (path: string) => boolean; cookiePolicyLink: string }

/**
 * eduivme.com and maxkoc.com (one app): analytics never sees signed-in areas or token links, only the public pages, the
 * product pages, maxkoç's CMS pages at the root and the sign-up and login pages (18.12.2026: maxkoç moved to the root).
 */
const EDUIVME_TRACKED_PATH = /^\/(?:$|sss$|iletisim$|blog(?:\/[a-z0-9-]+)?$|bulten$|urunler\/[a-z0-9-]+$|coaching(?:\/|$)|legal\/[a-z0-9-]+$|auth\/(?:login|register)(?:\/|$)|(?!(?:auth|dashboard|coaching-portal|other-site|staff|bulten)$)[a-z0-9]+(?:-[a-z0-9]+)*$)/;
export const DEFAULT_SITE_ANALYTICS_CONFIG: SiteAnalyticsConfig = {
  isTracked: path => EDUIVME_TRACKED_PATH.test(path),
  cookiePolicyLink: '/legal/cookies'
};
export const SITE_ANALYTICS_CONFIG = new InjectionToken<SiteAnalyticsConfig>('SITE_ANALYTICS_CONFIG', {
  providedIn: 'root', factory: () => DEFAULT_SITE_ANALYTICS_CONFIG
});

const UTM_KEY = 'eduivme.utm.v1';

/**
 * Roadmap O11: Google Analytics 4 with cookie consent, and first-party campaign (UTM) capture.
 * - GA4 loads only after the visitor accepts analytics cookies, and only on a public site's address: the id comes from the
 *   server (`<meta name="eduivme-ga4-id">`) or, for the static apps, from the address itself (shared/analytics). Without
 *   an id nothing loads and no banner is shown.
 * - UTM tags of the landing URL are kept in memory and go with the registration request, so sign-ups are attributed
 *   even when analytics is refused. They are kept for the tab (sessionStorage) only after consent.
 */
@Injectable({ providedIn: 'root' })
export class SiteAnalyticsService {
  private readonly document = inject(DOCUMENT);
  private readonly browser = isPlatformBrowser(inject(PLATFORM_ID));
  private readonly router = inject(Router, { optional: true });
  readonly config = inject(SITE_ANALYTICS_CONFIG);
  private loaded = false;

  readonly measurementId = signal<string | null>(null);
  readonly consent = signal<AnalyticsConsent | null>(null);
  /** True while the visitor reopened the banner to change the choice. */
  readonly editing = signal(false);
  readonly utm = signal<RegistrationUtm | null>(null);

  constructor() {
    if (!this.browser) return;
    const meta = this.document.querySelector('meta[name="eduivme-ga4-id"]')?.getAttribute('content')?.trim() ?? '';
    const id = GA_ID_PATTERN.test(meta) ? meta : measurementIdForHost(this.document.location?.hostname);
    this.measurementId.set(id);
    this.consent.set(readConsent(this.storage('local')));
    this.captureUtm(this.document.location?.href ?? '');
    if (this.consent() === 'granted') this.load();
    this.router?.events?.pipe(filter((event): event is NavigationEnd => event instanceof NavigationEnd))
      .subscribe(event => this.pageView(event.urlAfterRedirects));
  }

  /** Whether the consent banner should be visible. */
  needsChoice(): boolean { return !!this.measurementId() && (this.consent() === null || this.editing()); }

  setConsent(choice: AnalyticsConsent): void {
    if (this.consent() === null) reportConsentChoice(this.document, choice);
    this.consent.set(choice); this.editing.set(false);
    writeConsent(this.storage('local'), choice);
    if (choice === 'granted') {
      this.persistUtm();
      this.load();
      this.pageView(this.router?.url ?? this.document.location?.pathname ?? '/');
    } else {
      try { sessionStorage.removeItem(UTM_KEY); } catch { /* storage blocked */ }
      withdrawConsent(this.document);
    }
  }

  reopen(): void { this.editing.set(true); }

  /** The tags to send with a registration, or null. */
  registrationUtm(): RegistrationUtm | null { return this.utm(); }

  /** Sends a GA4 event when analytics is on; ignored otherwise. */
  track(event: string, params: Record<string, string | number | boolean> = {}): void {
    if (!this.loaded || this.consent() !== 'granted') return;
    sendEvent(this.document, event, params);
  }

  /** Reads utm_source, utm_medium and utm_campaign of a URL; keeps the first ones seen in this tab. */
  captureUtm(href: string): void {
    let stored: RegistrationUtm | null = this.utm();
    if (!stored) { try { stored = JSON.parse(sessionStorage.getItem(UTM_KEY) ?? 'null'); } catch { stored = null; } }
    let url: URL;
    try { url = new URL(href, 'https://eduivme.com'); } catch { this.utm.set(stored); return; }
    const value = (name: string) => { const text = url.searchParams.get(name)?.trim().slice(0, 100); return text ? text : null; };
    const fresh: RegistrationUtm = { utmSource: value('utm_source'), utmMedium: value('utm_medium'), utmCampaign: value('utm_campaign') };
    this.utm.set(fresh.utmSource || fresh.utmMedium || fresh.utmCampaign ? fresh : stored);
    if (this.consent() === 'granted') this.persistUtm();
  }

  private pageView(url: string): void {
    const path = pathOf(url);
    if (!this.loaded || this.consent() !== 'granted' || !this.config.isTracked(path)) return;
    sendPageView(this.document, path, this.utmQuery());
  }

  /** GA4 reads the campaign from page_location; only utm tags are kept from the query, never tokens. */
  private utmQuery(): string {
    const utm = this.utm();
    if (!utm) return '';
    const params = new URLSearchParams();
    if (utm.utmSource) params.set('utm_source', utm.utmSource);
    if (utm.utmMedium) params.set('utm_medium', utm.utmMedium);
    if (utm.utmCampaign) params.set('utm_campaign', utm.utmCampaign);
    const text = params.toString();
    return text ? `?${text}` : '';
  }

  private load(): void {
    const id = this.measurementId();
    if (this.loaded || !id) return;
    loadGtag(this.document, id);
    this.loaded = !!this.document.defaultView;
  }

  private persistUtm(): void {
    const utm = this.utm();
    try { if (utm) sessionStorage.setItem(UTM_KEY, JSON.stringify(utm)); } catch { /* storage blocked */ }
  }

  private storage(kind: 'local'): Storage | null {
    try { return kind === 'local' ? localStorage : null; } catch { return null; }
  }
}
