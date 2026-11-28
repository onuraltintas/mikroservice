import { DOCUMENT } from '@angular/common';
import { Injectable, inject } from '@angular/core';
import { Meta, Title } from '@angular/platform-browser';
import { ActivatedRouteSnapshot, NavigationEnd, Router } from '@angular/router';
import { filter } from 'rxjs';

export const SITE_ORIGIN = 'https://onalsitetakip.com';
export const SITE_NAME = 'OnAl Site Takip';
const DEFAULT_DESCRIPTION = 'Apartman ve site yönetimi: aidat ve borçlandırma, tahsilat ve makbuz, banka ekstresi eşleştirme, kartla ödeme, '
  + 'duyuru ve bildirimler, denetim raporları. Yönetici, malik ve kiracı için web ve mobil.';
const DEFAULT_IMAGE = `${SITE_ORIGIN}/brand/onal-site-takip-og.png`;

/**
 * Route data for a public page: `data: { seo: { description, index: true, jsonLd } }`. Every other page is noindex.
 * `own: true`: the page writes its tags itself (legal texts, whose title depends on the document).
 */
export interface SeoData { description?: string; index?: boolean; jsonLd?: object | object[]; own?: boolean; }

export interface SeoPage { title?: string; description?: string | null; path: string; index: boolean; jsonLd?: object | object[] | null; }

/**
 * 28.11.2026: search and link-preview tags of onalsitetakip.com, set on every navigation. Only the public pages
 * (home, prices, contact, legal texts) are indexed; sign-in, invitations and /panel are noindex (robots.txt also
 * keeps crawlers out of them). A page may call {@link set} itself (legal texts) or add structured data.
 */
@Injectable({ providedIn: 'root' })
export class SeoService {
  private readonly title = inject(Title);
  private readonly meta = inject(Meta);
  private readonly document = inject(DOCUMENT);
  private readonly router = inject(Router);
  private started = false;

  start(): void {
    if (this.started) return;
    this.started = true;
    this.router.events.pipe(filter((e): e is NavigationEnd => e instanceof NavigationEnd)).subscribe(e => {
      let route: ActivatedRouteSnapshot = this.router.routerState.snapshot.root;
      while (route.firstChild) route = route.firstChild;
      const seo = (route.data['seo'] ?? {}) as SeoData;
      if (seo.own) return;
      this.set({ path: e.urlAfterRedirects, description: seo.description, index: seo.index === true, jsonLd: seo.jsonLd ?? null }, false);
    });
  }

  /** @param setTitle false when the router's TitleStrategy already wrote the route's title. */
  set(page: SeoPage, setTitle = true): void {
    const path = SeoService.cleanPath(page.path);
    const title = page.title ? (page.title.includes(SITE_NAME) ? page.title : `${page.title} — ${SITE_NAME}`) : this.title.getTitle();
    if (setTitle && page.title) this.title.setTitle(title);
    const description = (page.description ?? '').trim() || DEFAULT_DESCRIPTION;
    const url = SITE_ORIGIN + path;
    this.meta.updateTag({ name: 'description', content: description });
    this.meta.updateTag({ name: 'robots', content: page.index ? 'index, follow, max-image-preview:large' : 'noindex, nofollow' });
    this.meta.updateTag({ property: 'og:title', content: title });
    this.meta.updateTag({ property: 'og:description', content: description });
    this.meta.updateTag({ property: 'og:url', content: url });
    this.meta.updateTag({ property: 'og:type', content: 'website' });
    this.meta.updateTag({ property: 'og:site_name', content: SITE_NAME });
    this.meta.updateTag({ property: 'og:locale', content: 'tr_TR' });
    this.meta.updateTag({ property: 'og:image', content: DEFAULT_IMAGE });
    this.meta.updateTag({ name: 'twitter:card', content: 'summary_large_image' });
    this.meta.updateTag({ name: 'twitter:title', content: title });
    this.meta.updateTag({ name: 'twitter:description', content: description });
    this.meta.updateTag({ name: 'twitter:image', content: DEFAULT_IMAGE });
    let link = this.document.head.querySelector<HTMLLinkElement>('link[rel="canonical"]');
    // A page kept out of search results names no canonical address.
    if (!page.index) {
      link?.remove();
      this.setJsonLd(page.jsonLd ?? null);
      return;
    }
    if (!link) {
      link = this.document.createElement('link');
      link.rel = 'canonical';
      this.document.head.appendChild(link);
    }
    link.href = url;
    this.setJsonLd(page.jsonLd ?? null);
  }

  /** Structured data of the current page (data blocks are not run as script, so the page's CSP is unaffected). */
  setJsonLd(data: object | object[] | null): void {
    this.document.head.querySelectorAll('script[data-seo="page"]').forEach(node => node.remove());
    if (!data) return;
    const script = this.document.createElement('script');
    script.type = 'application/ld+json';
    script.setAttribute('data-seo', 'page');
    script.textContent = JSON.stringify(data).replace(/</g, '\\u003c');
    this.document.head.appendChild(script);
  }

  /** The address without query and fragment, and without a trailing slash (the home page is "/"). */
  static cleanPath(path: string): string {
    const bare = (path || '/').split(/[?#]/)[0] || '/';
    return bare.length > 1 ? bare.replace(/\/+$/, '') : '/';
  }
}
