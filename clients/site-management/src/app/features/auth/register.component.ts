import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { PublicInvitationPreview, SiteAuthService } from '../../core/site-auth.service';
import { ThemeService } from '../../core/theme.service';
import { ToastService } from '../../core/toast.service';

@Component({
  selector: 'app-register',
  standalone: true,
  imports: [FormsModule, RouterLink],
  template: `
    <div class="min-h-screen flex items-center justify-center p-4">
      <div class="sm-card sm-card-accent-top w-full max-w-md p-6 sm:p-8 space-y-5">
        <div class="flex items-center justify-between">
          <a routerLink="/" class="font-extrabold text-lg no-underline" style="color: var(--ui-brand);">← Site Yönetimi</a>
          <button type="button" (click)="theme.toggle()" class="sm-btn-secondary px-3 py-1.5 text-sm">
            {{ theme.mode() === 'light' ? '🌙' : '☀️' }}
          </button>
        </div>

        @if (verificationSent()) {
          <div class="space-y-4 py-2 text-center">
            <div class="text-4xl">📧</div>
            <h1 class="text-2xl font-extrabold">E-posta Doğrulaması Gönderildi</h1>
            <p class="text-sm" style="color: var(--ui-text-muted);">
              <strong>{{ email }}</strong> adresine doğrulama bağlantısı gönderdik. Gelen kutunuzdaki bağlantıya tıkladıktan sonra giriş yapabilirsiniz.
            </p>
            <div class="flex flex-col gap-2 pt-2">
              <a routerLink="/login" class="sm-btn-primary w-full no-underline text-center">Giriş Ekranına Git</a>
              <button type="button" (click)="resend()" [disabled]="resending()" class="sm-btn-secondary w-full text-sm">
                {{ resending() ? 'Gönderiliyor…' : 'Doğrulama E-postasını Tekrar Gönder' }}
              </button>
            </div>
          </div>
        } @else {
          <div>
            <h1 class="text-2xl font-extrabold">Site Yönetimi Hesabı Oluştur</h1>
            <p class="text-sm mt-1" style="color: var(--ui-text-muted);">
              Bu hesap yalnızca Site Yönetimi içindir. Kayıt sonrası mevcut sitenize katılabilir veya yeni bina kurabilirsiniz.
            </p>
          </div>

          @if (invitePreview()?.isValid) {
            <div class="p-3.5 rounded-xl border text-sm space-y-1" style="border-color: var(--ui-brand); background: var(--ui-brand-soft);">
              <div class="font-extrabold" style="color: var(--ui-brand);">🎟️ {{ invitePreview()?.propertyName }} Daveti</div>
              <div style="color: var(--ui-text);">
                Davet edilen e-posta (<strong>{{ invitePreview()?.maskedEmail }}</strong>) ile kayıt olduğunuzda ek e-posta doğrulamasına gerek kalmadan anında giriş yapabilirsiniz.
              </div>
            </div>
          }

          @if (errorMessage()) {
            <div class="p-3 rounded-xl text-sm font-semibold" style="background: color-mix(in srgb, #dc2626 12%, transparent); color: #dc2626;">
              {{ errorMessage() }}
            </div>
          }

          <form (ngSubmit)="submit()" class="space-y-3.5">
            <div class="grid grid-cols-2 gap-3">
              <label class="block space-y-1">
                <span class="text-sm font-bold">Ad *</span>
                <input type="text" name="firstName" [(ngModel)]="firstName" required placeholder="Adınız"
                  class="w-full px-3.5 py-2.5 rounded-xl border text-sm"
                  style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
              </label>
              <label class="block space-y-1">
                <span class="text-sm font-bold">Soyad *</span>
                <input type="text" name="lastName" [(ngModel)]="lastName" required placeholder="Soyadınız"
                  class="w-full px-3.5 py-2.5 rounded-xl border text-sm"
                  style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
              </label>
            </div>

            <label class="block space-y-1">
              <span class="text-sm font-bold">E-posta *</span>
              <input type="email" name="email" [(ngModel)]="email" required placeholder="ornek@site.com"
                class="w-full px-3.5 py-2.5 rounded-xl border text-sm"
                style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>

            <label class="block space-y-1">
              <span class="text-sm font-bold">Telefon (Opsiyonel)</span>
              <input type="tel" name="phone" [(ngModel)]="phone" placeholder="05XX XXX XX XX"
                class="w-full px-3.5 py-2.5 rounded-xl border text-sm sm-mono"
                style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>

            <label class="block space-y-1">
              <span class="text-sm font-bold">Şifre (En az 8 karakter) *</span>
              <input type="password" name="password" [(ngModel)]="password" required minlength="8" placeholder="••••••••"
                class="w-full px-3.5 py-2.5 rounded-xl border text-sm"
                style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>

            <label class="block space-y-1">
              <span class="text-sm font-bold">Şifre Tekrar *</span>
              <input type="password" name="passwordConfirm" [(ngModel)]="passwordConfirm" required minlength="8" placeholder="••••••••"
                class="w-full px-3.5 py-2.5 rounded-xl border text-sm"
                style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>

            <label class="flex items-start gap-2.5 p-3 rounded-xl border text-xs cursor-pointer" style="border-color: var(--ui-border); background: var(--ui-page);">
              <input type="checkbox" name="acceptKvkk" [(ngModel)]="acceptKvkk" class="mt-0.5" required />
              <span>
                <strong>KVKK Aydınlatma Metni</strong> ve Kullanım Koşulları'nı okudum; kişisel verilerimin yalnızca Site Yönetimi hizmeti kapsamında işlenmesini onaylıyorum.
              </span>
            </label>

            <button type="submit" [disabled]="submitting()" class="sm-btn-primary w-full">
              {{ submitting() ? 'Hesap oluşturuluyor…' : 'Kaydol' }}
            </button>
          </form>

          <p class="text-sm text-center" style="color: var(--ui-text-muted);">
            Zaten hesabınız var mı?
            <a [routerLink]="['/login']" [queryParams]="inviteToken() ? { invite: inviteToken() } : null" class="font-bold no-underline" style="color: var(--ui-brand);">Giriş Yap</a>
          </p>
        }
      </div>
    </div>
  `
})
export class RegisterComponent implements OnInit {
  readonly theme = inject(ThemeService);
  private readonly auth = inject(SiteAuthService);
  private readonly toast = inject(ToastService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  firstName = '';
  lastName = '';
  email = '';
  phone = '';
  password = '';
  passwordConfirm = '';
  acceptKvkk = false;

  readonly inviteToken = signal<string | null>(null);
  readonly invitePreview = signal<PublicInvitationPreview | null>(null);
  readonly submitting = signal(false);
  readonly resending = signal(false);
  readonly verificationSent = signal(false);
  readonly errorMessage = signal<string | null>(null);

  ngOnInit(): void {
    const token = this.route.snapshot.queryParamMap.get('invite');
    if (token) {
      this.inviteToken.set(token);
      this.auth.previewInvitation(token).subscribe({
        next: preview => this.invitePreview.set(preview),
        error: () => {}
      });
    }
  }

  submit(): void {
    this.errorMessage.set(null);
    if (!this.firstName.trim() || !this.lastName.trim() || !this.email.trim()) {
      this.errorMessage.set('Ad, soyad ve e-posta alanları zorunludur.');
      return;
    }
    if (this.password.length < 8) {
      this.errorMessage.set('Şifreniz en az 8 karakter olmalıdır.');
      return;
    }
    if (this.password !== this.passwordConfirm) {
      this.errorMessage.set('Şifre ve şifre tekrar alanları eşleşmiyor.');
      return;
    }
    if (!this.acceptKvkk) {
      this.errorMessage.set('Devam etmek için KVKK Aydınlatma Metni onayı zorunludur.');
      return;
    }

    this.submitting.set(true);
    this.auth.register({
      email: this.email.trim(),
      password: this.password,
      firstName: this.firstName.trim(),
      lastName: this.lastName.trim(),
      phone: this.phone.trim() || undefined,
      inviteToken: this.inviteToken(),
      acceptKvkk: this.acceptKvkk
    }).subscribe({
      next: outcome => {
        this.submitting.set(false);
        if (outcome.verificationEmail === 'notRequired') {
          this.toast.show('success', 'Hesabınız doğrulandı! Şimdi giriş yapabilirsiniz.');
          void this.router.navigate(['/login'], { queryParams: this.inviteToken() ? { invite: this.inviteToken() } : undefined });
        } else {
          this.verificationSent.set(true);
          this.toast.show('success', 'Kayıt tamamlandı! E-posta adresinizi doğrulayın.');
        }
      },
      error: err => {
        this.submitting.set(false);
        const msg = err?.error?.message || err?.error?.description || 'Kayıt işlemi sırasında bir hata oluştu.';
        this.errorMessage.set(msg);
      }
    });
  }

  resend(): void {
    if (!this.email.trim()) return;
    this.resending.set(true);
    this.auth.resendVerificationEmail(this.email.trim()).subscribe({
      next: () => {
        this.resending.set(false);
        this.toast.show('success', 'Doğrulama bağlantısı yeniden gönderildi.');
      },
      error: () => {
        this.resending.set(false);
        this.toast.show('info', 'Birkaç dakika sonra tekrar deneyin.');
      }
    });
  }
}
