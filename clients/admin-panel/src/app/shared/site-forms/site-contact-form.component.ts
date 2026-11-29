import { DOCUMENT } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AuthRecaptchaService } from '../../core/auth/auth-recaptcha.service';
import { FORM_SITE_NAMES, FormSite, SiteFormsApi, siteFieldErrors, siteProblemText } from './site-forms';

/**
 * The contact form of eduivme.com, maxkoc.com and maxkampus.com (28.11.2026, one design for all sites). The message
 * reaches the admin panel (İletişim ve bülten › Mesajlar), the team gets a short notice, the writer a receipt.
 */
let formCount = 0;

@Component({
  selector: 'app-site-contact-form',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink],
  template: `
    @if (sent()) {
      <div class="sf-done" [id]="doneId" tabindex="-1" role="status">
        <svg class="sf-done__icon" viewBox="0 0 24 24" width="28" height="28" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><circle cx="12" cy="12" r="10"/><path d="m7.5 12.5 3 3 6-6.5"/></svg>
        <div><strong>Mesajınız bize ulaştı.</strong><p>Bir iş günü içinde e-postayla dönüyoruz. Gönderdiğinizi gösteren bir e-posta da adresinize geldi.</p></div>
      </div>
    } @else {
      <form class="sf-form" (ngSubmit)="send()" novalidate>
        <label class="ds-field"><span class="ds-field__label">Adınız soyadınız</span>
          <input class="ds-input" name="name" [(ngModel)]="name" autocomplete="name" maxlength="120" required [attr.aria-invalid]="!!errors()['name']"
            [attr.aria-describedby]="errors()['name'] ? 'sf-name-error' : null"></label>
        @if (errors()['name']) { <p class="ds-field__error" id="sf-name-error">{{ errors()['name'] }}</p> }
        <div class="ds-form-row">
          <label class="ds-field"><span class="ds-field__label">E-posta</span>
            <input class="ds-input" type="email" name="email" [(ngModel)]="email" autocomplete="email" maxlength="320" required [attr.aria-invalid]="!!errors()['email']"
              [attr.aria-describedby]="errors()['email'] ? 'sf-email-error' : null"></label>
          <label class="ds-field"><span class="ds-field__label">Telefon (isteğe bağlı)</span>
            <input class="ds-input" type="tel" name="phone" [(ngModel)]="phone" autocomplete="tel" maxlength="40"></label>
        </div>
        @if (errors()['email']) { <p class="ds-field__error" id="sf-email-error">{{ errors()['email'] }}</p> }
        @if (askOrganization()) {
          <label class="ds-field"><span class="ds-field__label">{{ organizationLabel() }} (isteğe bağlı)</span>
            <input class="ds-input" name="organization" [(ngModel)]="organization" autocomplete="organization" maxlength="200"></label>
        }
        <label class="ds-field"><span class="ds-field__label">Mesajınız</span>
          <textarea class="ds-input sf-text" name="message" [(ngModel)]="message" rows="6" maxlength="4000" required [attr.aria-invalid]="!!errors()['message']"
            [attr.aria-describedby]="errors()['message'] ? 'sf-message-error' : null"></textarea></label>
        @if (errors()['message']) { <p class="ds-field__error" id="sf-message-error">{{ errors()['message'] }}</p> }
        <div class="sf-trap" aria-hidden="true">
          <label>Web sitesi <input name="website" [(ngModel)]="website" tabindex="-1" autocomplete="off"></label>
        </div>
        <label class="ds-check sf-consent"><input type="checkbox" name="consent" [(ngModel)]="consent">
          <span><a [routerLink]="kvkkLink()" target="_blank" rel="noopener">KVKK aydınlatma metnini</a> okudum; mesajıma yanıt verilmesi için bilgilerimin kullanılmasını kabul ediyorum.</span></label>
        @if (errors()['consent']) { <p class="ds-field__error">{{ errors()['consent'] }}</p> }
        @if (error()) { <p class="ds-alert ds-alert--warning" role="alert">{{ error() }}</p> }
        <button type="submit" class="ds-btn ds-btn--primary ds-btn--large" [disabled]="busy()">{{ busy() ? 'Gönderiliyor' : 'Mesajı gönder' }}</button>
        <p class="sf-note">Bu form robot doğrulamasıyla korunur. Mesajınız yalnız {{ brand() }} ekibine ulaşır.</p>
      </form>
    }
  `,
  styles: `
    :host { display: block; }
    .sf-form { display: flex; flex-direction: column; gap: 14px; }
    .sf-form .ds-form-row { row-gap: 14px; }
    .sf-text { min-height: 150px; padding-top: 12px; resize: vertical; font: inherit; }
    .sf-consent { align-items: flex-start; font-size: 14px; line-height: 1.5; }
    .sf-consent input { flex: none; margin-top: 2px; }
    .sf-consent a { color: var(--ds-link, var(--ds-primary)); text-decoration: underline; text-underline-offset: 2px; font-weight: 600; }
    .sf-note { margin: 0; color: var(--ds-muted); font-size: 13px; }
    .sf-trap { position: absolute; left: -10000px; width: 1px; height: 1px; overflow: hidden; }
    .sf-done { display: flex; gap: 14px; align-items: flex-start; padding: 18px; border-radius: 14px; background: var(--ds-soft); color: var(--ds-text); }
    .sf-done:focus { outline: none; }
    .sf-done__icon { flex: none; color: var(--ds-success, var(--ds-primary)); }
    .sf-done p { margin: 4px 0 0; color: var(--ds-muted); }
  `
})
export class SiteContactFormComponent {
  private readonly api = inject(SiteFormsApi);
  private readonly recaptcha = inject(AuthRecaptchaService);
  readonly site = input.required<FormSite>();
  readonly kvkkLink = input('/legal/kvkk');
  readonly askOrganization = input(true);
  readonly organizationLabel = input('Kurumunuz');
  readonly busy = signal(false);
  readonly sent = signal(false);
  readonly error = signal('');
  readonly errors = signal<Record<string, string>>({});
  private readonly document = inject(DOCUMENT);
  /** One id per form on the page, for the message that replaces it after sending. */
  readonly doneId = `sf-done-${++formCount}`;
  name = ''; organization = ''; email = ''; phone = ''; message = ''; consent = false; website = '';

