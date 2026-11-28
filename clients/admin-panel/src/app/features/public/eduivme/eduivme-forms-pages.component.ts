import { ChangeDetectionStrategy, Component, OnInit, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { SiteSeoService } from '../../../core/services/site-seo.service';
import { SiteContactFormComponent } from '../../../shared/site-forms/site-contact-form.component';
import { SiteNewsletterResultComponent } from '../../../shared/site-forms/site-newsletter-result.component';
import { EduivmeSiteLayoutComponent } from './eduivme-site-layout.component';

const PAGE_STYLES = `
  .form-page { padding: 72px 0 24px; }
  .form-page__inner { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1.1fr); gap: 48px; align-items: start;
    max-width: 1100px; margin: 0 auto; padding: 0 24px; box-sizing: border-box; }
  .form-page h1 { margin: 0 0 14px; color: var(--ds-text); font-size: clamp(32px, 4vw, 44px); font-weight: 700; letter-spacing: -0.02em; line-height: 1.1; }
  .form-page__lead { margin: 0 0 24px; color: var(--ds-muted); font-size: 18px; line-height: 1.6; }
  .form-page__steps { display: flex; flex-direction: column; gap: 12px; margin: 0; padding: 0; list-style: none; }
  .form-page__steps li { display: flex; gap: 12px; align-items: flex-start; color: var(--ds-text); line-height: 1.5; }
  .form-page__dot { flex: none; display: grid; place-items: center; width: 28px; height: 28px; border-radius: 50%; background: var(--ds-soft); color: var(--ds-primary); font-weight: 700; font-size: 14px; }
  .form-card { padding: 28px; border: 1px solid var(--ds-line); border-radius: 18px; background: var(--ds-surface); box-shadow: var(--ds-shadow-card, none); }
  .form-page--narrow .form-page__inner { grid-template-columns: minmax(0, 640px); justify-content: center; }
  @media (max-width: 860px) { .form-page { padding-top: 40px; } .form-page__inner { grid-template-columns: 1fr; gap: 28px; padding: 0 20px; } .form-card { padding: 20px; } }
`;

/** eduivme.com/iletisim (28.11.2026): the shared contact form; messages reach İletişim ve bülten › eduivme. */
@Component({
  selector: 'app-eduivme-contact-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [EduivmeSiteLayoutComponent, SiteContactFormComponent],
  template: `
    <app-eduivme-site-layout>
      <section class="form-page" aria-labelledby="contact-title">
        <div class="form-page__inner">
          <div>
            <h1 id="contact-title">Bize yazın</h1>
            <p class="form-page__lead">Ürünlerimiz, kurumunuza uygun kullanım ya da iş birliği hakkındaki sorularınızı yanıtlayalım.</p>
            <ol class="form-page__steps">
              <li><span class="form-page__dot" aria-hidden="true">1</span><span>Mesajınız ekibimize ulaşır; gönderdiğinizi gösteren bir e-posta alırsınız.</span></li>
              <li><span class="form-page__dot" aria-hidden="true">2</span><span>Bir iş günü içinde yazdığınız e-posta adresine yanıt veririz.</span></li>
              <li><span class="form-page__dot" aria-hidden="true">3</span><span>Bir ürünle ilgili hesabınız varsa sorunuzu o ürünün destek sayfasından da gönderebilirsiniz.</span></li>
            </ol>
          </div>
          <div class="form-card"><app-site-contact-form site="eduivme" /></div>
        </div>
      </section>
    </app-eduivme-site-layout>
  `,
  styles: PAGE_STYLES
})
export class EduivmeContactPageComponent implements OnInit {
  private readonly seo = inject(SiteSeoService);

  ngOnInit(): void {
    this.seo.apply({
      title: 'İletişim | eduivme', description: 'eduivme ekibine yazın: ürünler, kurumlar ve iş birliği soruları için iletişim formu.',
      path: '/iletisim', image: '/brand/og-eduivme.png', siteName: 'eduivme'
    });
  }
}

/** eduivme.com/bulten/onay and /bulten/ayril: the links in newsletter e-mails (28.11.2026). */
@Component({
  selector: 'app-eduivme-newsletter-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [EduivmeSiteLayoutComponent, SiteNewsletterResultComponent],
  template: `
    <app-eduivme-site-layout [newsletter]="false">
      <section class="form-page form-page--narrow">
        <div class="form-page__inner"><div class="form-card"><app-site-newsletter-result site="eduivme" [mode]="mode()" /></div></div>
      </section>
    </app-eduivme-site-layout>
  `,
  styles: PAGE_STYLES
})
export class EduivmeNewsletterPageComponent implements OnInit {
  private readonly seo = inject(SiteSeoService);
  readonly mode = (): 'confirm' | 'leave' => this.route.snapshot.data['mode'] === 'leave' ? 'leave' : 'confirm';
  private readonly route = inject(ActivatedRoute);

  ngOnInit(): void {
    this.seo.apply({
      title: this.mode() === 'leave' ? 'Bültenden ayrılın | eduivme' : 'Bülten onayı | eduivme',
      path: this.mode() === 'leave' ? '/bulten/ayril' : '/bulten/onay', siteName: 'eduivme', noIndex: true
    });
  }
}
