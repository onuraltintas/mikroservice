import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../environments/environment';

/** An entry of maxogren.eduivme.com's home page as site-service publishes it (11.12.2026). */
export interface SiteEntry {
  id: string; kind: string; slug: string | null; title: string; subtitle: string | null; body: string; highlights: string[];
  icon: string | null; linkLabel: string | null; linkUrl: string | null; secondaryLinkLabel: string | null; secondaryLinkUrl: string | null;
  imageUrl?: string | null; imageAlt?: string | null; seoTitle: string | null; seoDescription: string | null; category?: string | null;
}
export interface SiteHome {
  site: SiteEntry | null; hero: SiteEntry | null; sections: SiteEntry[]; features: SiteEntry[]; steps: SiteEntry[];
  audiences: SiteEntry[]; faqs: SiteEntry[]; menus: SiteEntry[];
}

/** Stroke icons (24 px grid) the admin picks by name; the same set as eduivme.com. */
export const SITE_ICONS: Record<string, string> = {
  calendar: 'M8 3v3M16 3v3M4 9h16M5 5h14a1 1 0 0 1 1 1v13a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1z',
  check: 'M5 12.5l4.5 4.5L19 7.5',
  assignment: 'M7 3h7l5 5v13H7zM14 3v5h5M10 13h6M10 17h6',
  payment: 'M3 7h18v10H3zM3 11h18M7 15h3',
  building: 'M4 20V8l8-4 8 4v12M9 20v-6h6v6',
  person: 'M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM4 21a8 8 0 0 1 16 0',
  chart: 'M4 20V10M10 20V4M16 20v-8M22 20H2',
  book: 'M4 5a2 2 0 0 1 2-2h13v16H6a2 2 0 0 0-2 2zM4 19V5M8 7h7',
  clock: 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM12 7v5l3 2',
  chat: 'M21 12a8 8 0 0 1-11.6 7.1L4 20l1-4.4A8 8 0 1 1 21 12z',
  star: 'M12 3l2.7 5.6 6.1.9-4.4 4.3 1 6.1L12 17l-5.4 2.9 1-6.1-4.4-4.3 6.1-.9z',
  shield: 'M12 3l8 3v6c0 4.5-3.4 8.3-8 9-4.6-.7-8-4.5-8-9V6z',
  users: 'M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM2 21a7 7 0 0 1 14 0M16 3.5a4 4 0 0 1 0 7M22 21a7 7 0 0 0-4-6.3',
  target: 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM12 17a5 5 0 1 0 0-10 5 5 0 0 0 0 10zM12 13a1 1 0 1 0 0-2 1 1 0 0 0 0 2z',
  bolt: 'M13 2L4 14h7l-1 8 9-12h-7z',
  school: 'M2 9l10-5 10 5-10 5zM6 11v5c3 2.5 9 2.5 12 0v-5M22 9v6',
  mail: 'M3 5h18v14H3zM3 7l9 6 9-6'
};

/** A link the admin wrote: a path inside maxöğren, an anchor on the page, or an https address. */
export type SiteLink = { kind: 'route'; path: string; fragment?: string } | { kind: 'anchor'; fragment: string } | { kind: 'external'; href: string };
export function siteLink(url: string | null | undefined): SiteLink | null {
  if (!url) return null;
  if (url.startsWith('#')) return { kind: 'anchor', fragment: url.slice(1) };
  if (url.startsWith('/#')) return { kind: 'anchor', fragment: url.slice(2) };
  if (url.startsWith('/') && !url.startsWith('//')) return { kind: 'route', path: url };
  return /^https:\/\//.test(url) ? { kind: 'external', href: url } : null;
}

@Injectable({ providedIn: 'root' })
export class SiteApi {
  private readonly http = inject(HttpClient);
  home(): Observable<SiteHome> { return this.http.get<SiteHome>(`${environment.apiUrl}/site/sites/maxogren/home`); }
}
