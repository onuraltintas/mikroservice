import { Component, OnInit, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { problem } from '../session';
import { LEARNING_LEGAL_SLUGS, LegalAcceptance, LegalPage, PASSWORD_RULE, SignUpApi, passwordLooksValid, problemCode } from '../signup-api';

/**
 * 11.12.2026: /kayit. A student opens a maxöğren account (name, e-mail, password, the three texts). A maxkoç or Hızlı Okuma
 * account joins with the same e-mail and its own password. A new account confirms its e-mail before signing in.
 */
@Component({
  selector: 'mo-register', standalone: true, imports: [FormsModule, RouterLink],
  template: `<section class="account card reveal" aria-labelledby="register-title">
    @if (done(); as outcome) {
      <h1 id="register-title">{{ outcome === 'sent' ? 'E-postanı doğrula' : 'Hesabın hazır' }}</h1>
      @if (outcome === 'sent') {
        <p>{{ email }} adresine bir bağlantı gönderdik. Bağlantıya tıklayınca hesabın doğrulanır, sonra giriş yaparsın.</p>
        <p class="muted">E-posta birkaç dakika içinde gelir. Gelmediyse istenmeyen e-posta klasörüne bak.</p>
        @if (resent()) { <p class="ok" role="status">Bağlantı yeniden gönderildi.</p> }
        @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
        <button type="button" (click)="resend()" [disabled]="busy()">Bağlantıyı yeniden gönder</button>
      } @else {
        <p>Diğer eduivme hesabın maxöğren'e eklendi. Aynı e-posta ve şifreyle giriş yap.</p>
        <a class="button primary" routerLink="/giris">Giriş yap</a>
      }
    } @else {
      <h1 id="register-title">maxöğren'e kayıt ol</h1>
      <p class="lead">Konu anlatımları, etkinlikler ve testlerle çalışmaya başla.</p>
      <form class="field" (ngSubmit)="submit()" novalidate>
        <label>Adın<input name="firstName" autocomplete="given-name" maxlength="100" [(ngModel)]="firstName" [attr.aria-invalid]="!!errors()['firstName']"></label>
        @if (errors()['firstName']; as e) { <p class="field-error">{{ e }}</p> }
        <label>Soyadın<input name="lastName" autocomplete="family-name" maxlength="100" [(ngModel)]="lastName" [attr.aria-invalid]="!!errors()['lastName']"></label>
        @if (errors()['lastName']; as e) { <p class="field-error">{{ e }}</p> }
        <label>E-posta<input name="email" type="email" autocomplete="email" maxlength="254" [(ngModel)]="email" [attr.aria-invalid]="!!errors()['email']"></label>
        @if (errors()['email']; as e) { <p class="field-error">{{ e }}</p> }
        <label>Şifre<input name="password" type="password" autocomplete="new-password" [(ngModel)]="password" [attr.aria-invalid]="!!errors()['password']">
          <small class="muted">{{ rule }} maxkoç ya da Master Hızlı Okuma hesabın varsa onun şifresini yaz.</small></label>
        @if (errors()['password']; as e) { <p class="field-error">{{ e }}</p> }
        <label>Şifre (tekrar)<input name="again" type="password" autocomplete="new-password" [(ngModel)]="again" [attr.aria-invalid]="!!errors()['again']"></label>
        @if (errors()['again']; as e) { <p class="field-error">{{ e }}</p> }
        @if (needsCode()) {
          <label>Mevcut hesabının doğrulama kodu<input name="mfaCode" inputmode="numeric" autocomplete="one-time-code" maxlength="6" [(ngModel)]="mfaCode"></label>
        }
        <fieldset class="consents">
          <legend>Onaylar</legend>
          @if (legalError()) { <p class="alert" role="alert">{{ legalError() }}</p> }
          @for (page of pages(); track page.slug) {
            <label class="check"><input type="checkbox" [checked]="accepted.has(page.slug)" (change)="toggle(page, $any($event.target).checked)">
              <span><a [routerLink]="['/yasal', page.slug]" target="_blank" rel="noopener">{{ page.title }}</a>
                {{ page.slug === 'learning-terms' ? 'metnini kabul ediyorum.' : 'metnini okudum.' }}</span></label>
          }
        </fieldset>
        @if (errors()['legal']; as e) { <p class="field-error">{{ e }}</p> }
        @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
        <button type="submit" class="primary" [disabled]="busy() || !!legalError()">{{ busy() ? 'Hesap açılıyor…' : 'Hesabımı aç' }}</button>
      </form>
      <p class="muted">Hesabın var mı? <a routerLink="/giris">Giriş yap</a></p>
    }
  </section>`,
  styles: [`.account{max-width:520px;margin:5vh auto}.consents{border:0;padding:0;margin:0;display:grid;gap:10px}.consents legend{font-weight:600;margin-bottom:6px}
    .check{display:flex;gap:10px;align-items:flex-start;min-height:44px;line-height:1.5}.check input{flex:none;margin-top:4px;inline-size:18px;block-size:18px}
    .field-error{color:var(--ds-danger);margin:-6px 0 0}small{display:block;font-weight:400;margin-top:4px}`]
})
export class RegisterPage implements OnInit {
  private readonly api = inject(SignUpApi);
  readonly pages = signal<LegalPage[]>([]);
  readonly legalError = signal('');
  readonly errors = signal<Record<string, string>>({});
  readonly error = signal('');
  readonly busy = signal(false);
  readonly needsCode = signal(false);
  readonly done = signal<'sent' | 'notRequired' | null>(null);
  readonly resent = signal(false);
  readonly rule = PASSWORD_RULE;
  readonly accepted = new Set<string>();
  firstName = ''; lastName = ''; email = ''; password = ''; again = ''; mfaCode = '';

  async ngOnInit(): Promise<void> {
    try { this.pages.set(await Promise.all(LEARNING_LEGAL_SLUGS.map(slug => this.api.legal(slug)))); }
    catch { this.legalError.set('Kayıt için gereken metinler şu an yüklenemedi, bu yüzden kayıt kapalı. Biraz sonra yeniden dene.'); }
  }

  toggle(page: LegalPage, on: boolean): void { if (on) this.accepted.add(page.slug); else this.accepted.delete(page.slug); }

  private acceptances(): LegalAcceptance[] | null {
    const pages = this.pages();
    return pages.length === LEARNING_LEGAL_SLUGS.length && pages.every(page => this.accepted.has(page.slug))
      ? pages.map(page => ({ slug: page.slug, version: page.version })) : null;
  }

  async submit(): Promise<void> {
    const errors: Record<string, string> = {};
    if (!this.firstName.trim()) errors['firstName'] = 'Adını yaz.';
    if (!this.lastName.trim()) errors['lastName'] = 'Soyadını yaz.';
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(this.email.trim())) errors['email'] = 'Geçerli bir e-posta adresi yaz.';
    if (!this.password) errors['password'] = 'Şifreni yaz.';
    else if (this.password !== this.again) errors['again'] = 'İki şifre aynı değil; ikinci kutuya aynı şifreyi yaz.';
    const legal = this.acceptances();
    if (!legal) errors['legal'] = 'Devam etmek için metinleri okuyup onayla.';
    this.errors.set(errors); this.error.set('');
    if (Object.keys(errors).length) return;
    this.busy.set(true);
    try {
      const outcome = await this.api.register({ firstName: this.firstName.trim(), lastName: this.lastName.trim(), email: this.email.trim(),
        password: this.password, legalAcceptances: legal!, mfaCode: this.needsCode() ? this.mfaCode.trim() : null });
      this.password = ''; this.again = '';
      this.done.set(outcome.verificationEmail);
    } catch (error) {
      const code = problemCode(error);
      if (code === 'Auth.ExistingAccountMfaRequired') this.needsCode.set(true);
      this.error.set(code === 'Identity.UserExists'
        ? 'Bu e-postayla maxöğren hesabın var. Giriş yap; şifreni hatırlamıyorsan yenile.'
        : problem(error, passwordLooksValid(this.password) ? 'Hesap açılamadı. Bilgilerini denetleyip yeniden dene.' : PASSWORD_RULE));
    } finally { this.busy.set(false); }
  }

  async resend(): Promise<void> {
    this.busy.set(true); this.error.set('');
    try { await this.api.resendVerification(this.email.trim()); this.resent.set(true); }
    catch (error) { this.error.set(problem(error, 'Bağlantı gönderilemedi. Biraz sonra yeniden dene.')); }
    finally { this.busy.set(false); }
  }
}

