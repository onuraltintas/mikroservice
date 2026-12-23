import { Component, computed, effect, inject, input, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CompanyService } from '../../core/company.service';
import { ContentService, LEGAL_IDS, LegalId } from '../../core/content.service';
import { SeoService } from '../../core/seo.service';

/**
 * The legal texts, edited in the admin panel (Site Yönetimi → Site içeriği → Yasal metinler; 28.11.2026). The built-in
 * drafts were prepared for OnAl Yazılım and are to be reviewed by the company's legal adviser. {legal}, {email} and
 * {domain} are filled from the company details.
 */
@Component({
  selector: 'app-legal',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <article class="max-w-3xl mx-auto px-4 py-14 stack page">
      @if (doc(); as d) {
        <h1>{{ d.title }}</h1>
        @if (d.updated) { <p class="muted text-sm">Son güncelleme: {{ d.updated }}</p> }
        @for (s of d.sections; track $index) {
          <section class="stack gap-2 mt-4">@if (s.heading) { <h2>{{ s.heading }}</h2> }@for (p of s.paragraphs; track $index) { <p class="text-2 leading-relaxed">{{ fill(p) }}</p> }</section>
        }
      } @else {
        <h1>Belge bulunamadı</h1><a routerLink="/">Ana sayfa</a>
      }
    </article>
  `
})
export class LegalPage {
  private readonly company = inject(CompanyService);
  private readonly content = inject(ContentService);
  private readonly seo = inject(SeoService);
  readonly docId = input<string>('', { alias: 'doc' });
  readonly doc = computed(() => {
    const id = this.docId() as LegalId;
    return LEGAL_IDS.includes(id) ? this.content.content()[`legal.${id}`] : null;
  });

  constructor() {
    this.company.load();
    this.content.load();
    // Moving from one legal text to another reuses this page: title, description and canonical follow the document.
    effect(() => {
      const id = this.docId();
      const doc = this.doc();
      this.seo.set({ title: doc?.title ?? 'Belge bulunamadı', description: doc?.description ?? null, path: `/yasal/${id}`, index: !!doc });
    });
  }

  fill(p: string): string {
    const c = this.company.info();
    return p.replaceAll('{legal}', c?.legalName ?? 'OnAl Yazılım Otomasyon Eğitim ve Danışmanlık Ltd. Şti.')
      .replaceAll('{email}', c?.email ?? 'info@onalotomasyon.com').replaceAll('{domain}', c?.domain ?? 'onalsitetakip.com');
  }
}
