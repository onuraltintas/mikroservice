import { DOCUMENT, isPlatformBrowser } from '@angular/common';
import { Injectable, PLATFORM_ID, inject, signal } from '@angular/core';
import { NavigationEnd, Router } from '@angular/router';
import { filter } from 'rxjs';
import {
  AnalyticsConsent, loadGtag, measurementIdForHost, pathOf, readConsent, reportConsentChoice, sendEvent, sendPageView, withdrawConsent, writeConsent
} from '../../../../../shared/analytics/site-analytics';

/** Top-level addresses that are not public pages (panels, sign-in flows, token links). */
const PRIVATE_ROOTS = 'student|teacher|admin|coaching|parent|auth|legal|error|no-access|newsletter|veli-baglantisi|odeme|odeme-sonuc|payment|giris|kayit';

/** masterhizliokuma.com's public site, its CMS pages at the root and the sign-in and sign-up pages; never a panel. */
export const SPEED_READING_TRACKED_PATH = new RegExp(
  `^/(?:$|hakkimizda$|iletisim$|fiyatlandirma$|sss$|blog(?:/[a-z0-9-]+)?$|legal/[a-z0-9-]+$|auth/(?:login|register)$|(?!(?:${PRIVATE_ROOTS})$)[a-z0-9]+(?:-[a-z0-9]+)*$)`);

/**
 * Google Analytics 4 on masterhizliokuma.com (18.12.2026): loads only after the visitor accepts analytics cookies and only on
 * the site's own address (shared/analytics), so staging and local runs never load it or show the banner.
 */
@Injectable({ providedIn: 'root' })
export class SiteAnalyticsService {
  private readonly document = inject(DOCUMENT);
  private readonly router = inject(Router);
  private loaded = false;

  readonly measurementId = signal<string | null>(null);
  readonly consent = signal<AnalyticsConsent | null>(null);
  readonly editing = signal(false);
  readonly cookiePolicyLink = '/legal/cookies';

  constructor() {
    if (!isPlatformBrowser(inject(PLATFORM_ID))) return;
    this.measurementId.set(measurementIdForHost(this.document.location?.hostname));
    this.consent.set(readConsent(this.local()));
    if (this.consent() === 'granted') this.load();
    this.router.events.pipe(filter((event): event is NavigationEnd => event instanceof NavigationEnd))
      .subscribe(event => this.pageView(event.urlAfterRedirects));
  }

  needsChoice(): boolean { return !!this.measurementId() && (this.consent() === null || this.editing()); }

  setConsent(choice: AnalyticsConsent): void {
    if (this.consent() === null) reportConsentChoice(this.document, choice);
    this.consent.set(choice); this.editing.set(false);
    writeConsent(this.local(), choice);
    if (choice === 'granted') { this.load(); this.pageView(this.router.url); } else withdrawConsent(this.document);
  }

  reopen(): void { this.editing.set(true); }

  track(event: string, params: Record<string, string | number | boolean> = {}): void {
    if (this.loaded && this.consent() === 'granted') sendEvent(this.document, event, params);
  }

  private pageView(url: string): void {
    const path = pathOf(url);
    if (this.loaded && this.consent() === 'granted' && SPEED_READING_TRACKED_PATH.test(path)) sendPageView(this.document, path);
  }

  private load(): void {
    const id = this.measurementId();
    if (this.loaded || !id) return;
    loadGtag(this.document, id);
    this.loaded = true;
  }

  private local(): Storage | null { try { return localStorage; } catch { return null; } }
}