  brand(): string { return FORM_SITE_NAMES[this.site()]; }

  async send(): Promise<void> {
    this.error.set('');
    const errors: Record<string, string> = {};
    if (!this.name.trim()) errors['name'] = 'Adınızı yazın.';
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(this.email.trim())) errors['email'] = 'Geçerli bir e-posta adresi yazın.';
    if (this.message.trim().length < 10) errors['message'] = 'Mesajınızı yazın (en az 10 karakter).';
    if (!this.consent) errors['consent'] = 'Aydınlatma metnini okuduğunuzu onaylayın.';
    this.errors.set(errors);
    if (Object.keys(errors).length) return;
    this.busy.set(true);
    try {
      const captchaToken = await this.recaptcha.createToken('site_contact');
      await this.api.contact(this.site(), {
        name: this.name.trim(), organization: this.organization.trim() || null, email: this.email.trim(),
        phone: this.phone.trim() || null, message: this.message.trim(), consent: true, captchaToken, website: this.website
      });
      this.sent.set(true);
      // A long form leaves the page scrolled down: the answer is brought into view (maxkampüs live test 20.11.2026).
      setTimeout(() => {
        const box = this.document.getElementById(this.doneId);
        box?.scrollIntoView({ behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth', block: 'center' });
        box?.focus({ preventScroll: true });
      });
    } catch (error) {
      this.errors.set(siteFieldErrors(error));
      this.error.set(siteProblemText(error, 'Mesaj gönderilemedi. Biraz sonra yeniden deneyin.'));
    } finally {
      this.busy.set(false);
    }
  }
}