/** /eposta-dogrula?userId=&token=: the link of the verification e-mail; then sign-in. */
@Component({
  selector: 'mo-verify', standalone: true, imports: [RouterLink],
  template: `<section class="account card reveal" aria-labelledby="verify-title">
    <h1 id="verify-title">E-posta doğrulama</h1>
    @if (state() === 'working') { <p role="status">Doğrulanıyor…</p> }
    @else if (state() === 'ok') {
      <p class="ok" role="status">{{ already() ? 'Adresin daha önce doğrulanmış.' : 'E-posta adresin doğrulandı.' }} Artık giriş yapabilirsin.</p>
      <a class="button primary" routerLink="/giris">Giriş yap</a>
    } @else {
      <p class="alert" role="alert">{{ message() }}</p>
      <a routerLink="/kayit">Kayıt sayfasından yeni bağlantı iste</a>
    }
  </section>`,
  styles: [`.account{max-width:520px;margin:5vh auto;display:grid;gap:14px}`]
})
export class VerifyEmailPage implements OnInit {
  private readonly api = inject(SignUpApi);
  readonly userId = input<string | undefined>();
  readonly token = input<string | undefined>();
  readonly state = signal<'working' | 'ok' | 'failed'>('working');
  readonly already = signal(false);
  readonly message = signal('');

