import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import DEFAULTS from './public-content.defaults.json';

/**
 * 28.11.2026: every text of the public pages comes from the admin panel (Site Yönetimi → Site içeriği). The built-in
 * texts below (the same file the service holds) are what prerendering writes and what shows when a section was never
 * saved or the service cannot be reached; the saved text replaces them field by field, so a missing or mistyped field
 * falls back to its built-in text instead of an empty page.
 */
export type PublicContent = typeof DEFAULTS;
export type LegalId = 'kvkk' | 'gizlilik' | 'kullanim' | 'cerez';
export const LEGAL_IDS: LegalId[] = ['kvkk', 'gizlilik', 'kullanim', 'cerez'];

/** Icons the admin panel offers (lucide names), so a saved name always draws. */
export const CONTENT_ICONS = ['repeat', 'file-spreadsheet', 'credit-card', 'bell-ring', 'percent', 'chart-column', 'megaphone', 'shield-check', 'scale',
  'smartphone', 'briefcase', 'house', 'building', 'building-complex', 'layers', 'wallet', 'users', 'receipt', 'landmark', 'calendar', 'mail',
  'message-circle', 'lock', 'sparkles', 'headset', 'circle-check', 'clock', 'star', 'zap', 'globe', 'file-text'];
export const CONTENT_COLORS = ['m-finance', 'm-payment', 'm-notice', 'm-ticket', 'm-report', 'm-announce', 'm-structure', 'm-member'];

@Injectable({ providedIn: 'root' })
export class ContentService {
  private readonly http = inject(HttpClient);
  private readonly saved = signal<unknown>(null);
  private loading = false;

  readonly content = computed(() => merge(DEFAULTS, this.saved()) as PublicContent);

  load(): void {
    if (this.loading) return;
    this.loading = true;
    this.http.get<unknown>('/api/site-management/v1/public/content').subscribe({
      next: c => this.saved.set(c),
      error: () => (this.loading = false)
    });
  }

  icon(name: string, fallback = 'sparkles'): string { return CONTENT_ICONS.includes(name) ? name : fallback; }
  color(name: string, fallback = 'm-finance'): string { return CONTENT_COLORS.includes(name) ? name : fallback; }
}

/** The saved value where it has the built-in value's kind; list items take the first built-in item's fields. */
export function merge(template: unknown, value: unknown): unknown {
  if (Array.isArray(template)) {
    if (!Array.isArray(value)) return template;
    const item = template[0];
    return item === undefined ? template : value.map(v => merge(item, v));
  }
  if (template !== null && typeof template === 'object') {
    const source = value !== null && typeof value === 'object' && !Array.isArray(value) ? value as Record<string, unknown> : {};
    const result: Record<string, unknown> = {};
    for (const [key, t] of Object.entries(template as Record<string, unknown>)) result[key] = key in source ? merge(t, source[key]) : t;
    return result;
  }
  return typeof value === typeof template ? value : template;
}
