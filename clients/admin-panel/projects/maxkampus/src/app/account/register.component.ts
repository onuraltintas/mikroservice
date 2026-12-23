import { Component, OnInit, computed, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { StaffAuthRecaptchaService } from '../../../../staff-portal/src/app/auth/staff-auth-recaptcha.service';
import { LegalAcceptance, MaxkampusApi, RegistrationKindValue, TeacherInvitationInfo } from '../core/api';
import { fieldErrors, problemCode, problemText } from '../core/problem';
import { Seo } from '../core/seo';
import { SiteFormsApi } from '../../../../../src/app/shared/site-forms/site-forms';
import { MaxkampusSession } from '../core/session.service';
import { AuthLayoutComponent } from './auth-layout.component';
import { GoogleButtonComponent } from './google-button.component';
import { GoogleSignup } from './google-signup';
import { LegalConsentComponent } from './legal-consent.component';
import { StartStepsComponent } from '../site/start-steps.component';
import { googleProblem } from './login.component';

export type RegistrationKind = RegistrationKindValue;
/** Kinds that came with an invitation: no workspace, no plan steps, the invited address is fixed. */
export const isInvitedKind = (kind: RegistrationKind | null) => kind === 'invited' || kind === 'guardian';

/** A Turkish phone number as people write it: ten digits after 0 or +90 (the service checks it again). */
export function phoneLooksValid(value: string): boolean {
  const digits = value.replace(/[\s().-]/g, '');
  return /^(\+90|90|0)?[2-5]\d{9}$/.test(digits) || /^\+\d{8,15}$/.test(digits);
}

export const PASSWORD_RULE = 'En az 8 karakter; büyük ve küçük harf, rakam ve bir işaret (örnek: !).';
export function passwordLooksValid(value: string): boolean {
  return value.length >= 8 && value.length <= 128 && /[A-Z]/.test(value) && /[a-z]/.test(value) && /\d/.test(value) && /[^A-Za-z0-9]/.test(value);
}

/**
 * /kayit: "Kurumum var" or "Özel ders veriyorum", then the form (name, e-mail, password, workspace, phone, consents).
 * A teacher who came with an invitation (?davet=), or a guardian (?veli=, 18.12.2026), skips the choice. Google sign-up continues on /kayit/google.
 */
@Component({
  selector: 'mk-register',
  standalone: true,
  imports: [FormsModule, RouterLink, AuthLayoutComponent, GoogleButtonComponent, LegalConsentComponent, StartStepsComponent],
  template: `
    <mk-auth-layout [headline]="invitation() ? invitation()!.workspaceName + ' sizi bekliyor' : 'Kurumunuzu birkaç dakikada açın'">
      @if (!invited()) { <mk-start-steps [current]="0" /> }
      @if (done(); as outcome) {
        <div class="ds-auth__heading"><h1 class="ds-auth__title">{{ outcome === 'sent' ? 'E-postanızı doğrulayın' : 'Hesabınız hazır' }}</h1></div>
        @if (outcome === 'sent') {
          <p>{{ email }} adresine bir bağlantı gönderdik. Bağlantıya tıklayınca hesabınız doğrulanır ve {{ invited() ? 'davetinize dönersiniz' : 'plan seçimine geçersiniz' }}.</p>
          <ul class="mk-muted tips"><li>E-posta birkaç dakika içinde gelir.</li><li>Gelmediyse istenmeyen e-posta klasörüne bakın.</li></ul>
          @if (resent()) { <p class="mk-success" role="status">Bağlantı yeniden gönderildi.</p> }
          <button type="button" class="ds-btn ds-btn--secondary" (click)="resend()" [disabled]="busy()">Bağlantıyı yeniden gönder</button>
        } @else {
          <p>maxkoç ya da Master Hızlı Okuma hesabınız maxkampüs'e eklendi. Aynı e-posta ve şifreyle giriş yapın.</p>
          <a class="ds-btn ds-btn--primary ds-btn--large ds-btn--block" routerLink="/giris" [queryParams]="returnPath() ? { donus: returnPath() } : {}">Giriş yap</a>
        }
      } @else if (!kind()) {
        <div class="ds-auth__heading"><h1 class="ds-auth__title">Kayıt olun</h1>
          <p class="ds-auth__lead">Kayıttan sonra e-posta adresinizi doğrular, ardından planınızı seçersiniz.</p></div>
        <div class="kinds" role="group" aria-label="Hesap türü">
          <button type="button" class="kind" (click)="choose('institution')"><strong>Kurumum var</strong><span>Kurs, etüt merkezi ya da dil okulu; birden çok öğretmen.</span></button>
          <button type="button" class="kind" (click)="choose('teacher')"><strong>Özel ders veriyorum</strong><span>Kendi öğrencilerim için tek kişilik çalışma alanı.</span></button>
        </div>
        <p class="ds-divider">ya da</p>
        <mk-google-button (token)="google($event)" />
        @if (error()) { <p class="ds-alert" role="alert">{{ error() }}</p> }
        <div class="ds-auth__footer"><span>Hesabınız var mı? <a class="ds-link" routerLink="/giris">Giriş yapın</a></span>
          <span>Öğretmen ya da veli daveti mi aldınız? E-postadaki bağlantıyı açın.</span></div>
      } @else {
        <div class="ds-auth__heading">
          @if (!invited()) { <button type="button" class="ds-btn ds-btn--quiet ds-back-link" (click)="kind.set(null)">Hesap türünü değiştir</button> }
          <h1 class="ds-auth__title">{{ title() }}</h1>
          <p class="ds-auth__lead">{{ lead() }}</p>
        </div>
        <form class="ds-auth__form" (ngSubmit)="submit()" novalidate>
          <div class="ds-form-row">
            <label class="ds-field"><span class="ds-field__label">Adınız</span><input class="ds-input" name="firstName" [(ngModel)]="firstName" autocomplete="given-name" maxlength="100"></label>
            <label class="ds-field"><span class="ds-field__label">Soyadınız</span><input class="ds-input" name="lastName" [(ngModel)]="lastName" autocomplete="family-name" maxlength="100"></label>
          </div>
          @if (err('firstName') || err('lastName')) { <p class="ds-field__error">{{ err('firstName') || err('lastName') }}</p> }
          <label class="ds-field"><span class="ds-field__label">E-posta</span>
            <input class="ds-input" type="email" name="email" [(ngModel)]="email" autocomplete="email" [readonly]="invited() && !!invitation()" [attr.aria-invalid]="!!err('email')">
            @if (invited() && invitation()) { <span class="ds-field__hint">Davet bu adrese gönderildi.</span> }</label>
          @if (err('email')) { <p class="ds-field__error">{{ err('email') }}</p> }
          <div class="ds-field"><label class="ds-field__label" for="register-password">Şifre</label>
            <span class="ds-input-wrap">
              <input class="ds-input" id="register-password" [type]="showPassword() ? 'text' : 'password'" name="password" [(ngModel)]="password" autocomplete="new-password" [attr.aria-invalid]="!!err('password')">
              <button type="button" class="ds-input-action" (click)="showPassword.set(!showPassword())"
                [attr.aria-label]="showPassword() ? 'Şifreyi gizle' : 'Şifreyi göster'" [attr.aria-pressed]="showPassword()">
              <svg width="20" height="20" viewBox="0 0 24 24" aria-hidden="true">
                <path d="M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12z" fill="none" stroke="currentColor" stroke-width="2"></path>
                <circle cx="12" cy="12" r="3" fill="none" stroke="currentColor" stroke-width="2"></circle>
                @if (showPassword()) { <path d="M4 4l16 16" stroke="currentColor" stroke-width="2" stroke-linecap="round"></path> }
              </svg>
              </button>
            </span>
            <span class="ds-field__hint">{{ passwordRule }} maxkoç ya da Master Hızlı Okuma hesabınız varsa onun şifresini yazın.</span></div>
          @if (err('password')) { <p class="ds-field__error">{{ err('password') }}</p> }
          <label class="ds-field"><span class="ds-field__label">Şifre (tekrar)</span>
            <input class="ds-input" [type]="showPassword() ? 'text' : 'password'" name="passwordAgain" [(ngModel)]="passwordAgain" autocomplete="new-password" [attr.aria-invalid]="!!err('passwordAgain')"></label>
          @if (err('passwordAgain')) { <p class="ds-field__error">{{ err('passwordAgain') }}</p> }
          @if (!invited()) {
            <label class="ds-field"><span class="ds-field__label">{{ kind() === 'institution' ? 'Kurumunuzun adı' : 'Çalışma alanınızın adı (isteğe bağlı)' }}</span>
              <input class="ds-input" name="workspaceName" [(ngModel)]="workspaceName" maxlength="200" autocomplete="organization" [attr.aria-invalid]="!!err('workspaceName')">
              <span class="ds-field__hint">{{ kind() === 'institution' ? 'Velilere giden e-postalarda bu ad görünür.' : 'Boş bırakırsanız adınız kullanılır.' }}</span></label>
            @if (err('workspaceName')) { <p class="ds-field__error">{{ err('workspaceName') }}</p> }
          }
          <label class="ds-field"><span class="ds-field__label">Telefon</span>
            <input class="ds-input" type="tel" name="phone" [(ngModel)]="phone" autocomplete="tel" placeholder="0532 123 45 67" [attr.aria-invalid]="!!err('phone')">
            <span class="ds-field__hint">Kurulumda ve ödemede size ulaşabilmemiz için.</span></label>
          @if (err('phone')) { <p class="ds-field__error">{{ err('phone') }}</p> }
          @if (needsCode()) {
            <label class="ds-field"><span class="ds-field__label">Mevcut hesabınızın doğrulama kodu</span>
              <input class="ds-input ds-input--code" name="mfaCode" [(ngModel)]="mfaCode" inputmode="numeric" autocomplete="one-time-code" maxlength="6"></label>
          }
          <mk-legal-consent (accepted)="legal.set($event)" />
          @if (err('legal')) { <p class="ds-field__error">{{ err('legal') }}</p> }
          @if (!invited()) {
            <label class="ds-check optin"><input type="checkbox" name="optIn" [(ngModel)]="newsletter"> <span>maxkampüs bültenini e-postayla almak istiyorum (isteğe bağlı; <a routerLink="/yasal/maxkampus-newsletter-consent" target="_blank" rel="noopener">bülten onay metni</a>). Kayıttan sonra gelen e-postadaki bağlantıyla onaylarsınız.</span></label>
          }
          @if (error()) { <p class="ds-alert" role="alert">{{ error() }}</p> }
          <button class="ds-btn ds-btn--primary ds-btn--large ds-btn--block" type="submit" [disabled]="busy()">{{ busy() ? 'Kaydediliyor' : 'Hesabı aç' }}</button>
        </form>
        @if (!invited()) { <p class="ds-divider">ya da</p><mk-google-button (token)="google($event)" /> }
      }
    </mk-auth-layout>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .kinds { display: grid; gap: 12px; }
    .kind { display: flex; flex-direction: column; gap: 4px; align-items: flex-start; min-height: 72px; padding: 16px 18px; border: 1.5px solid var(--ds-line); border-radius: 14px; background: var(--ds-surface); color: var(--ds-text); font: inherit; text-align: left; cursor: pointer;
      transition: transform .18s ease, box-shadow .18s ease, border-color .18s ease; }
    .kind:hover { border-color: var(--ds-primary); transform: translateY(-2px); box-shadow: var(--ds-shadow-hover, var(--ds-shadow)); } .kind strong { font-size: 17px; } .kind span { color: var(--ds-muted); font-size: 14px; }
    .optin { align-items: flex-start; font-size: 14px; line-height: 1.5; } .optin input { flex: none; margin-top: 2px; }
    .tips { margin: 0; padding-left: 20px; }
  `
})
export class RegisterComponent implements OnInit {
  private readonly api = inject(MaxkampusApi);
  private readonly forms = inject(SiteFormsApi);
  private readonly router = inject(Router);
  private readonly seo = inject(Seo);
  private readonly signup = inject(GoogleSignup);
  private readonly session = inject(MaxkampusSession);
  private readonly recaptcha = inject(StaffAuthRecaptchaService);
  /** The invitation code of a teacher (?davet=). */
  readonly davet = input<string | undefined>();
  /** The account invitation code of a guardian (?veli=, 18.12.2026). */
  readonly veli = input<string | undefined>();
  readonly invited = computed(() => isInvitedKind(this.kind()));
  /** Where sign-in goes back to after an invited registration. */
  readonly returnPath = computed(() => this.kind() === 'guardian' && this.veli() ? `/veli-davet/${this.veli()}`
    : this.kind() === 'invited' && this.davet() ? `/davet/${this.davet()}` : null);
  readonly kind = signal<RegistrationKind | null>(null);
  readonly invitation = signal<TeacherInvitationInfo | null>(null);
  readonly legal = signal<LegalAcceptance[] | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly errors = signal<Record<string, string>>({});
  readonly needsCode = signal(false);
  readonly done = signal<'sent' | 'notRequired' | null>(null);
  readonly resent = signal(false);
  readonly passwordRule = PASSWORD_RULE;
  readonly title = computed(() => this.kind() === 'institution' ? 'Kurumunuzu açın' : this.kind() === 'teacher' ? 'Özel ders alanınızı açın'
    : this.kind() === 'guardian' ? 'Veli hesabınızı açın' : 'Öğretmen hesabınızı açın');
  readonly lead = computed(() => this.kind() === 'guardian'
    ? `${this.invitation()?.workspaceName ?? 'Kurum'} sizi veli olarak davet etti. Hesap açıp e-postanızı doğrulayınca daveti kabul edersiniz.`
    : this.kind() === 'invited'
    ? `${this.invitation()?.workspaceName ?? 'Kurumunuz'} sizi öğretmen olarak davet etti. Hesap açınca daveti kabul edersiniz.`
    : 'Kayıttan sonra e-posta adresinizi doğrularsınız, ardından planınızı seçersiniz.');
  /** 20.11.2026 live test: the password is typed twice and can be shown. */
  readonly showPassword = signal(false);
  passwordAgain = '';
  firstName = ''; lastName = ''; email = ''; password = ''; workspaceName = ''; phone = ''; mfaCode = ''; newsletter = false;

  async ngOnInit(): Promise<void> {
    this.seo.set({ title: 'Kayıt olun', path: '/kayit', description: 'maxkampüs\'te kurumunuzu ya da özel ders alanınızı açın.' });
    const guardianCode = this.veli();
    if (guardianCode) {
      this.signup.rememberGuardianInvite(guardianCode);
      this.kind.set('guardian');
      const info = await this.api.guardianInvitation(guardianCode).catch(() => null);
      this.invitation.set(info);
      if (info) this.email = info.email;
      return;
    }
    const code = this.davet();
    if (code) {
      this.signup.rememberInvite(code);
      this.kind.set('invited');
      const info = await this.api.invitation(code).catch(() => null);
      this.invitation.set(info);
      if (info) this.email = info.email;
    }
  }

  choose(kind: RegistrationKind): void { this.kind.set(kind); this.error.set(''); }
  err(field: string): string { return this.errors()[field] ?? ''; }

  async submit(): Promise<void> {
    const kind = this.kind();
    if (!kind) return;
    const errors: Record<string, string> = {};
    if (!this.firstName.trim()) errors['firstName'] = 'Adınızı yazın.';
    if (!this.lastName.trim()) errors['lastName'] = 'Soyadınızı yazın.';
    if (!this.email.includes('@')) errors['email'] = 'Geçerli bir e-posta adresi yazın.';
    if (!this.password) errors['password'] = 'Şifrenizi yazın.';
    else if (this.password !== this.passwordAgain) errors['passwordAgain'] = 'İki şifre aynı değil; ikinci kutuya aynı şifreyi yazın.';
    if (kind === 'institution' && !this.workspaceName.trim()) errors['workspaceName'] = 'Kurumunuzun adını yazın.';
    if (!phoneLooksValid(this.phone)) errors['phone'] = 'Telefon numaranızı yazın (örnek: 0532 123 45 67).';
    if (!this.legal()) errors['legal'] = 'Devam etmek için metinleri okuyup onaylayın.';
    this.errors.set(errors);
    this.error.set('');
    if (Object.keys(errors).length) return;
    this.busy.set(true);
    try {
      const outcome = await this.api.register({
        kind, email: this.email.trim(), password: this.password, firstName: this.firstName.trim(), lastName: this.lastName.trim(),
        phone: this.phone.trim(), workspaceName: isInvitedKind(kind) ? null : this.workspaceName.trim() || null,
        legalAcceptances: this.legal()!, mfaCode: this.needsCode() ? this.mfaCode.trim() : null
      });
      if (this.newsletter) void this.subscribe();
      this.done.set(outcome.verificationEmail);
    } catch (error) {
      const code = problemCode(error);
      if (code === 'Auth.ExistingAccountMfaRequired') this.needsCode.set(true);
      if (code === 'Validation.Password') this.errors.set({ password: problemText(error, PASSWORD_RULE) });
      else this.errors.set(fieldErrors(error));
      this.error.set(code === 'Identity.UserExists'
        ? 'Bu e-postayla maxkampüs hesabınız var. Giriş yapın; şifrenizi hatırlamıyorsanız yenileyin.'
        : problemText(error, 'Hesap açılamadı. Bilgilerinizi kontrol edip yeniden deneyin.'));
    } finally {
      this.busy.set(false);
    }
  }

  async resend(): Promise<void> {
    this.busy.set(true);
    try { await this.api.resendVerification(this.email.trim()); this.resent.set(true); }
    catch (error) { this.error.set(problemText(error, 'Bağlantı gönderilemedi. Biraz sonra yeniden deneyin.')); }
    finally { this.busy.set(false); }
  }

  async google(idToken: string): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      const answer = await this.api.google(idToken);
      if (answer.registrationToken) {
        this.signup.start(answer.registrationToken);
        await this.router.navigate(['/kayit/google'], { queryParams: this.kind() && !this.invited() ? { tur: this.kind() } : {} });
        return;
      }
      // The Google account already has maxkampüs: this is a sign-in.
      if (this.session.apply(answer)) await this.router.navigateByUrl('/panel');
      else this.error.set('Bu Google hesabıyla maxkampüs hesabınız var. Giriş sayfasından Google ile devam edin.');
    } catch (error) {
      this.error.set(googleProblem(error));
    } finally {
      this.busy.set(false);
    }
  }

  private async subscribe(): Promise<void> {
    try {
      // The shared newsletter (28.11.2026) records the published privacy and consent versions the person agreed to.
      const terms = await this.forms.terms('maxkampus');
      if (!terms.available) return;
      const captchaToken = await this.recaptcha.createToken('newsletter_subscribe').catch(() => null);
      await this.forms.subscribe('maxkampus', { email: this.email.trim(), consent: true, captchaToken, source: 'kayit',
        privacyVersion: terms.privacyVersion, consentVersion: terms.consentVersion, website: '' });
    } catch { /* the registration does not depend on the newsletter */ }
  }
}
