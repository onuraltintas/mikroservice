import { Component, computed, input, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';

/** Field names shown to the admin (the content files use English keys). */
const LABELS: Record<string, string> = {
  enabled: 'Bandı göster', text: 'Metin', linkText: 'Bağlantı metni', linkUrl: 'Bağlantı adresi (/sayfa ya da https://…)', tone: 'Renk tonu',
  badge: 'Üst etiket', titleStart: 'Başlık — başı', titleHighlight: 'Başlık — vurgulu kısım', titleEnd: 'Başlık — sonu',
  primaryCta: 'Birinci düğme', secondaryCta: 'İkinci düğme', trust: 'Güven maddeleri', icon: 'Simge', title: 'Başlık', items: 'Öğeler',
  color: 'Renk', points: 'Maddeler', primary: 'Birinci düğme', secondary: 'İkinci düğme', tiers: 'Planlar', name: 'Ad', units: 'Daire aralığı',
  popular: 'Öne çıkan plan', includedTitle: '“Her planda” başlığı', included: 'Her planda olanlar', faqTitle: 'SSS başlığı', faq: 'Sorular',
  q: 'Soru', a: 'Yanıt', sentTitle: 'Gönderildi başlığı', sentText: 'Gönderildi metni', home: 'Ana sayfa', pricing: 'Fiyatlar', contact: 'İletişim',
  description: 'Açıklama', updated: 'Son güncelleme (gg.aa.yyyy)', sections: 'Bölümler', heading: 'Bölüm başlığı', paragraphs: 'Paragraflar'
};

export const CONTENT_ICONS: { value: string; label: string }[] = [
  ['repeat', 'Tekrar'], ['file-spreadsheet', 'Tablo'], ['credit-card', 'Kart'], ['bell-ring', 'Zil'], ['percent', 'Yüzde'], ['chart-column', 'Grafik'],
  ['megaphone', 'Megafon'], ['shield-check', 'Kalkan'], ['scale', 'Terazi'], ['smartphone', 'Telefon'], ['briefcase', 'Çanta'], ['house', 'Ev'],
  ['building', 'Bina'], ['building-complex', 'Site'], ['layers', 'Katmanlar'], ['wallet', 'Cüzdan'], ['users', 'Kişiler'], ['receipt', 'Makbuz'],
  ['landmark', 'Banka'], ['calendar', 'Takvim'], ['mail', 'E-posta'], ['message-circle', 'Mesaj'], ['lock', 'Kilit'], ['sparkles', 'Parıltı'],
  ['headset', 'Destek'], ['circle-check', 'Onay'], ['clock', 'Saat'], ['star', 'Yıldız'], ['zap', 'Şimşek'], ['globe', 'Dünya'], ['file-text', 'Belge']
].map(([value, label]) => ({ value, label }));

export const CONTENT_COLORS = [
  ['m-finance', 'Yeşil (finans)'], ['m-payment', 'Mavi (ödeme)'], ['m-notice', 'Turuncu (bildirim)'], ['m-ticket', 'Kırmızı (talep)'],
  ['m-report', 'Mor (rapor)'], ['m-announce', 'Pembe (duyuru)'], ['m-structure', 'Gri (yapı)'], ['m-member', 'Turkuaz (üye)']
].map(([value, label]) => ({ value, label }));

type Json = string | number | boolean | null | Json[] | { [k: string]: Json };

/**
 * 28.11.2026: one field of a site content section, drawn from the built-in content's shape: text, on/off, icon or colour
 * choice, a list whose items can be added, removed and moved, or a group of fields. It edits `holder[name]` in place.
 */
@Component({
  selector: 'app-content-field',
  standalone: true,
  imports: [FormsModule],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    @let v = holder()[name()];
    @let t = template();
    @if (isArray(t)) {
      <fieldset class="space-y-2 p-3 rounded-xl border" style="border-color: var(--ui-border);">
        <legend class="text-xs font-bold muted px-1">{{ label() }} ({{ asArray(v).length }})</legend>
        @for (item of asArray(v); track $index; let i = $index) {
          <div class="flex gap-2 items-start">
            <div class="flex-1 min-w-0">
              <app-content-field [holder]="asHolder(v)" [name]="i" [template]="asArray(t)[0]" [label]="itemLabel(i)" [path]="path() + '.' + i" />
            </div>
            <div class="flex flex-col gap-1 shrink-0">
              <button type="button" class="secondary" (click)="move(i, -1)" [disabled]="i === 0" [attr.aria-label]="itemLabel(i) + ' yukarı'">↑</button>
              <button type="button" class="secondary" (click)="move(i, 1)" [disabled]="i === asArray(v).length - 1" [attr.aria-label]="itemLabel(i) + ' aşağı'">↓</button>
              <button type="button" class="secondary" (click)="remove(i)" [attr.aria-label]="itemLabel(i) + ' sil'">Sil</button>
            </div>
          </div>
        }
        <button type="button" class="secondary" (click)="add()">+ Ekle</button>
      </fieldset>
    } @else if (isObject(t)) {
      <fieldset class="space-y-3 p-3 rounded-xl border" style="border-color: var(--ui-border);">
        @if (label()) { <legend class="text-xs font-bold muted px-1">{{ label() }}</legend> }
        <div class="grid grid-cols-1 md:grid-cols-2 gap-3">
          @for (k of keys(t); track k) {
            <div [class.md:col-span-2]="wide(asObject(t)[k])">
              <app-content-field [holder]="asHolder(v)" [name]="k" [template]="asObject(t)[k]" [label]="labelOf(k)" [path]="path() + '.' + k" />
            </div>
          }
        </div>
      </fieldset>
    } @else if (isBool(t)) {
      <label class="flex items-center gap-2 text-sm font-semibold"><input type="checkbox" [id]="path()" [ngModel]="v" (ngModelChange)="set($event)" />{{ label() }}</label>
    } @else if (name() === 'icon') {
      <label class="block space-y-1"><span class="text-xs font-bold muted">{{ label() }}</span>
        <select class="w-full p-2 rounded-lg border" [id]="path()" [ngModel]="v" (ngModelChange)="set($event)">@for (o of icons; track o.value) { <option [value]="o.value">{{ o.label }} ({{ o.value }})</option> }</select></label>
    } @else if (name() === 'color') {
      <label class="block space-y-1"><span class="text-xs font-bold muted">{{ label() }}</span>
        <select class="w-full p-2 rounded-lg border" [id]="path()" [ngModel]="v" (ngModelChange)="set($event)">@for (o of colors; track o.value) { <option [value]="o.value">{{ o.label }}</option> }</select></label>
    } @else if (name() === 'tone') {
      <label class="block space-y-1"><span class="text-xs font-bold muted">{{ label() }}</span>
        <select class="w-full p-2 rounded-lg border" [id]="path()" [ngModel]="v" (ngModelChange)="set($event)"><option value="brand">Marka rengi</option><option value="warning">Uyarı (sarı)</option></select></label>
    } @else if (long()) {
      <label class="block space-y-1"><span class="text-xs font-bold muted">{{ label() }}</span>
        <textarea class="w-full p-2 rounded-lg border" rows="3" maxlength="5000" [id]="path()" [ngModel]="v" (ngModelChange)="set($event)"></textarea></label>
    } @else {
      <label class="block space-y-1"><span class="text-xs font-bold muted">{{ label() }}</span>
        <input class="w-full p-2 rounded-lg border" maxlength="5000" [id]="path()" [ngModel]="v" (ngModelChange)="set($event)" /></label>
    }
  `
})
export class ContentFieldComponent {
  readonly holder = input.required<Record<string | number, Json>>();
  readonly name = input.required<string | number>();
  readonly template = input.required<Json>();
  readonly label = input('');
  readonly path = input('c');
  readonly icons = CONTENT_ICONS;
  readonly colors = CONTENT_COLORS;

  /** A text whose built-in value is long, or a paragraph, answer or description, gets a text area. */
  readonly long = computed(() => {
    const t = this.template();
    const n = String(this.name());
    return typeof t === 'string' && (t.length > 90 || ['text', 'a', 'description'].includes(n) || /^\d+$/.test(n) && t.length > 60);
  });

  isArray(v: Json): boolean { return Array.isArray(v); }
  isBool(v: Json): boolean { return typeof v === 'boolean'; }
  isObject(v: Json): boolean { return v !== null && typeof v === 'object' && !Array.isArray(v); }
  asArray(v: Json): Json[] { return Array.isArray(v) ? v : []; }
  asObject(v: Json): Record<string, Json> { return v as Record<string, Json>; }
  asHolder(v: Json): Record<string | number, Json> { return v as unknown as Record<string | number, Json>; }
  keys(v: Json): string[] { return Object.keys(v as object); }
  labelOf(k: string): string { return LABELS[k] ?? k; }
  itemLabel(i: number): string { return `${i + 1}.`; }
  wide(t: Json): boolean { return Array.isArray(t) || (t !== null && typeof t === 'object') || (typeof t === 'string' && t.length > 90); }

  set(value: Json): void { this.holder()[this.name()] = value; }

  add(): void {
    const list = this.ensureList();
    const first = this.asArray(this.template())[0];
    list.push(blank(first ?? ''));
  }
  remove(i: number): void { this.ensureList().splice(i, 1); }
  move(i: number, by: number): void {
    const list = this.ensureList();
    const j = i + by;
    if (j < 0 || j >= list.length) return;
    [list[i], list[j]] = [list[j], list[i]];
  }

  private ensureList(): Json[] {
    const h = this.holder();
    if (!Array.isArray(h[this.name()])) h[this.name()] = [];
    return h[this.name()] as Json[];
  }
}

/** An empty item of the built-in item's shape (icons and colours keep the first choice so they draw). */
export function blank(t: Json, key = ''): Json {
  if (Array.isArray(t)) return [];
  if (t !== null && typeof t === 'object') return Object.fromEntries(Object.entries(t).map(([k, v]) => [k, blank(v, k)]));
  if (typeof t === 'boolean') return false;
  if (typeof t === 'number') return 0;
  return key === 'icon' || key === 'color' ? t : '';
}
