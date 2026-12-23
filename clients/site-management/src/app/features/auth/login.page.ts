import { Component, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';

@Component({
  selector: 'app-login',
  imports: [FormsModule, RouterLink, LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <h1>Tekrar hoş geldiniz</h1>
    <p class="muted mt-2">Site Takip hesabınızla giriş yapın.</p>
    <form class="stack mt-7" (ngSubmit)="submit()" #f="ngForm">
      <div class="field">
        <label for="email">E-posta</label>
        <input id="email" name="email" class="input" type="email" autocomplete="email" required [(ngModel)]="email" />
      </div>
      <div class="field">
        <div class="row justify-between"><label for="pw">Şifre</label><a routerLink="/sifremi-unuttum" class="text-sm font-semibold">Şifremi unuttum</a></div>
        <div class="relative">
          <input id="pw" name="pw" class="input pr-12" [type]="show() ? 'text' : 'password'" autocomplete="current-password" required [(ngModel)]="password" />
          <button type="button" class="btn btn-ghost btn-icon btn-sm absolute right-1 top-1/2 -translate-y-1/2" (click)="show.set(!show())" [attr.aria-label]="show() ? 'Şifreyi gizle' : 'Şifreyi göster'">
            <svg [lucideIcon]="show() ? 'eye-off' : 'eye'"></svg>
          </button>
        </div>
      </div>
      @if (error()) { <div class="alert alert-danger" role="alert"><svg lucideIcon="circle-x"></svg><span>{{ error() }}</span></div> }
      @if (unverified()) {
        <button type="button" class="btn btn-secondary btn-block" (click)="resend()" [disabled]="resending()"><svg lucideIcon="send"></svg>Doğrulama bağlantısını yeniden gönder</button>
      }
      <button class="btn btn-primary btn-block" type="submit" [disabled]="busy() || !f.valid">
        @if (busy()) { <svg lucideIcon="refresh-cw" class="animate-spin"></svg> } @else { <svg lucideIcon="log-in"></svg> } Giriş yap
      </button>
    </form>
    <p class="text-center muted text-sm mt-6">Hesabınız yok mu? <a routerLink="/kayit" class="font-bold">Ücretsiz hesap açın</a></p>
  `
})
export class LoginPage {
  private readonly session = inject(SessionService);
  private readonly router = inject(Router);
  private readonly toast = inject(ToastService);
  readonly r = input<string>();
  readonly invite = input<string>();
  email = ''; password = '';
  readonly show = signal(false);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  /** 07.12.2026: an account whose e-mail is not verified yet can ask for the link again from here. */
  readonly unverified = signal(false);
  readonly resending = signal(false);

  submit(): void {
    this.busy.set(true); this.error.set(null); this.unverified.set(false);
    this.session.login(this.email.trim(), this.password).subscribe({
      next: () => this.router.navigateByUrl(this.invite() ? `/davet/${this.invite()}` : this.r() && this.r()!.startsWith('/') ? this.r()! : '/panel'),
      error: e => {
        this.busy.set(false);
        this.error.set(errorText(e, 'E-posta ya da şifre hatalı.'));
        this.unverified.set((e as { error?: { code?: string } })?.error?.code === 'Auth.EmailNotConfirmed');
      }
    });
  }

  resend(): void {
    this.resending.set(true);
    this.session.resendVerification(this.email.trim()).subscribe({
      next: () => { this.resending.set(false); this.toast.success('Doğrulama bağlantısı e-posta adresinize gönderildi.'); },
      error: () => { this.resending.set(false); this.toast.info('Birkaç dakika sonra tekrar deneyin.'); }
    });
  }
}
