import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { LearningSession, problem } from '../session';

/** Giriş: e-posta ve şifre, gerekirse doğrulama kodu. */
@Component({
  selector: 'mo-login', standalone: true, imports: [FormsModule, RouterLink],
  template: `<section class="login card reveal" aria-labelledby="login-title">
    <h1 id="login-title">maxöğren'e giriş yap</h1>
    <p class="lead">Konu anlatımları, etkinlikler ve konu testleri seni bekliyor.</p>
    @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
    @if (!challenge()) {
      <form class="field" (ngSubmit)="login()">
        <label>E-posta<input name="email" type="email" autocomplete="username" required [(ngModel)]="email"></label>
        <label>Şifre<input name="password" type="password" autocomplete="current-password" required [(ngModel)]="password"></label>
        <button type="submit" class="primary" [disabled]="busy()">{{ busy() ? 'Giriş yapılıyor…' : 'Giriş yap' }}</button>
      </form>
    } @else {
      <form class="field" (ngSubmit)="verify()">
        <label>Doğrulama kodu<input name="code" inputmode="numeric" autocomplete="one-time-code" maxlength="6" required [(ngModel)]="code"></label>
        <button type="submit" class="primary" [disabled]="busy()">Doğrula</button>
      </form>
    }
    <p class="links"><a routerLink="/sifremi-unuttum">Şifremi unuttum</a></p>
    <p class="muted">Hesabın yok mu? <a routerLink="/kayit">Kayıt ol</a>. maxkoç ya da Master Hızlı Okuma hesabın varsa aynı e-postayla kayıt olup ona maxöğren'i eklersin.</p>
  </section>`,
  styles: [`.login{max-width:480px;margin:6vh auto}.links{margin:12px 0 0}`]
})
export class LoginPage {
  private readonly session = inject(LearningSession);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  email = ''; password = ''; code = '';
  readonly challenge = signal('');
  readonly busy = signal(false);
  readonly error = signal('');

  async login(): Promise<void> {
    await this.run(async () => {
      const answer = await this.session.login(this.email.trim(), this.password);
      this.password = '';
      if (answer.requiresMfa) {
        if (answer.mfaEnrollmentRequired || !answer.mfaChallengeToken) throw new Error('Bu hesapta iki adımlı doğrulama kurulumu gerekiyor.');
        this.challenge.set(answer.mfaChallengeToken);
      } else await this.done();
    });
  }

  async verify(): Promise<void> {
    await this.run(async () => { await this.session.verifyMfa(this.challenge(), this.code.trim()); await this.done(); });
  }

  private async done(): Promise<void> {
    const back = this.route.snapshot.queryParamMap.get('donus');
    await this.router.navigateByUrl(back && back.startsWith('/') && !back.startsWith('//') ? back : '/');
  }

  private async run(work: () => Promise<void>): Promise<void> {
    this.busy.set(true); this.error.set('');
    try { await work(); } catch (e) { this.error.set(problem(e, 'Giriş yapılamadı. Bilgilerini denetleyip yeniden dene.')); }
    finally { this.busy.set(false); }
  }
}
