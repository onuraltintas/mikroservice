import { DOCUMENT, isPlatformBrowser } from '@angular/common';
import { Component, Injectable, PLATFORM_ID, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { NavigationEnd, Router, RouterLink } from '@angular/router';
import { filter } from 'rxjs';
import {
  AnalyticsConsent, loadGtag, measurementIdForHost, pathOf, readConsent, reportConsentChoice, sendEvent, sendPageView, withdrawConsent, writeConsent
} from '../../../../../shared/analytics/site-analytics';

/** Only the public site and the sign-in and sign-up pages: never the panel, invitations or payment links (18.12.2026). */
export const SITE_TAKIP_TRACKED_PATH = /^\/(?:$|fiyatlar$|iletisim$|yasal\/[a-z0-9-]+$|giris$|kayit$)/;

/**
 * Google Analytics 4 on onalsitetakip.com: loads only after the visitor accepts analytics cookies and only on the site's
 * own address (shared/analytics). The pages are prerendered, so nothing runs on the server.
 */
@Injectable({ providedIn: 'root' })
export class SiteAnalyticsService {
  private readonly document = inject(DOCUMENT);
  private readonly router = inject(Router);
  private loaded = false;

  readonly measurementId = signal<string | null>(null);
  readonly consent = signal<AnalyticsConsent | null>(null);
  readonly editing = signal(false);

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
    if (this.loaded && this.consent() === 'granted' && SITE_TAKIP_TRACKED_PATH.test(path)) sendPageView(this.document, path);
  }

  private load(): void {
    const id = this.measurementId();
    if (this.loaded || !id) return;
    loadGtag(this.document, id);
    this.loaded = true;
  }

  private local(): Storage | null { try { return localStorage; } catch { return null; } }
}

/** The consent banner, in the site's own colours; shown only while a choice is needed. */
@Component({
  selector: 'app-cookie-consent',
  imports: [RouterLink],
  template: `
    @if (analytics.needsChoice()) {
      <section class="consent card" role="dialog" aria-live="polite" aria-labelledby="consent-title" data-testid="cookie-consent">
        <div>
          <h2 id="consent-title">Çerez tercihiniz</h2>
          <p>Siteyi geliştirmek için ziyaretleri Google Analytics ile ölçmek istiyoruz. Bu analiz çerezleri yalnız onay verirseniz kullanılır;
            zorunlu çerezler her durumda çalışır. Ayrıntılar <a routerLink="/yasal/cerez">çerez politikasında</a>.</p>
        </div>
        <div class="actions">
          <button type="button" class="btn btn-secondary" data-testid="consent-deny" (click)="analytics.setConsent('denied')">Reddet</button>
          <button type="button" class="btn btn-primary" data-testid="consent-accept" (click)="analytics.setConsent('granted')">Kabul et</button>
        </div>
      </section>
    }`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`
    .consent { position: fixed; z-index: 60; left: 1rem; right: 1rem; bottom: calc(1rem + env(safe-area-inset-bottom)); max-width: 46rem; margin: 0 auto;
      display: flex; gap: 1rem; align-items: flex-end; justify-content: space-between; flex-wrap: wrap; padding: 1rem 1.1rem;
      background: var(--c-surface); color: var(--c-text); border: 1px solid var(--c-border); font-size: .9rem; line-height: 1.5;
      box-shadow: 0 18px 40px color-mix(in srgb, var(--c-text) 18%, transparent); }
    h2 { margin: 0 0 .3rem; font-size: 1rem; }
    p { max-width: 34rem; color: var(--c-text-2); } a { text-decoration: underline; }
    .actions { display: flex; gap: .5rem; }
  `]
})
export class CookieConsentComponent {
  readonly analytics = inject(SiteAnalyticsService);
}
