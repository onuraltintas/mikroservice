import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

/**
 * The four sites' shared contact form and newsletter (site-service, 28.11.2026). eduivme.com, maxkoc.com and
 * maxkampus.com use these pieces; masterhizliokuma.com has the same flow in its own app.
 */
export type FormSite = 'eduivme' | 'maxkampus' | 'maxkoc' | 'masterhizliokuma';

export const FORM_SITE_NAMES: Readonly<Record<FormSite, string>> = {
  eduivme: 'eduivme', maxkampus: 'maxkampüs', maxkoc: 'maxkoç', masterhizliokuma: 'Master Hızlı Okuma'
};

export interface ContactBody {
  name: string;
  organization: string | null;
  email: string;
  phone: string | null;
  message: string;
  consent: boolean;
  captchaToken: string | null;
  /** Hidden from people; a robot that fills it is answered like everyone else and nothing is kept. */
  website: string;
}

export interface NewsletterTerms {
  available: boolean;
  privacyVersion: number | null;
  consentVersion: number | null;
  consentSlug: string;
}

/** What a site's contact page shows (29.11.2026); an empty field stays off the page. */
export interface SiteContactDetails {
  email: string | null;
  phone: string | null;
  address: string | null;
  workingHours: string | null;
  mapUrl: string | null;
}

export interface SubscribeBody {
  email: string;
  consent: boolean;
  captchaToken: string | null;
  source: string;
  privacyVersion: number | null;
  consentVersion: number | null;
  website: string;
}

@Injectable({ providedIn: 'root' })
export class SiteFormsApi {
  private readonly http = inject(HttpClient);

  private base(site: FormSite): string { return `/api/site/sites/${site}`; }

  contact(site: FormSite, body: ContactBody): Promise<void> {
    return firstValueFrom(this.http.post<void>(`${this.base(site)}/contact`, body));
  }

  contactDetails(site: FormSite): Promise<SiteContactDetails> {
    return firstValueFrom(this.http.get<SiteContactDetails>(`${this.base(site)}/contact-details`));
  }

  terms(site: FormSite): Promise<NewsletterTerms> {
    return firstValueFrom(this.http.get<NewsletterTerms>(`${this.base(site)}/newsletter/terms`));
  }

  subscribe(site: FormSite, body: SubscribeBody): Promise<void> {
    return firstValueFrom(this.http.post<void>(`${this.base(site)}/newsletter`, body));
  }

  confirm(site: FormSite, token: string): Promise<void> {
    return firstValueFrom(this.http.post<void>(`${this.base(site)}/newsletter/confirm`, { token }));
  }

  unsubscribe(site: FormSite, token: string): Promise<void> {
    return firstValueFrom(this.http.post<void>(`${this.base(site)}/newsletter/unsubscribe`, { token }));
  }
}

/** The message the service gave, or the fallback in the page's own words. */
export function siteProblemText(error: unknown, fallback: string): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 0) return 'Bağlantı kurulamadı. İnternet bağlantınızı kontrol edip yeniden deneyin.';
    if (error.status === 429) return 'Çok sık denediniz. Birkaç dakika sonra yeniden deneyin.';
    const body = error.error as { detail?: unknown; message?: unknown } | null;
    for (const value of [body?.detail, body?.message]) {
      if (typeof value === 'string' && value.trim()) return value;
    }
  }
  return fallback;
}

/** Field errors of a validation problem, by field name in lower camel case. */
export function siteFieldErrors(error: unknown): Record<string, string> {
  const errors = error instanceof HttpErrorResponse ? (error.error as { errors?: Record<string, unknown> } | null)?.errors : null;
  const result: Record<string, string> = {};
  if (errors && typeof errors === 'object') {
    for (const [key, value] of Object.entries(errors)) {
      const text = Array.isArray(value) ? String(value[0] ?? '') : String(value ?? '');
      if (text) result[key.charAt(0).toLowerCase() + key.slice(1)] = text;
    }
  }
  return result;
}

/** The link token of a confirmation or leaving page: `token` (all e-mails since 28.11.2026) or `t` (maxkampüs before). */
export function linkToken(query: { get(name: string): string | null }): string | null {
  const value = (query.get('token') ?? query.get('t') ?? '').trim();
  return /^[A-Za-z0-9_-]{20,128}$/.test(value) ? value : null;
}

/** A tel: address from a written number: digits only, with a leading + kept. */
export function telHref(phone: string): string {
  const trimmed = phone.trim();
  return 'tel:' + (trimmed.startsWith('+') ? '+' : '') + trimmed.replace(/\D/g, '');
}

/** Only https map links are opened; anything else is not shown as a link. */
export function safeMapUrl(url: string | null): string | null {
  if (!url) return null;
  try { return new URL(url).protocol === 'https:' ? url : null; } catch { return null; }
}
