import { ChangeDetectionStrategy, Component, OnInit, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { SiteSeoService } from '../../../core/services/site-seo.service';
import { SiteContactDetailsComponent } from '../../../shared/site-forms/site-contact-details.component';
import { SiteContactFormComponent } from '../../../shared/site-forms/site-contact-form.component';
import { SiteNewsletterFormComponent } from '../../../shared/site-forms/site-newsletter-form.component';
import { SiteNewsletterResultComponent } from '../../../shared/site-forms/site-newsletter-result.component';
import { RevealDirective } from '../../../shared/public-site/reveal.directive';


/** maxkoc.com/coaching/iletisim (28.11.2026): the shared contact form; messages reach İletişim ve bülten › maxkoç. */
@Component({
  selector: 'app-coaching-public-contact',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [SiteContactFormComponent, SiteContactDetailsComponent, RevealDirective],
  template: `
    <div class="sub">
      <header class="band-hero" aria-labelledby="coaching-contact-title">
        <div class="band-hero__glow" aria-hidden="true"><span class="band-hero__blob band-hero__blob--ink"></span><span class="band-hero__blob band-hero__blob--sun"></span></div>
        <p class="eyebrow">Bize ulaşın</p>
        <h1 id="coaching-contact-title">İletişim</h1>
        <p class="band-hero__lead">maxkoç, planlar ya da kurum kullanımı hakkındaki sorularınızı yanıtlayalım.</p>
      </header>
      <div class="form-grid" publicReveal>
        <div>
          <ol class="steps">
            <li><span class="steps__dot" aria-hidden="true">1</span><span>Mesajınız ekibimize ulaşır; gönderdiğinizi gösteren bir e-posta alırsınız.</span></li>
            <li><span class="steps__dot" aria-hidden="true">2</span><span>Bir iş günü içinde yazdığınız e-posta adresine yanıt veririz.</span></li>
            <li><span class="steps__dot" aria-hidden="true">3</span><span>Hesabınız varsa sorunuzu panelinizdeki Yardım bölümünden de gönderebilirsiniz.</span></li>
          </ol>
          <app-site-contact-details site="maxkoc" />
        </div>
        <div class="form-card"><app-site-contact-form site="maxkoc" organizationLabel="Okulunuz ya da kurumunuz" /></div>
      </div>
    </div>
  `,
  styleUrls: ['./coaching-public-subpage.scss', './coaching-public-forms.scss']
})
export class CoachingPublicContactComponent implements OnInit {
  private readonly seo = inject(SiteSeoService);

  ngOnInit(): void {
    this.seo.apply({ title: 'İletişim | maxkoç', description: 'maxkoç ekibine yazın: planlar, kurum kullanımı ve sorularınız için iletişim formu.', path: '/coaching/iletisim' });
  }
}

/** maxkoc.com/coaching/newsletter: the shared newsletter sign-up of the four sites (28.11.2026). */
@Component({
  selector: 'app-coaching-newsletter-signup',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [SiteNewsletterFormComponent, RevealDirective],
  template: `
    <div class="sub sub--narrow">
      <header class="band-hero" aria-labelledby="newsletter-title">
        <div class="band-hero__glow" aria-hidden="true"><span class="band-hero__blob band-hero__blob--ink"></span><span class="band-hero__blob band-hero__blob--sun"></span></div>
        <p class="eyebrow">maxkoç bülteni</p>
        <h1 id="newsletter-title">Çalışma ipuçları e-postanda</h1>
        <p class="band-hero__lead">Sınav hazırlığı, çalışma planı ve hedef belirleme üzerine yazılar ve duyurular. Onay e-postasındaki bağlantıya tıklayınca abonelik başlar.</p>
      </header>
      <div class="form-card" publicReveal><app-site-newsletter-form site="maxkoc" source="newsletter-page" headingId="newsletter-title" inputId="coaching-newsletter-email" /></div>
    </div>
  `,
  styleUrls: ['./coaching-public-subpage.scss', './coaching-public-forms.scss']
})
export class CoachingNewsletterSignupComponent implements OnInit {
  private readonly seo = inject(SiteSeoService);

  ngOnInit(): void {
    this.seo.apply({ title: 'Bülten | maxkoç', description: 'maxkoç bültenine abone ol: çalışma ipuçları, sınav hazırlığı yazıları ve duyurular.', path: '/coaching/newsletter' });
  }
}

/** /coaching/newsletter/confirm and /unsubscribe: the links in maxkoç newsletter e-mails, old ones included. */
@Component({
  selector: 'app-coaching-newsletter-result',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [SiteNewsletterResultComponent],
  template: `
    <div class="sub sub--narrow">
      <div class="form-card"><app-site-newsletter-result site="maxkoc" [mode]="mode()" homeLink="/coaching" /></div>
    </div>
  `,
  styleUrls: ['./coaching-public-subpage.scss', './coaching-public-forms.scss']
})
export class CoachingNewsletterResultComponent implements OnInit {
  private readonly seo = inject(SiteSeoService);
  private readonly route = inject(ActivatedRoute);
  readonly mode = (): 'confirm' | 'leave' => this.route.snapshot.data['action'] === 'unsubscribe' ? 'leave' : 'confirm';

  ngOnInit(): void {
    this.seo.apply({
      title: this.mode() === 'leave' ? 'Bültenden ayrıl | maxkoç' : 'Bülten onayı | maxkoç',
      path: this.mode() === 'leave' ? '/coaching/newsletter/unsubscribe' : '/coaching/newsletter/confirm', noIndex: true
    });
  }
}
