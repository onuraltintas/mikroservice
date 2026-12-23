import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { LegislationArticle, LegislationDocument, LegislationSummary } from '../../core/models';
import { errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { EmptyStateComponent } from '../../ui/empty-state.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { Hit, articleKeyFromQuery, highlight, search, searchTerms } from './legislation-search';

/**
 * 21.12.2026: the legislation (mevzuat) page: the condominium law, by section, with search ("vekalet", "yeter sayı")
 * and article jumps ("31", "md 31", "ek 1"). A link with ?madde=31 opens that article.
 */
@Component({
  selector: 'app-legislation',
  imports: [NgTemplateOutlet, FormsModule, LucideDynamicIcon, PageHeaderComponent, EmptyStateComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page">
      <app-page-header title="Mevzuat" [subtitle]="subtitle()" icon="book-open" module="m-report" />
      @if (docs().length > 1) {
        <div class="row flex-wrap gap-2">
          @for (d of docs(); track d.id) {
            <button type="button" class="btn btn-sm" [class.btn-primary]="d.id === doc()?.id" [class.btn-secondary]="d.id !== doc()?.id" (click)="open(d.id)">{{ d.title }}</button>
          }
        </div>
      }
      @if (error()) {
        <app-empty title="Mevzuat yüklenemedi" [text]="error()" icon="book-open" module="m-report" />
      } @else if (doc(); as d) {
        <div class="card card-pad stack gap-3 md:sticky md:top-2 z-10">
          <div class="row flex-wrap gap-3 items-end">
            <div class="field flex-1 min-w-56">
              <label for="lq">Ara</label>
              <input id="lq" class="input" type="search" [ngModel]="q()" (ngModelChange)="setQuery($event)"
                placeholder='Kelime ya da madde: "vekalet", "yeter sayı", "31", "ek 1"' />
            </div>
            @if (!q()) {
              <div class="field min-w-56">
                <label for="ls">Bölüme git</label>
                <select id="ls" class="input" (change)="goSection($any($event.target).value)">
                  <option value="">Bölüm seçin</option>
                  @for (s of d.sections; track $index) { <option [value]="$index">{{ s.title }}</option> }
                </select>
              </div>
            }
          </div>
          @if (q()) {
            <div class="row flex-wrap gap-2 items-center text-sm">
              @if (jump()) { <span><b>{{ jump()!.label }}</b> gösteriliyor.</span> }
              @else { <span><b>{{ hits().length }}</b> maddede bulundu.</span> }
              <button type="button" class="btn btn-ghost btn-sm" (click)="setQuery('')"><svg lucideIcon="x"></svg>Tüm metni göster</button>
            </div>
          }
        </div>

        @if (q()) {
          @if (jump(); as a) {
            <ng-container *ngTemplateOutlet="article; context: { $implicit: a }" />
          }
          @for (h of hits(); track h.article.key) {
            <p class="text-xs muted -mb-2">{{ h.section }}</p>
            <ng-container *ngTemplateOutlet="article; context: { $implicit: h.article }" />
          } @empty {
            @if (!jump()) { <app-empty title="Sonuç yok" text="Başka bir kelime ya da madde numarası deneyin." icon="search" module="m-report" /> }
          }
        } @else {
          @for (s of d.sections; track $index; let i = $index) {
            <section [id]="'bolum-' + i" class="stack gap-3 scroll-mt-40">
              <h2 class="text-lg font-semibold mt-4">{{ s.title }}</h2>
              @for (n of s.notes ?? []; track $index) { <p class="text-xs muted">Not: {{ n }}</p> }
              @for (a of s.articles; track a.key) { <ng-container *ngTemplateOutlet="article; context: { $implicit: a }" /> }
            </section>
          }
        }

        <p class="text-xs muted mt-4">
          Kaynak: <a class="underline" [href]="d.sourceUrl" target="_blank" rel="noopener">mevzuat.gov.tr</a>
          @if (d.officialGazette) { · {{ d.officialGazette }} } · Metin tarihi {{ dateText(d.retrievedAt) }}.
          Bu metin bilgi amaçlıdır; resmî ve güncel metin için kaynağa bakın.
        </p>
      } @else {
        <p class="muted">Yükleniyor…</p>
      }
    </div>

    <ng-template #article let-a>
      <article class="card card-pad stack gap-2" [id]="'madde-' + a.key">
        <div class="row gap-2 items-start">
          <div class="flex-1">
            <p class="font-semibold">{{ a.label }}</p>
            @if (a.heading) { <p class="text-sm muted">{{ a.heading }}</p> }
          </div>
          <button type="button" class="btn btn-ghost btn-sm" (click)="copyLink(a)" title="Maddenin bağlantısını kopyala" aria-label="Maddenin bağlantısını kopyala">
            <svg lucideIcon="copy"></svg>
          </button>
        </div>
        @for (p of a.paragraphs; track $index) {
          <p class="leading-relaxed">@for (part of parts(p); track $index) {@if (part.hit) {<mark>{{ part.text }}</mark>} @else {{{ part.text }}}}</p>
        }
        @for (n of a.notes ?? []; track $index) { <p class="text-xs muted">Dipnot: {{ n }}</p> }
      </article>
    </ng-template>
  `
})
export class LegislationPage {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  readonly docs = signal<LegislationSummary[]>([]);
  readonly doc = signal<LegislationDocument | null>(null);
  readonly error = signal<string | null>(null);
  readonly q = signal(this.route.snapshot.queryParamMap.get('madde') ?? '');

  readonly subtitle = computed(() => {
    const d = this.doc();
    return d ? `${d.title}${d.number ? ` (${d.number} sayılı)` : ''}` : 'Kat Mülkiyeti Kanunu';
  });
  private readonly articles = computed(() => this.doc()?.sections.flatMap(s => s.articles) ?? []);
  readonly jump = computed<LegislationArticle | null>(() => {
    const key = articleKeyFromQuery(this.q());
    return key ? this.articles().find(a => a.key === key) ?? null : null;
  });
  readonly hits = computed<Hit[]>(() => {
    const d = this.doc();
    return d && !this.jump() ? search(d, this.q()) : [];
  });
  private readonly terms = computed(() => (this.jump() ? [] : searchTerms(this.q())));

  constructor() {
    this.api.legislationList().subscribe({
      next: list => {
        this.docs.set(list);
        if (list.length) this.open(this.route.snapshot.queryParamMap.get('belge') ?? list[0].id);
        else this.error.set('Henüz mevzuat eklenmemiş.');
      },
      error: e => this.error.set(errorText(e))
    });
  }

  open(id: string): void {
    this.api.legislation(id).subscribe({ next: d => this.doc.set(d), error: e => this.error.set(errorText(e)) });
  }

  setQuery(value: string): void {
    this.q.set(value);
    if (!value && this.route.snapshot.queryParamMap.has('madde'))
      this.router.navigate([], { queryParams: { madde: null }, queryParamsHandling: 'merge', replaceUrl: true });
  }

  goSection(index: string): void {
    if (index !== '') document.getElementById(`bolum-${index}`)?.scrollIntoView({ behavior: 'smooth' });
  }

  parts(text: string) { return highlight(text, this.terms()); }

  copyLink(a: LegislationArticle): void {
    const d = this.doc();
    const url = `${location.origin}/panel/mevzuat?${d && this.docs()[0]?.id !== d.id ? `belge=${d.id}&` : ''}madde=${encodeURIComponent(a.key)}`;
    navigator.clipboard?.writeText(`${a.label} – ${url}`).then(() => this.toast.success('Bağlantı kopyalandı.'), () => this.toast.error('Kopyalanamadı.'));
  }

  dateText(iso: string): string { return iso.split('-').reverse().join('.'); }
}
