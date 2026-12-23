import { DatePipe } from '@angular/common';
import { Component, OnInit, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { finalize } from 'rxjs';
import { ToasterService } from '../../core/services/toaster.service';
import { ContentFieldComponent } from './content-field.component';
import { SiteContentSection, SiteManagementAdminService } from './site-management-admin.service';

const SITE = 'https://onalsitetakip.com';

/** Where each section shows, for the "Sitede gör" link. */
function pageOf(key: string): string {
  if (key.startsWith('legal.')) return `${SITE}/yasal/${key.slice(6)}`;
  if (key === 'pricing') return `${SITE}/fiyatlar`;
  if (key === 'contact') return `${SITE}/iletisim`;
  return `${SITE}/`;
}

/**
 * 28.11.2026: every text of onalsitetakip.com. A section shows its built-in text until it is saved here; "Varsayılana
 * dön" brings the built-in text back. A save shows on the site at the next page load.
 */
@Component({
  selector: 'app-site-content-editor',
  standalone: true,
  imports: [ContentFieldComponent, DatePipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="grid grid-cols-1 lg:grid-cols-[18rem_1fr] gap-6 items-start">
      <nav class="ui-card p-3 space-y-3" aria-label="Site içeriği bölümleri">
        @for (g of groups(); track g.name) {
          <div class="space-y-1">
            <p class="text-xs font-bold uppercase tracking-wider muted px-2">{{ g.name }}</p>
            @for (s of g.sections; track s.key) {
              <button type="button" class="w-full text-left" [class]="selected()?.key === s.key ? 'primary' : 'secondary'" (click)="select(s)">
                {{ s.label }} @if (s.isCustomized) { <span class="text-xs">· düzenlendi</span> }
              </button>
            }
          </div>
        } @empty {
          <p class="muted text-sm p-2">{{ loading() ? 'Yükleniyor…' : 'Bölüm bulunamadı.' }}</p>
        }
      </nav>

      @if (selected(); as s) {
        <form class="ui-card p-5 space-y-4" (submit)="$event.preventDefault(); save()">
          <div class="flex flex-wrap items-start justify-between gap-3">
            <div>
              <h2 class="ui-card-title">{{ s.group }} · {{ s.label }}</h2>
              <p class="text-xs muted">
                @if (s.isCustomized) { Son kayıt: {{ s.updatedAtUtc | date: 'dd.MM.yyyy HH:mm' }} } @else { Sitede yerleşik metin görünüyor. }
                @if (s.key.startsWith('legal.')) { · Metinde {{ '{' }}legal{{ '}' }}, {{ '{' }}email{{ '}' }} ve {{ '{' }}domain{{ '}' }} şirket bilgilerinden doldurulur. }
              </p>
            </div>
            <a class="secondary" [href]="link(s)" target="_blank" rel="noopener">Sitede gör ↗</a>
          </div>

          <app-content-field [holder]="$any(holder)" name="root" [template]="$any(s.defaultContent)" label="" [path]="s.key" />

          <div class="ui-actions flex-wrap">
            @if (confirmReset()) {
              <span class="text-sm">Yerleşik metne dönülsün mü? Bu bölümdeki kayıtlı değişiklikler silinir.</span>
              <button type="button" class="secondary" (click)="confirmReset.set(false)">Vazgeç</button>
              <button type="button" class="primary" (click)="reset()" [disabled]="busy()">Evet, varsayılana dön</button>
            } @else {
              @if (s.isCustomized) { <button type="button" class="secondary" (click)="confirmReset.set(true)" [disabled]="busy()">Varsayılana dön</button> }
              <button type="button" class="secondary" (click)="select(s)" [disabled]="busy()">Değişiklikleri geri al</button>
              <button type="submit" class="primary" [disabled]="busy()">{{ busy() ? 'Kaydediliyor…' : 'Kaydet ve yayınla' }}</button>
            }
          </div>
        </form>
      } @else {
        <div class="ui-card p-5"><p class="muted">Soldan bir bölüm seçin.</p></div>
      }
    </div>
  `
})
export class SiteContentEditorComponent implements OnInit {
  private readonly service = inject(SiteManagementAdminService);
  private readonly toaster = inject(ToasterService);

  readonly sections = signal<SiteContentSection[]>([]);
  readonly selected = signal<SiteContentSection | null>(null);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly confirmReset = signal(false);
  /** The draft being edited: `holder.root` (the field component edits it in place). */
  holder: Record<string, unknown> = { root: {} };

  readonly groups = computed(() => {
    const out: { name: string; sections: SiteContentSection[] }[] = [];
    for (const s of this.sections()) {
      let g = out.find(x => x.name === s.group);
      if (!g) out.push(g = { name: s.group, sections: [] });
      g.sections.push(s);
    }
    return out;
  });

  ngOnInit(): void { this.load(); }

  load(): void {
    this.loading.set(true);
    this.service.getContent().pipe(finalize(() => this.loading.set(false))).subscribe({
      next: list => {
        this.sections.set(list);
        const keep = this.selected() && list.find(s => s.key === this.selected()!.key);
        this.select(keep || list[0] || null);
      },
      error: err => this.toaster.error(message(err, 'Site içeriği yüklenemedi.'))
    });
  }

  select(s: SiteContentSection | null): void {
    this.confirmReset.set(false);
    this.selected.set(s);
    this.holder = { root: s ? structuredClone(s.content) : {} };
  }

  link(s: SiteContentSection): string { return pageOf(s.key); }

  save(): void {
    const s = this.selected();
    if (!s || this.busy()) return;
    this.busy.set(true);
    this.service.saveContent(s.key, this.holder['root'] as Record<string, unknown>).pipe(finalize(() => this.busy.set(false))).subscribe({
      next: saved => { this.replace(saved); this.toaster.success(`${s.label} kaydedildi; sitede sayfa yenilenince görünür.`); },
      error: err => this.toaster.error(message(err, `${s.label} kaydedilemedi.`))
    });
  }

  reset(): void {
    const s = this.selected();
    if (!s || this.busy()) return;
    this.busy.set(true);
    this.service.resetContent(s.key).pipe(finalize(() => this.busy.set(false))).subscribe({
      next: saved => { this.replace(saved); this.toaster.success(`${s.label} yerleşik metne döndü.`); },
      error: err => this.toaster.error(message(err, `${s.label} varsayılana döndürülemedi.`))
    });
  }

  private replace(saved: SiteContentSection): void {
    this.sections.update(list => list.map(x => (x.key === saved.key ? saved : x)));
    this.select(saved);
  }
}

function message(err: unknown, fallback: string): string {
  const text = (err as { error?: { message?: unknown } } | null)?.error?.message;
  return typeof text === 'string' && text.trim() ? text : fallback;
}
