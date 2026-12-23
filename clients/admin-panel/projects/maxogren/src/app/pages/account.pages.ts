import { Component, OnInit, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AuthLayoutComponent } from '../account/auth-layout';
import { GoogleButtonComponent, GoogleSignup } from '../account/google';
import { LegalConsentComponent } from '../account/legal-consent';
import { LearningSession, problem } from '../session';
import { LegalAcceptance, LegalPage, PASSWORD_RULE, SignUpApi, passwordLooksValid, problemCode } from '../signup-api';
import { googleProblem } from './login.page';
import { STAGES, Stage, pendingGoal } from '../goal';

const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
type Step = 0 | 1 | 2 | 3;

/**
 * 11.12.2026: /kayit as a three-step wizard in the sign-in frame: who you are (or Google), your password, the texts.
 * A maxkoç or Hızlı Okuma account joins with the same e-mail and its own password (and its code with two-step sign-in).
 * A new account confirms its e-mail; the link opens /eposta-dogrula, which sends the student on to sign in.
 */
@Component({
  selector: 'mo-register', standalone: true, imports: [FormsModule, RouterLink, AuthLayoutComponent, GoogleButtonComponent, LegalConsentComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `<mo-auth-layout headline="Dört adımda hesabın hazır." sub="Sınavını seçersen ana sayfan ona göre açılır; ilk konun seni bekler.">
    @if (done(); as outcome) {
      <div class="ds-auth__heading"><h1 class="ds-auth__title">{{ outcome === 'sent' ? 'E-postanı doğrula' : 'Hesabın hazır' }}</h1></div>
      @if (outcome === 'sent') {
        <p>{{ email }} adresine bir bağlantı gönderdik. Bağlantıya tıklayınca hesabın doğrulanır ve giriş sayfasına geçersin.</p>
        <ul class="mo-tips"><li>E-posta birkaç dakika içinde gelir.</li><li>Gelmediyse istenmeyen e-posta klasörüne bak.</li></ul>
        @if (resent()) { <p class="mo-success" role="status">Bağlantı yeniden gönderildi.</p> }
        @if (error()) { <p class="ds-alert" role="alert">{{ error() }}</p> }
        <button type="button" class="ds-btn ds-btn--secondary" (click)="resend()" [disabled]="busy()">Bağlantıyı yeniden gönder</button>
        <a class="ds-link" routerLink="/giris">Giriş sayfasına git</a>
      } @else {
        <p>Diğer eduivme hesabın maxöğren'e eklendi. Aynı e-posta ve şifreyle giriş yap.</p>
        <a class="ds-btn ds-btn--primary ds-btn--large ds-btn--block" routerLink="/giris">Giriş yap</a>
      }
    } @else {
      <ol class="mo-steps" aria-label="Kayıt adımları">
        @for (name of stepNames; track name; let i = $index) {
          <li [attr.data-state]="i < step() ? 'done' : i === step() ? 'now' : 'next'" [attr.aria-current]="i === step() ? 'step' : null">
            <span class="mo-steps__bar" aria-hidden="true"></span><span>{{ i + 1 }}. {{ name }}</span></li>
        }
      </ol>
      <form class="ds-auth__form" (ngSubmit)="next()" novalidate>
        @switch (step()) {
          @case (0) {
            <div class="ds-auth__heading"><h1 class="ds-auth__title">Ne için çalışıyorsun?</h1>
              <p class="ds-auth__lead">Seçtiğin derslerin konuları önde görünür. Sonra Profilim'den değiştirebilirsin.</p></div>
            <div class="mo-stages" role="radiogroup" aria-label="Ne için çalışıyorsun?">
              @for (s of stages; track s.id) {
                <label class="mo-stage" [class.mo-stage--on]="stage === s.id">
                  <input type="radio" name="stage" [value]="s.id" [(ngModel)]="stage">
                  <span class="mo-stage__mark" aria-hidden="true">{{ s.mark }}</span>
                  <span><strong>{{ s.name }}</strong><small>{{ s.hint }}</small></span></label>
              }
            </div>
            @if (errors()['stage']; as e) { <p class="ds-field__error">{{ e }}</p> }
          }
          @case (1) {
            <div class="ds-auth__heading"><h1 class="ds-auth__title">Hesabını aç</h1>
              <p class="ds-auth__lead">maxkoç ya da Master Hızlı Okuma hesabın varsa aynı e-postayı yaz.</p></div>
            <mo-google-button (token)="google($event)" />
            <p class="ds-divider">ya da e-postayla</p>
            <div class="ds-form-row">
              <label class="ds-field"><span class="ds-field__label">Adın</span>
                <input class="ds-input" name="firstName" autocomplete="given-name" maxlength="100" [(ngModel)]="firstName" [attr.aria-invalid]="!!errors()['firstName']"></label>
              <label class="ds-field"><span class="ds-field__label">Soyadın</span>
                <input class="ds-input" name="lastName" autocomplete="family-name" maxlength="100" [(ngModel)]="lastName" [attr.aria-invalid]="!!errors()['lastName']"></label>
            </div>
            @if (errors()['firstName'] || errors()['lastName']) { <p class="ds-field__error">{{ errors()['firstName'] || errors()['lastName'] }}</p> }
            <label class="ds-field"><span class="ds-field__label">E-posta</span>
              <input class="ds-input" name="email" type="email" autocomplete="email" maxlength="254" [(ngModel)]="email" [attr.aria-invalid]="!!errors()['email']"></label>
            @if (errors()['email']; as e) { <p class="ds-field__error">{{ e }}</p> }
          }
          @case (2) {
            <div class="ds-auth__heading"><h1 class="ds-auth__title">Şifreni belirle</h1>
              <p class="ds-auth__lead">Diğer eduivme hesabının e-postasını yazdıysan o hesabın şifresini yaz.</p></div>
            <div class="ds-field"><label class="ds-field__label" for="register-password">Şifre</label>
              <span class="ds-input-wrap">
                <input class="ds-input" id="register-password" name="password" [type]="showPassword() ? 'text' : 'password'" autocomplete="new-password" [(ngModel)]="password" [attr.aria-invalid]="!!errors()['password']" aria-describedby="password-rule">
                <button type="button" class="ds-input-action" (click)="showPassword.set(!showPassword())" [attr.aria-label]="showPassword() ? 'Şifreyi gizle' : 'Şifreyi göster'" [attr.aria-pressed]="showPassword()">
                  <svg width="20" height="20" viewBox="0 0 24 24" aria-hidden="true"><path d="M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12z" fill="none" stroke="currentColor" stroke-width="2"></path>
                    <circle cx="12" cy="12" r="3" fill="none" stroke="currentColor" stroke-width="2"></circle>
                    @if (showPassword()) { <path d="M4 4l16 16" stroke="currentColor" stroke-width="2" stroke-linecap="round"></path> }</svg>
                </button>
              </span>
              <span class="ds-field__hint" id="password-rule">{{ rule }}</span></div>
            @if (errors()['password']; as e) { <p class="ds-field__error">{{ e }}</p> }
            <label class="ds-field"><span class="ds-field__label">Şifre (tekrar)</span>
              <input class="ds-input" name="again" [type]="showPassword() ? 'text' : 'password'" autocomplete="new-password" [(ngModel)]="again" [attr.aria-invalid]="!!errors()['again']"></label>
            @if (errors()['again']; as e) { <p class="ds-field__error">{{ e }}</p> }
          }
          @case (3) {
            <div class="ds-auth__heading"><h1 class="ds-auth__title">Son adım: onaylar</h1>
              <p class="ds-auth__lead">Hesabını açınca e-postana bir bağlantı gelir; tıklayınca giriş sayfasına geçersin.</p></div>
            <mo-legal-consent (accepted)="legal.set($event)" />
            @if (needsCode()) {
              <label class="ds-field"><span class="ds-field__label">Mevcut hesabının doğrulama kodu</span>
                <input class="ds-input ds-input--code" name="mfaCode" inputmode="numeric" autocomplete="one-time-code" maxlength="6" [(ngModel)]="mfaCode"></label>
            }
            @if (errors()['legal']; as e) { <p class="ds-field__error">{{ e }}</p> }
          }
        }
        @if (error()) { <p class="ds-alert" role="alert">{{ error() }}</p> }
        <div class="mo-wizard-nav">
          @if (step() > 0) { <button type="button" class="ds-btn ds-btn--secondary" (click)="back()">Geri</button> }
          <button type="submit" class="ds-btn ds-btn--primary ds-btn--large" [disabled]="busy()">{{ step() < 3 ? 'Devam et' : busy() ? 'Hesap açılıyor' : 'Hesabımı aç' }}</button>
        </div>
      </form>
      <div class="ds-auth__footer"><span>Hesabın var mı? <a class="ds-link" routerLink="/giris">Giriş yap</a></span></div>
    }
  </mo-auth-layout>`
})
export class RegisterPage {
  private readonly api = inject(SignUpApi);
  private readonly session = inject(LearningSession);
  private readonly googleSignup = inject(GoogleSignup);
  private readonly router = inject(Router);
  readonly stepNames = ['Sınavın', 'Hesabın', 'Şifren', 'Onaylar'];
  readonly stages = STAGES;
  stage: Stage | '' = '';
  readonly step = signal<Step>(0);
  readonly legal = signal<LegalAcceptance[] | null>(null);
  readonly errors = signal<Record<string, string>>({});
  readonly error = signal('');
  readonly busy = signal(false);
  readonly needsCode = signal(false);
  readonly showPassword = signal(false);
  readonly done = signal<'sent' | 'notRequired' | null>(null);
  readonly resent = signal(false);
  readonly rule = PASSWORD_RULE;
  firstName = ''; lastName = ''; email = ''; password = ''; again = ''; mfaCode = '';

  /** Each step checks its own fields; the last one opens the account. */
  async next(): Promise<void> {
    const errors: Record<string, string> = {};
    this.error.set('');
    if (this.step() === 0) {
      if (!this.stage) errors['stage'] = 'Ne için çalıştığını seç.';
    } else if (this.step() === 1) {
      if (!this.firstName.trim()) errors['firstName'] = 'Adını yaz.';
      else if (!this.lastName.trim()) errors['lastName'] = 'Soyadını yaz.';
      if (!EMAIL.test(this.email.trim())) errors['email'] = 'Geçerli bir e-posta adresi yaz.';
    } else if (this.step() === 2) {
      if (!this.password) errors['password'] = 'Şifreni yaz.';
      else if (this.password !== this.again) errors['again'] = 'İki şifre aynı değil; ikinci kutuya aynı şifreyi yaz.';
    } else if (!this.legal()) errors['legal'] = 'Devam etmek için metinleri okuyup onayla.';
    this.errors.set(errors);
    if (Object.keys(errors).length) return;
    // The choice waits on this device until the first sign-in saves it to the account (the home page does it).
    if (this.step() === 0 && this.stage) pendingGoal.set(this.stage);
    if (this.step() < 3) { this.step.set((this.step() + 1) as Step); return; }
    await this.submit();
  }

  back(): void { this.errors.set({}); this.error.set(''); this.step.set(Math.max(0, this.step() - 1) as Step); }

  private async submit(): Promise<void> {
    this.busy.set(true);
    try {
      const outcome = await this.api.register({ firstName: this.firstName.trim(), lastName: this.lastName.trim(), email: this.email.trim(),
        password: this.password, legalAcceptances: this.legal()!, mfaCode: this.needsCode() ? this.mfaCode.trim() : null });
      this.password = ''; this.again = '';
      this.done.set(outcome.verificationEmail);
    } catch (error) {
      const code = problemCode(error);
      if (code === 'Auth.ExistingAccountMfaRequired') this.needsCode.set(true);
      if (code === 'Identity.UserExists') this.error.set('Bu e-postayla maxöğren hesabın var. Giriş yap; şifreni hatırlamıyorsan yenile.');
      else if (!passwordLooksValid(this.password) && code !== 'Auth.ExistingAccountMfaRequired') {
        // A new account's password breaks the rule: back to that step with the rule next to the field.
        this.step.set(2); this.errors.set({ password: PASSWORD_RULE }); this.error.set(problem(error, ''));
      } else this.error.set(problem(error, 'Hesap açılamadı. Bilgilerini denetleyip yeniden dene.'));
    } finally { this.busy.set(false); }
  }

  async google(idToken: string): Promise<void> {
    this.busy.set(true); this.error.set('');
    try {
      const answer = await this.session.google(idToken);
      if (answer.registrationToken) { this.googleSignup.start(answer.registrationToken); await this.router.navigateByUrl('/kayit/google'); return; }
      // An existing maxöğren account: signed in (or its two-step code is asked on the sign-in page).
      await this.router.navigateByUrl(answer.requiresMfa ? '/giris' : '/');
    } catch (error) { this.error.set(googleProblem(error)); }
    finally { this.busy.set(false); }
  }

  async resend(): Promise<void> {
    this.busy.set(true); this.error.set('');
    try { await this.api.resendVerification(this.email.trim()); this.resent.set(true); }
    catch (error) { this.error.set(problem(error, 'Bağlantı gönderilemedi. Biraz sonra yeniden dene.')); }
    finally { this.busy.set(false); }
  }
}

/** /kayit/google: after Google, a new account accepts the texts; Identity creates nothing before this step. */
@Component({
  selector: 'mo-google-finish', standalone: true, imports: [FormsModule, RouterLink, AuthLayoutComponent, LegalConsentComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `<mo-auth-layout headline="Neredeyse hazır." sub="Adın ve e-postan Google'dan gelir; metinleri onaylaman yeter.">
    <div class="ds-auth__heading"><h1 class="ds-auth__title">Kaydını tamamla</h1>
      <p class="ds-auth__lead">Google hesabınla devam ediyorsun.</p></div>
    @if (!token()) {
      <p class="ds-alert" role="alert">Kayıt işleminin süresi doldu. <a class="ds-link" routerLink="/kayit">Kayıt sayfasına dönüp</a> Google ile yeniden devam et.</p>
    } @else {
      <form class="ds-auth__form" (ngSubmit)="submit()" novalidate>
        <mo-legal-consent (accepted)="legal.set($event)" />
        @if (error()) { <p class="ds-alert" role="alert">{{ error() }}</p> }
        <button class="ds-btn ds-btn--primary ds-btn--large ds-btn--block" type="submit" [disabled]="busy()">{{ busy() ? 'Hesap açılıyor' : 'Hesabımı aç' }}</button>
      </form>
    }
  </mo-auth-layout>`
})
export class GoogleFinishPage implements OnInit {
  private readonly session = inject(LearningSession);
  private readonly signup = inject(GoogleSignup);
  private readonly router = inject(Router);
  readonly token = signal<string | null>(null);
  readonly legal = signal<LegalAcceptance[] | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');

  ngOnInit(): void { this.token.set(this.signup.token()); }

  async submit(): Promise<void> {
    if (!this.legal()) { this.error.set('Devam etmek için metinleri okuyup onayla.'); return; }
    this.busy.set(true); this.error.set('');
    try {
      const answer = await this.session.completeGoogle(this.token()!, this.legal()!);
      this.signup.clear();
      await this.router.navigateByUrl(answer.requiresMfa ? '/giris' : '/');
    } catch (error) {
      if (problemCode(error) === 'Auth.GoogleRegistrationExpired') { this.signup.clear(); this.token.set(null); }
      this.error.set(problem(error, 'Hesap açılamadı. Yeniden dene.'));
    } finally { this.busy.set(false); }
  }
}

/** /eposta-dogrula?userId=&token=: the link of the verification e-mail; then on to sign in, or a new link. */
@Component({
  selector: 'mo-verify', standalone: true, imports: [FormsModule, RouterLink, AuthLayoutComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `<mo-auth-layout headline="Bir adım kaldı." sub="E-postanı doğruladıktan sonra çalışmaya başlarsın.">
    <div class="ds-auth__heading"><h1 class="ds-auth__title">E-posta doğrulama</h1></div>
    @if (state() === 'working') { <p role="status">Doğrulanıyor…</p> }
    @else if (state() === 'ok') {
      <p class="mo-success" role="status">{{ already() ? 'Adresin daha önce doğrulanmış.' : 'E-posta adresin doğrulandı.' }} Şimdi giriş yapabilirsin.</p>
      <a class="ds-btn ds-btn--primary ds-btn--large ds-btn--block" routerLink="/giris">Giriş yap</a>
    } @else {
      <p class="ds-alert" role="alert">{{ message() }}</p>
      @if (resent()) { <p class="mo-success" role="status">Bu adrese kayıtlı ve doğrulanmamış bir hesap varsa yeni bağlantı birkaç dakika içinde gelir.</p> }
      @else {
        <form class="ds-auth__form" (ngSubmit)="resend()" novalidate>
          <label class="ds-field"><span class="ds-field__label">E-posta</span>
            <input class="ds-input" type="email" name="email" autocomplete="email" [(ngModel)]="email"></label>
          @if (error()) { <p class="ds-field__error">{{ error() }}</p> }
          <button type="submit" class="ds-btn ds-btn--primary ds-btn--block" [disabled]="busy()">Yeni bağlantı gönder</button>
        </form>
      }
      <a class="ds-link" routerLink="/giris">Giriş sayfasına git</a>
    }
  </mo-auth-layout>`
})
export class VerifyEmailPage implements OnInit {
  private readonly api = inject(SignUpApi);
  private readonly router = inject(Router);
  readonly userId = input<string | undefined>();
  readonly token = input<string | undefined>();
  readonly state = signal<'working' | 'ok' | 'failed'>('working');
  readonly already = signal(false);
  readonly message = signal('');
  readonly resent = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  email = '';

  async ngOnInit(): Promise<void> {
    if (!this.userId() || !this.token()) { this.message.set('Bağlantı eksik ya da bozuk. E-postanı yaz, yeni bağlantı gönderelim.'); this.state.set('failed'); return; }
    try {
      this.already.set((await this.api.confirmEmail(this.userId()!, this.token()!)).status === 'alreadyConfirmed');
      this.state.set('ok');
      // As on the other products: after a moment, on to sign in.
      setTimeout(() => { if (this.router.url.startsWith('/eposta-dogrula')) void this.router.navigateByUrl('/giris'); }, 4000);
    } catch (error) {
      this.message.set(problemCode(error) === 'User.TokenExpired'
        ? 'Bağlantının süresi dolmuş. E-postanı yaz, yenisini gönderelim.' : problem(error, 'Bağlantı geçersiz ya da süresi dolmuş. E-postanı yaz, yenisini gönderelim.'));
      this.state.set('failed');
    }
  }

  async resend(): Promise<void> {
    if (!EMAIL.test(this.email.trim())) { this.error.set('Geçerli bir e-posta adresi yaz.'); return; }
    this.busy.set(true); this.error.set('');
    try { await this.api.resendVerification(this.email.trim()); this.resent.set(true); }
    catch (error) { this.error.set(problem(error, 'Bağlantı gönderilemedi. Biraz sonra yeniden dene.')); }
    finally { this.busy.set(false); }
  }
}

/** /sifremi-unuttum: a reset link to the address (the answer is the same whether the account exists or not). */
@Component({
  selector: 'mo-forgot', standalone: true, imports: [FormsModule, RouterLink, AuthLayoutComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `<mo-auth-layout headline="Şifreni yenileyelim." sub="E-postana bir bağlantı gönderiyoruz; yeni şifreni oradan belirlersin.">
    <div class="ds-auth__heading"><h1 class="ds-auth__title">Şifremi unuttum</h1>
      <p class="ds-auth__lead">Hesabının e-posta adresini yaz; şifre yenileme bağlantısı gönderelim.</p></div>
    @if (sent()) {
      <p class="mo-success" role="status">Bu adrese kayıtlı bir hesap varsa bağlantı birkaç dakika içinde gelir. Gelmediyse istenmeyen e-posta klasörüne bak.</p>
    } @else {
      <form class="ds-auth__form" (ngSubmit)="send()" novalidate>
        <label class="ds-field"><span class="ds-field__label">E-posta</span><input class="ds-input" name="email" type="email" autocomplete="email" [(ngModel)]="email"></label>
        @if (error()) { <p class="ds-alert" role="alert">{{ error() }}</p> }
        <button type="submit" class="ds-btn ds-btn--primary ds-btn--large ds-btn--block" [disabled]="busy()">Bağlantı gönder</button>
      </form>
    }
    <div class="ds-auth__footer"><span><a class="ds-link" routerLink="/giris">Girişe dön</a></span></div>
  </mo-auth-layout>`
})
export class ForgotPasswordPage {
  private readonly api = inject(SignUpApi);
  readonly busy = signal(false);
  readonly sent = signal(false);
  readonly error = signal('');
  email = '';
  async send(): Promise<void> {
    if (!EMAIL.test(this.email.trim())) { this.error.set('Geçerli bir e-posta adresi yaz.'); return; }
    this.busy.set(true); this.error.set('');
    try { await this.api.forgotPassword(this.email.trim()); this.sent.set(true); }
    catch (error) { this.error.set(problem(error, 'Bağlantı gönderilemedi. Biraz sonra yeniden dene.')); }
    finally { this.busy.set(false); }
  }
}

/** /sifre-yenile?token=&email=: the link of the reset e-mail. */
@Component({
  selector: 'mo-reset', standalone: true, imports: [FormsModule, RouterLink, AuthLayoutComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `<mo-auth-layout headline="Yeni şifren, yeni başlangıç." sub="Şifreni belirledikten sonra hemen giriş yapabilirsin.">
    <div class="ds-auth__heading"><h1 class="ds-auth__title">Yeni şifre belirle</h1>
      @if (email()) { <p class="ds-auth__lead">{{ email() }} hesabı için.</p> }</div>
    @if (done()) {
      <p class="mo-success" role="status">Şifren yenilendi. Yeni şifrenle giriş yapabilirsin.</p>
      <a class="ds-btn ds-btn--primary ds-btn--large ds-btn--block" routerLink="/giris">Giriş yap</a>
    } @else if (!token() || !email()) {
      <p class="ds-alert" role="alert">Bağlantı eksik ya da bozuk. <a class="ds-link" routerLink="/sifremi-unuttum">Yeni bir bağlantı iste</a>.</p>
    } @else {
      <form class="ds-auth__form" (ngSubmit)="save()" novalidate>
        <label class="ds-field"><span class="ds-field__label">Yeni şifre</span>
          <input class="ds-input" name="password" type="password" autocomplete="new-password" [(ngModel)]="password"><span class="ds-field__hint">{{ rule }}</span></label>
        <label class="ds-field"><span class="ds-field__label">Yeni şifre (tekrar)</span><input class="ds-input" name="again" type="password" autocomplete="new-password" [(ngModel)]="again"></label>
        @if (error()) { <p class="ds-alert" role="alert">{{ error() }} @if (expired()) { <a class="ds-link" routerLink="/sifremi-unuttum">Yeni bağlantı iste</a> }</p> }
        <button type="submit" class="ds-btn ds-btn--primary ds-btn--large ds-btn--block" [disabled]="busy()">Şifreyi kaydet</button>
      </form>
    }
  </mo-auth-layout>`
})
export class ResetPasswordPage {
  private readonly api = inject(SignUpApi);
  readonly token = input<string | undefined>();
  readonly email = input<string | undefined>();
  readonly busy = signal(false);
  readonly done = signal(false);
  readonly error = signal('');
  readonly expired = signal(false);
  readonly rule = PASSWORD_RULE;
  password = ''; again = '';
  async save(): Promise<void> {
    this.error.set(''); this.expired.set(false);
    if (!passwordLooksValid(this.password)) { this.error.set(PASSWORD_RULE); return; }
    if (this.password !== this.again) { this.error.set('İki şifre aynı değil.'); return; }
    this.busy.set(true);
    try { await this.api.resetPassword(this.email()!, this.token()!, this.password); this.done.set(true); }
    catch (error) {
      this.expired.set(problemCode(error) === 'ResetPassword.InvalidRequest');
      this.error.set(problem(error, 'Şifre yenilenemedi.'));
    } finally { this.busy.set(false); }
  }
}

/** /yasal/:slug: a published legal text (the sign-up links here). */
@Component({
  selector: 'mo-legal', standalone: true,
  template: `<main class="legal-main"><article class="account card reveal" aria-labelledby="legal-title">
    @if (page(); as p) {
      <h1 id="legal-title">{{ p.title }}</h1>
      <p class="muted">Sürüm {{ p.version }}</p>
      @for (part of paragraphs(); track $index) { <p class="text">{{ part }}</p> }
    } @else if (error()) { <h1 id="legal-title">Metin bulunamadı</h1><p class="alert" role="alert">{{ error() }}</p> }
    @else { <p role="status">Yükleniyor…</p> }
  </article></main>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.account{max-width:760px;margin:4vh auto}.text{white-space:pre-line;line-height:1.65}`]
})
export class LegalPageView implements OnInit {
  private readonly api = inject(SignUpApi);
  readonly slug = input<string>('');
  readonly page = signal<LegalPage | null>(null);
  readonly paragraphs = signal<string[]>([]);
  readonly error = signal('');
  async ngOnInit(): Promise<void> {
    try {
      const page = await this.api.legal(this.slug());
      this.page.set(page);
      this.paragraphs.set(page.content.split(/\n\s*\n/).map(part => part.trim()).filter(Boolean));
    } catch (error) { this.error.set(problem(error, 'Bu metin şu an yayımlanmış değil.')); }
  }
}
