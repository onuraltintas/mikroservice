import { isPlatformBrowser } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnInit, PLATFORM_ID, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AuthRecaptchaService } from '../../core/auth/auth-recaptcha.service';
import { FORM_SITE_NAMES, FormSite, NewsletterTerms, SiteFormsApi, siteProblemText } from './site-forms';

/**
 * Newsletter sign-up of eduivme.com, maxkoc.com and maxkampus.com (28.11.2026, one design for all sites). The address
 * counts only after the link in the confirmation e-mail. The privacy policy and the site's newsletter consent text are
 * shown and their published versions go with the request; while either is unpublished the form stays closed.
 */
@Component({
  selector: 'app-site-newsletter-form',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink],
  template: `
    @if (sent()) {
      <p class="nl-done" role="status">Onay e-postası gönderildi. E-postadaki bağlantıya tıklayınca abonelik başlar.</p>
    } @else if (terms() === null) {
      <p class="nl-note" role="status">Bülten yükleniyor…</p>
    } @else if (!terms()!.available) {
      <p class="nl-note" role="status">Bülten aboneliği şu an kapalı. Daha sonra yeniden deneyin.</p>
    } @else {
      <form class="nl" (ngSubmit)="submit()" [attr.aria-labelledby]="headingId()" novalidate>
        <div class="nl__row">
          <label class="sr-only" [for]="inputId()">E-posta adresiniz</label>
          <input class="ds-input" [id]="inputId()" type="email" name="email" [(ngModel)]="email" autocomplete="email" maxlength="320"
            placeholder="E-posta adresiniz" required>
          <button class="ds-btn ds-btn--primary" type="submit" [disabled]="busy()">{{ busy() ? 'Gönderiliyor' : 'Abone ol' }}</button>
        </div>
        <div class="nl__trap" aria-hidden="true"><label>Web sitesi <input name="website" [(ngModel)]="website" tabindex="-1" autocomplete="off"></label></div>
        <label class="ds-check nl__consent"><input type="checkbox" name="consent" [(ngModel)]="consent">
          <span><a [routerLink]="legalBase() + terms()!.consentSlug" target="_blank" rel="noopener">Bülten onay metni</a> kapsamında {{ brand() }} bültenini
            e-postayla almayı kabul ediyorum. <a [routerLink]="legalBase() + 'privacy'" target="_blank" rel="noopener">Gizlilik politikasını</a> okudum.
            İstediğim zaman ayrılabilirim.</span></label>
        @if (error()) { <p class="ds-field__error" role="alert">{{ error() }}</p> }
      </form>
    }
  `,
  styles: `
    :host { display: block; }
    .nl { display: flex; flex-direction: column; gap: 8px; }
    .nl__row { display: flex; flex-wrap: wrap; gap: 8px; }
    .nl__row .ds-input { flex: 1 1 220px; }
    .nl__consent { align-items: flex-start; font-size: 14px; line-height: 1.5; }
    .nl__consent input { flex: none; margin-top: 2px; }
    .nl__consent a { color: var(--ds-link, var(--ds-primary)); text-decoration: underline; text-underline-offset: 2px; font-weight: 600; }
    .nl__trap { position: absolute; left: -10000px; width: 1px; height: 1px; overflow: hidden; }
    .nl-note, .nl-done { margin: 0; font-size: 14px; line-height: 1.5; color: var(--ds-muted); }
    .nl-done { color: var(--ds-text); }
  `
})
export class SiteNewsletterFormComponent implements OnInit {
  private readonly api = inject(SiteFormsApi);
  private readonly recaptcha = inject(AuthRecaptchaService);
  readonly site = input.required<FormSite>();
  readonly source = input('site');
  /** Where the site shows legal pages: '/legal/' (eduivme, maxkoç) or '/yasal/' (maxkampüs). */
  readonly legalBase = input('/legal/');
  readonly headingId = input<string | null>(null);
  readonly inputId = input('newsletter-email');
  readonly terms = signal<NewsletterTerms | null>(null);
  readonly busy = signal(false);
  readonly sent = signal(false);
  readonly error = signal('');
  email = '';
  consent = false;
  website = '';

  brand(): string { return FORM_SITE_NAMES[this.site()]; }

  private readonly browser = isPlatformBrowser(inject(PLATFORM_ID));

  async ngOnInit(): Promise<void> {
    // The server page waits for nothing: the form opens in the browser.
    if (!this.browser) return;
    try {
      this.terms.set(await this.api.terms(this.site()));
    } catch {
      this.terms.set({ available: false, privacyVersion: null, consentVersion: null, consentSlug: '' });
    }
  }

  async submit(): Promise<void> {
    this.error.set('');
    const terms = this.terms();
    if (!terms?.available) return;
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(this.email.trim())) { this.error.set('Geçerli bir e-posta adresi yazın.'); return; }
    if (!this.consent) { this.error.set('Bülten onay metnini kabul ettiğinizi işaretleyin.'); return; }
    this.busy.set(true);
    try {
      const captchaToken = await this.recaptcha.createToken('newsletter_subscribe');
      await this.api.subscribe(this.site(), {
        email: this.email.trim(), consent: true, captchaToken, source: this.source(),
        privacyVersion: terms.privacyVersion, consentVersion: terms.consentVersion, website: this.website
      });
      this.sent.set(true);
    } catch (error) {
      this.error.set(siteProblemText(error, 'Abonelik başlatılamadı. Biraz sonra yeniden deneyin.'));
    } finally {
      this.busy.set(false);
    }
  }
}
