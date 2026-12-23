import { Component, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { AuthLayoutComponent } from '../account/auth-layout';
import { GoogleButtonComponent, GoogleSignup } from '../account/google';
import { LearningSession, SessionAnswer, problem } from '../session';
import { SignUpApi, problemCode } from '../signup-api';

type Stage = 'form' | 'verify' | 'setup' | 'recovery-codes';

/**
 * /giris (11.12.2026): e-mail and password or Google, "Beni hatırla", two-step sign-in (code, recovery code, first
 * set-up with its recovery codes) and a resend link for an e-mail that is not verified yet, as on the other products.
 */
@Component({
  selector: 'mo-login', standalone: true, imports: [FormsModule, RouterLink, AuthLayoutComponent, GoogleButtonComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `<mo-auth-layout>
    @switch (stage()) {
      @case ('form') {
        <div class="ds-auth__heading"><h1 class="ds-auth__title">Giriş yap</h1>
          <p class="ds-auth__lead">maxkoç ya da Master Hızlı Okuma hesabınla da girebilirsin; önce <a class="ds-link" routerLink="/kayit">kayıt ol</a> sayfasında aynı e-postayı yaz.</p></div>
        @if (resent()) { <p class="mo-success" role="status">Doğrulama bağlantısını yeniden gönderdik. Gelen kutuna bak.</p> }
        <form class="ds-auth__form" (ngSubmit)="login()" novalidate>
          <label class="ds-field"><span class="ds-field__label">E-posta</span>
            <input class="ds-input" type="email" name="email" [(ngModel)]="email" autocomplete="username" required></label>
          <div class="ds-field">
            <span class="ds-field__row"><label for="password">Şifre</label><a class="ds-link" routerLink="/sifremi-unuttum">Şifremi unuttum</a></span>
            <span class="ds-input-wrap">
              <input class="ds-input" id="password" [type]="showPassword() ? 'text' : 'password'" name="password" [(ngModel)]="password" autocomplete="current-password" required>
              <button type="button" class="ds-input-action" (click)="showPassword.set(!showPassword())"
                [attr.aria-label]="showPassword() ? 'Şifreyi gizle' : 'Şifreyi göster'" [attr.aria-pressed]="showPassword()">
                <svg width="20" height="20" viewBox="0 0 24 24" aria-hidden="true">
                  <path d="M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12z" fill="none" stroke="currentColor" stroke-width="2"></path>
                  <circle cx="12" cy="12" r="3" fill="none" stroke="currentColor" stroke-width="2"></circle>
                  @if (showPassword()) { <path d="M4 4l16 16" stroke="currentColor" stroke-width="2" stroke-linecap="round"></path> }
                </svg>
              </button>
            </span>
          </div>
          <label class="ds-check"><input type="checkbox" name="remember" [(ngModel)]="remember"> Beni hatırla</label>
          @if (error()) {
            <div class="ds-alert" role="alert"><span>{{ error() }}</span>
              @if (unverified()) { <button type="button" class="ds-btn ds-btn--quiet" (click)="resend()" [disabled]="busy()">Bağlantıyı yeniden gönder</button> }
            </div>
          }
          <button class="ds-btn ds-btn--primary ds-btn--large ds-btn--block" type="submit" [disabled]="busy()">{{ busy() ? 'Giriş yapılıyor' : 'Giriş yap' }}</button>
        </form>
        <p class="ds-divider">ya da</p>
        <mo-google-button (token)="google($event)" />
        <div class="ds-auth__footer"><span>Hesabın yok mu? <a class="ds-link" routerLink="/kayit">Kayıt ol</a></span></div>
      }
      @case ('verify') {
        <div class="ds-auth__heading"><h1 class="ds-auth__title">Girişini doğrula</h1>
          <p class="ds-auth__lead">Doğrulama uygulamandaki altı haneli kodu yaz.</p></div>
        <form class="ds-auth__form" (ngSubmit)="verify()" novalidate>
          @if (useRecovery()) {
            <label class="ds-field"><span class="ds-field__label">Tek kullanımlık kurtarma kodu</span>
              <input class="ds-input" name="recovery" [(ngModel)]="recovery" autocomplete="one-time-code"></label>
          } @else {
            <label class="ds-field"><span class="ds-field__label">Altı haneli kod</span>
              <input class="ds-input ds-input--code" name="code" [(ngModel)]="code" inputmode="numeric" autocomplete="one-time-code" maxlength="6"></label>
          }
          <button type="button" class="ds-btn ds-btn--quiet" (click)="useRecovery.set(!useRecovery()); error.set('')">{{ useRecovery() ? 'Uygulamadaki kodu yaz' : 'Kurtarma koduyla gir' }}</button>
          @if (error()) { <p class="ds-alert" role="alert">{{ error() }}</p> }
          <button class="ds-btn ds-btn--primary ds-btn--large ds-btn--block" type="submit" [disabled]="busy()">Doğrula ve devam et</button>
        </form>
        <button type="button" class="ds-btn ds-btn--quiet" (click)="restart()">Başka bir hesapla gir</button>
      }
      @case ('setup') {
        <div class="ds-auth__heading"><h1 class="ds-auth__title">İki adımlı doğrulamayı kur</h1>
          <p class="ds-auth__lead">Hesabın için iki adımlı doğrulama gerekiyor. Doğrulama uygulamana (Google Authenticator, Microsoft Authenticator gibi) bu anahtarı ekle, sonra uygulamanın gösterdiği kodu yaz.</p></div>
        <div class="ds-field"><span class="ds-field__label">Kurulum anahtarı</span><code class="ds-code">{{ secret() }}</code></div>
        <form class="ds-auth__form" (ngSubmit)="enable()" novalidate>
          <label class="ds-field"><span class="ds-field__label">Altı haneli kod</span>
            <input class="ds-input ds-input--code" name="code" [(ngModel)]="code" inputmode="numeric" autocomplete="one-time-code" maxlength="6"></label>
          @if (error()) { <p class="ds-alert" role="alert">{{ error() }}</p> }
          <button class="ds-btn ds-btn--primary ds-btn--large ds-btn--block" type="submit" [disabled]="busy()">Kur ve devam et</button>
        </form>
      }
      @case ('recovery-codes') {
        <div class="ds-auth__heading"><h1 class="ds-auth__title">Kurtarma kodların</h1>
          <p class="ds-auth__lead">Telefonuna ulaşamazsan bu kodlarla girersin. Her kod bir kez kullanılır; güvenli bir yere kaydet.</p></div>
        <ul class="ds-code-list">@for (item of recoveryCodes(); track item) { <li><code>{{ item }}</code></li> }</ul>
        <button type="button" class="ds-btn ds-btn--primary ds-btn--large ds-btn--block" (click)="done()">Kaydettim, devam et</button>
      }
    }
  </mo-auth-layout>`
})
export class LoginPage implements OnInit {
  private readonly session = inject(LearningSession);
  private readonly signUp = inject(SignUpApi);
  private readonly googleSignup = inject(GoogleSignup);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  readonly stage = signal<Stage>('form');
  readonly busy = signal(false);
  readonly error = signal('');
  readonly unverified = signal(false);
  readonly resent = signal(false);
  readonly showPassword = signal(false);
  readonly useRecovery = signal(false);
  readonly secret = signal('');
  readonly recoveryCodes = signal<string[]>([]);
  email = ''; password = ''; remember = true; code = ''; recovery = '';
  private challenge = '';
  private setupToken = '';

  async ngOnInit(): Promise<void> {
    // Already signed in (a reload of /giris): straight to the panel.
    if (this.session.signedIn() || await this.session.refresh()) await this.done();
  }

  async login(): Promise<void> {
    if (!this.email.trim().includes('@') || !this.password) { this.error.set('E-posta adresini ve şifreni yaz.'); return; }
    await this.run(() => this.session.login(this.email.trim(), this.password, this.remember));
  }

  async google(idToken: string): Promise<void> {
    await this.run(async () => {
      const answer = await this.session.google(idToken);
      if (answer.registrationToken) {
        // A Google account without maxöğren: the texts come first, then Identity opens the account.
        this.googleSignup.start(answer.registrationToken);
        await this.router.navigateByUrl('/kayit/google');
      }
      return answer;
    }, true);
  }

  async verify(): Promise<void> {
    const code = this.code.trim();
    const recovery = this.recovery.trim();
    if (this.useRecovery() ? !recovery : !/^\d{6}$/.test(code)) {
      this.error.set(this.useRecovery() ? 'Kurtarma kodlarından birini yaz.' : 'Uygulamadaki altı haneli kodu yaz.');
      return;
    }
    await this.run(async () => {
      await this.session.verifyMfa(this.challenge, this.useRecovery() ? null : code, this.useRecovery() ? recovery : null);
      return {};
    });
  }

  async enable(): Promise<void> {
    if (!/^\d{6}$/.test(this.code.trim())) { this.error.set('Uygulamadaki altı haneli kodu yaz.'); return; }
    await this.run(async () => ({ recoveryCodes: await this.session.enableMfa(this.challenge, this.setupToken, this.code.trim()) }));
  }

  async resend(): Promise<void> {
    this.busy.set(true);
    try { await this.signUp.resendVerification(this.email.trim()); this.resent.set(true); this.error.set(''); this.unverified.set(false); }
    catch (error) { this.error.set(problem(error, 'Bağlantı gönderilemedi. Biraz sonra yeniden dene.')); }
    finally { this.busy.set(false); }
  }

  restart(): void {
    this.stage.set('form'); this.code = ''; this.recovery = ''; this.challenge = ''; this.error.set(''); this.useRecovery.set(false);
  }

  async done(): Promise<void> {
    const back = this.route.snapshot.queryParamMap.get('donus');
    await this.router.navigateByUrl(back && back.startsWith('/') && !back.startsWith('//') ? back : '/');
  }

  private async run(call: () => Promise<SessionAnswer>, google = false): Promise<void> {
    this.busy.set(true); this.error.set(''); this.unverified.set(false); this.resent.set(false);
    try { await this.handle(await call()); }
    catch (error) {
      this.unverified.set(!google && problemCode(error) === 'Auth.EmailNotConfirmed');
      this.error.set(google ? googleProblem(error) : loginProblem(error));
    } finally { this.busy.set(false); }
  }

  private async handle(answer: SessionAnswer): Promise<void> {
    this.code = ''; this.recovery = '';
    if (answer.registrationToken) return;
    if (answer.requiresMfa && answer.mfaChallengeToken) {
      this.challenge = answer.mfaChallengeToken;
      this.password = '';
      if (answer.mfaEnrollmentRequired) {
        const setup = await this.session.startMfaSetup(this.challenge);
        this.secret.set(setup.secret);
        this.setupToken = setup.setupToken;
        this.stage.set('setup');
      } else this.stage.set('verify');
      return;
    }
    this.password = '';
    if (answer.recoveryCodes?.length) { this.recoveryCodes.set(answer.recoveryCodes); this.stage.set('recovery-codes'); return; }
    await this.done();
  }
}

/** What a student can do about a failed sign-in (Identity's codes, as on maxkampüs). */
export function loginProblem(error: unknown): string {
  switch (problemCode(error)) {
    case 'Auth.NoRoleForProduct':
    case 'Auth.ProductAccessDenied':
      return 'Bu hesap maxöğren\'e kayıtlı değil. maxkoç ya da Master Hızlı Okuma hesabınla katılmak için Kayıt ol sayfasında aynı e-posta ve şifreyi yaz.';
    case 'Auth.EmailNotConfirmed':
      return 'E-posta adresin henüz doğrulanmadı. Gelen kutundaki bağlantıya tıkla; e-posta gelmediyse yeniden gönderelim.';
    case 'Auth.InvalidMfaCode':
      return 'Kod doğru değil ya da süresi geçti. Uygulamadaki yeni kodu yaz.';
    default:
      return problem(error, 'Giriş yapılamadı. E-posta adresini ve şifreni kontrol et.');
  }
}

export function googleProblem(error: unknown): string {
  switch (problemCode(error)) {
    case 'Auth.NoRoleForProduct':
    case 'Auth.ProductAccessDenied':
      return 'Bu Google hesabının e-postasıyla maxkoç ya da Master Hızlı Okuma\'da bir hesabın var. maxöğren\'e katılmak için Kayıt ol sayfasında o hesabın e-posta ve şifresini yaz.';
    case 'Auth.ExternalLoginLinkRequired':
      return 'Bu e-postayla şifreli bir hesabın var. E-posta ve şifrenle giriş yap.';
    default:
      return problem(error, 'Google ile giriş yapılamadı. Yeniden dene.');
  }
}
