import { ChangeDetectionStrategy, Component, OnInit, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { SiteSeoService } from '../../../core/services/site-seo.service';
import { SiteContactDetailsComponent } from '../../../shared/site-forms/site-contact-details.component';
import { SiteContactFormComponent } from '../../../shared/site-forms/site-contact-form.component';
import { SiteNewsletterResultComponent } from '../../../shared/site-forms/site-newsletter-result.component';
import { EduivmeSiteLayoutComponent } from './eduivme-site-layout.component';


/** eduivme.com/iletisim (28.11.2026): the shared contact form; messages reach İletişim ve bülten › eduivme. */
@Component({
  selector: 'app-eduivme-contact-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [EduivmeSiteLayoutComponent, SiteContactFormComponent, SiteContactDetailsComponent],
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
            <app-site-contact-details site="eduivme" />
          </div>
          <div class="form-card"><app-site-contact-form site="eduivme" /></div>
        </div>
      </section>
    </app-eduivme-site-layout>
  `,
  styleUrl: './eduivme-forms-pages.scss'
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
  styleUrl: './eduivme-forms-pages.scss'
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