  async ngOnInit(): Promise<void> {
    if (!this.userId() || !this.token()) { this.message.set('Bağlantı eksik ya da bozuk.'); this.state.set('failed'); return; }
    try {
      this.already.set((await this.api.confirmEmail(this.userId()!, this.token()!)).status === 'alreadyConfirmed');
      this.state.set('ok');
    } catch (error) {
      this.message.set(problemCode(error) === 'User.TokenExpired'
        ? 'Bağlantının süresi dolmuş. Yeni bir doğrulama bağlantısı iste.' : problem(error, 'Bağlantı geçersiz ya da süresi dolmuş.'));
      this.state.set('failed');
    }
  }
}

/** /sifremi-unuttum: a reset link to the address (the answer is the same whether the account exists or not). */
@Component({
  selector: 'mo-forgot', standalone: true, imports: [FormsModule, RouterLink],
  template: `<section class="account card reveal" aria-labelledby="forgot-title">
    <h1 id="forgot-title">Şifremi unuttum</h1>
    <p class="lead">Hesabının e-posta adresini yaz; şifre yenileme bağlantısı gönderelim.</p>
    @if (sent()) {
      <p class="ok" role="status">Bu adrese kayıtlı bir hesap varsa bağlantı birkaç dakika içinde gelir. Gelmediyse istenmeyen e-posta klasörüne bak.</p>
    } @else {
      <form class="field" (ngSubmit)="send()">
        <label>E-posta<input name="email" type="email" autocomplete="email" [(ngModel)]="email"></label>
        @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
        <button type="submit" class="primary" [disabled]="busy()">Bağlantı gönder</button>
      </form>
    }
    <p><a routerLink="/giris">Girişe dön</a></p>
  </section>`,
  styles: [`.account{max-width:520px;margin:5vh auto}`]
})
export class ForgotPasswordPage {
  private readonly api = inject(SignUpApi);
  readonly busy = signal(false);
  readonly sent = signal(false);
  readonly error = signal('');
  email = '';
  async send(): Promise<void> {
    if (!this.email.includes('@')) { this.error.set('Geçerli bir e-posta adresi yaz.'); return; }
    this.busy.set(true); this.error.set('');
    try { await this.api.forgotPassword(this.email.trim()); this.sent.set(true); }
    catch (error) { this.error.set(problem(error, 'Bağlantı gönderilemedi. Biraz sonra yeniden dene.')); }
    finally { this.busy.set(false); }
  }
}

/** /sifre-yenile?token=&email=: the link of the reset e-mail. */
@Component({
  selector: 'mo-reset', standalone: true, imports: [FormsModule, RouterLink],
  template: `<section class="account card reveal" aria-labelledby="reset-title">
    <h1 id="reset-title">Yeni şifre belirle</h1>
    @if (email()) { <p class="lead">{{ email() }} hesabı için.</p> }
    @if (done()) {
      <p class="ok" role="status">Şifren yenilendi. Yeni şifrenle giriş yapabilirsin.</p>
      <a class="button primary" routerLink="/giris">Giriş yap</a>
    } @else if (!token() || !email()) {
      <p class="alert" role="alert">Bağlantı eksik ya da bozuk. <a routerLink="/sifremi-unuttum">Yeni bir bağlantı iste</a>.</p>
    } @else {
      <form class="field" (ngSubmit)="save()">
        <label>Yeni şifre<input name="password" type="password" autocomplete="new-password" [(ngModel)]="password"><small class="muted">{{ rule }}</small></label>
        <label>Yeni şifre (tekrar)<input name="again" type="password" autocomplete="new-password" [(ngModel)]="again"></label>
        @if (error()) { <p class="alert" role="alert">{{ error() }} @if (expired()) { <a routerLink="/sifremi-unuttum">Yeni bağlantı iste</a> }</p> }
        <button type="submit" class="primary" [disabled]="busy()">Şifreyi kaydet</button>
      </form>
    }
  </section>`,
  styles: [`.account{max-width:520px;margin:5vh auto}small{display:block;font-weight:400;margin-top:4px}`]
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
  template: `<article class="account card reveal" aria-labelledby="legal-title">
    @if (page(); as p) {
      <h1 id="legal-title">{{ p.title }}</h1>
      <p class="muted">Sürüm {{ p.version }}</p>
      @for (part of paragraphs(); track $index) { <p class="text">{{ part }}</p> }
    } @else if (error()) { <h1 id="legal-title">Metin bulunamadı</h1><p class="alert" role="alert">{{ error() }}</p> }
    @else { <p role="status">Yükleniyor…</p> }
  </article>`,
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
