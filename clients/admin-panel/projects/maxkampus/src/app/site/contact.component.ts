import { Component, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { SiteContactDetailsComponent } from '../../../../../src/app/shared/site-forms/site-contact-details.component';
import { SiteContactFormComponent } from '../../../../../src/app/shared/site-forms/site-contact-form.component';
import { MaxkampusApi, SiteEntry } from '../core/api';
import { Seo } from '../core/seo';

/** /iletisim: the shared contact form (28.11.2026); messages reach the admin panel (İletişim ve bülten › maxkampüs). */
@Component({
  selector: 'mk-contact',
  standalone: true,
  imports: [SiteContactFormComponent, SiteContactDetailsComponent],
  template: `
    <section class="mk-section"><div class="mk-wrap grid">
      <div>
        <h1>{{ page()?.title || 'İletişim' }}</h1>
        <p class="mk-lead">{{ page()?.subtitle || 'Kurumunuza uygun planı birlikte bulalım ya da sorunuzu yanıtlayalım.' }}</p>
        <p>{{ page()?.body || 'Mesajınıza bir iş günü içinde dönüyoruz. Hesabınız varsa sorunuzu panelden de gönderebilirsiniz.' }}</p>
        <app-site-contact-details site="maxkampus" />
      </div>
      <div class="mk-card">
        <app-site-contact-form site="maxkampus" kvkkLink="/yasal/kvkk" />
      </div>
    </div></section>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(300px, 1fr)); gap: 40px; align-items: start; }
    h1 { margin: 0 0 12px; font-size: clamp(30px, 4vw, 40px); }
    .form { display: flex; flex-direction: column; gap: 14px; }
    .textarea { padding-top: 12px; min-height: 140px; resize: vertical; font: inherit; }
    .consent { align-items: flex-start; font-size: 14px; line-height: 1.5; } .consent input { flex: none; margin-top: 2px; }
    .small { margin: 0; font-size: 13px; }
  `
})
export class ContactComponent implements OnInit {
  private readonly api = inject(MaxkampusApi);
  private readonly seo = inject(Seo);
  readonly page = signal<SiteEntry | null>(null);

  async ngOnInit(): Promise<void> {
    this.seo.set({ title: 'İletişim', path: '/iletisim' });
    const page = await this.api.page('iletisim').catch(() => null);
    this.page.set(page);
    if (page) this.seo.set({ title: page.seoTitle || 'İletişim', description: page.seoDescription, path: '/iletisim' });
  }
}
