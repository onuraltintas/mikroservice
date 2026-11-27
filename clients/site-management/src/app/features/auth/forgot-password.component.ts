import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { SiteAuthService } from '../../core/site-auth.service';
import { ThemeService } from '../../core/theme.service';
import { ToastService } from '../../core/toast.service';

@Component({
  selector: 'app-forgot-password',
  standalone: true,
  imports: [FormsModule, RouterLink],
  template: `
    <div class="min-h-screen flex items-center justify-center p-4">
      <div class="sm-card sm-card-accent-top w-full max-w-md p-6 sm:p-8 space-y-5">
        <div class="flex items-center justify-between">
          <a routerLink="/login" class="font-extrabold text-sm no-underline" style="color: var(--ui-brand);">← Giriş Ekranı</a>
          <button type="button" (click)="theme.toggle()" class="sm-btn-secondary px-3 py-1.5 text-sm">
            {{ theme.mode() === 'light' ? '🌙' : '☀️' }}
          </button>
        </div>

        @if (resetMode()) {
          <div>
            <h1 class="text-2xl font-extrabold">Yeni Şifre Belirle</h1>
            <p class="text-sm mt-1" style="color: var(--ui-text-muted);">Hesabınız için en az 8 karakterli yeni bir şifre belirleyin.</p>
          </div>

          <form (ngSubmit)="submitReset()" class="space-y-4">
            <label class="block space-y-1">
              <span class="text-sm font-bold">E-posta</span>
              <input type="email" name="email" [(ngModel)]="email" required
                class="w-full px-3.5 py-2.5 rounded-xl border text-sm"
                style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>
            <label class="block space-y-1">
              <span class="text-sm font-bold">Yeni Şifre</span>
              <input type="password" name="newPassword" [(ngModel)]="newPassword" required minlength="8" placeholder="••••••••"
                class="w-full px-3.5 py-2.5 rounded-xl border text-sm"
                style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>
            <label class="block space-y-1">
              <span class="text-sm font-bold">Yeni Şifre Tekrar</span>
              <input type="password" name="confirmPassword" [(ngModel)]="confirmPassword" required minlength="8" placeholder="••••••••"
                class="w-full px-3.5 py-2.5 rounded-xl border text-sm"
                style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>
            <button type="submit" [disabled]="submitting()" class="sm-btn-primary w-full">
              {{ submitting() ? 'Güncelleniyor…' : 'Şifremi Güncelle' }}
            </button>
          </form>
        } @else if (sent()) {
          <div class="text-center space-y-4 py-2">
            <div class="text-4xl">🔐</div>
            <h1 class="text-2xl font-extrabold">Sıfırlama Bağlantısı Gönderildi</h1>
            <p class="text-sm" style="color: var(--ui-text-muted);">
              Eğer <strong>{{ email }}</strong> adresi sistemimizde kayıtlıysa, şifre sıfırlama bağlantısı gelen kutunuza gönderildi.
            </p>
            <a routerLink="/login" class="sm-btn-primary w-full inline-block no-underline">Giriş Ekranına Dön</a>
          </div>
        } @else {
          <div>
            <h1 class="text-2xl font-extrabold">Şifremi Unuttum</h1>
            <p class="text-sm mt-1" style="color: var(--ui-text-muted);">Kayıtlı e-posta adresinizi girin, şifre sıfırlama bağlantısı gönderelim.</p>
          </div>

          <form (ngSubmit)="submitForgot()" class="space-y-4">
            <label class="block space-y-1">
              <span class="text-sm font-bold">E-posta Adresi</span>
              <input type="email" name="email" [(ngModel)]="email" required placeholder="ornek@site.com"
                class="w-full px-3.5 py-2.5 rounded-xl border text-sm"
                style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>
            <button type="submit" [disabled]="submitting()" class="sm-btn-primary w-full">
              {{ submitting() ? 'Gönderiliyor…' : 'Sıfırlama Bağlantısı Gönder' }}
            </button>
          </form>
        }
      </div>
    </div>
  `
})
export class ForgotPasswordComponent implements OnInit {
  readonly theme = inject(ThemeService);
  private readonly auth = inject(SiteAuthService);
  private readonly toast = inject(ToastService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  email = '';
  token = '';
  newPassword = '';
  confirmPassword = '';

  readonly resetMode = signal(false);
  readonly sent = signal(false);
  readonly submitting = signal(false);

  ngOnInit(): void {
    const t = this.route.snapshot.queryParamMap.get('token');
    const e = this.route.snapshot.queryParamMap.get('email');
    if (e) this.email = e;
    if (t) {
      this.token = t;
      this.resetMode.set(true);
    }
  }

  submitForgot(): void {
    if (!this.email.trim()) return;
    this.submitting.set(true);
    this.auth.forgotPassword(this.email.trim()).subscribe({
      next: () => {
        this.submitting.set(false);
        this.sent.set(true);
      },
      error: () => {
        this.submitting.set(false);
        this.sent.set(true); // account enumeration önleme
      }
    });
  }

  submitReset(): void {
    if (this.newPassword.length < 8 || this.newPassword !== this.confirmPassword) {
      this.toast.show('error', 'Şifreler en az 8 karakter olmalı ve eşleşmelidir.');
      return;
    }
    this.submitting.set(true);
    this.auth.resetPassword(this.email.trim(), this.token, this.newPassword).subscribe({
      next: () => {
        this.submitting.set(false);
        this.toast.show('success', 'Şifreniz güncellendi! Yeni şifrenizle giriş yapabilirsiniz.');
        void this.router.navigateByUrl('/login');
      },
      error: err => {
        this.submitting.set(false);
        this.toast.show('error', err?.error?.message || 'Sıfırlama bağlantısı geçersiz veya süresi dolmuş.');
      }
    });
  }
}
