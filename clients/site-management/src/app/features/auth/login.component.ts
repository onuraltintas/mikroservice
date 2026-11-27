import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { SiteAuthService } from '../../core/site-auth.service';
import { ThemeService } from '../../core/theme.service';
import { ToastService } from '../../core/toast.service';

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [FormsModule, RouterLink],
  template: `
    <div class="min-h-screen flex items-center justify-center p-4">
      <div class="sm-card sm-card-accent-top w-full max-w-md p-6 sm:p-8 space-y-6">
        <div class="flex items-center justify-between">
          <a routerLink="/" class="font-extrabold text-lg no-underline" style="color: var(--ui-brand);">← Site Yönetimi</a>
          <button type="button" (click)="theme.toggle()" class="sm-btn-secondary px-3 py-1.5 text-sm">
            {{ theme.mode() === 'light' ? '🌙' : '☀️' }}
          </button>
        </div>

        <div>
          <h1 class="text-2xl font-extrabold">Hesabınıza Giriş Yapın</h1>
          <p class="text-sm mt-1" style="color: var(--ui-text-muted);">Bina Yöneticisi, Denetmen veya Oturan/Malik olarak devam edin.</p>
        </div>

        @if (errorMessage()) {
          <div class="p-3 rounded-xl text-sm font-semibold" style="background: color-mix(in srgb, #dc2626 12%, transparent); color: #dc2626;">
            {{ errorMessage() }}
          </div>
        }

        <form (ngSubmit)="submit()" class="space-y-4">
          <label class="block space-y-1.5">
            <span class="text-sm font-bold">E-posta Adresi</span>
            <input type="email" name="email" [(ngModel)]="email" required placeholder="ornek@site.com"
              class="w-full px-3.5 py-2.5 rounded-xl border text-sm"
              style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
          </label>

          <label class="block space-y-1.5">
            <div class="flex items-center justify-between">
              <span class="text-sm font-bold">Şifre</span>
              <a routerLink="/forgot-password" class="text-xs font-bold no-underline" style="color: var(--ui-brand);">Şifremi Unuttum</a>
            </div>
            <input type="password" name="password" [(ngModel)]="password" required placeholder="••••••••"
              class="w-full px-3.5 py-2.5 rounded-xl border text-sm"
              style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
          </label>

          <button type="submit" [disabled]="submitting()" class="sm-btn-primary w-full">
            {{ submitting() ? 'Giriş yapılıyor…' : 'Giriş Yap' }}
          </button>
        </form>

        <p class="text-sm text-center" style="color: var(--ui-text-muted);">
          Henüz hesabınız yok mu?
          <a [routerLink]="['/register']" [queryParams]="inviteToken() ? { invite: inviteToken() } : null" class="font-bold no-underline" style="color: var(--ui-brand);">Hesap Oluştur</a>
        </p>
      </div>
    </div>
  `
})
export class LoginComponent implements OnInit {
  readonly theme = inject(ThemeService);
  private readonly auth = inject(SiteAuthService);
  private readonly toast = inject(ToastService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  email = '';
  password = '';
  readonly inviteToken = signal<string | null>(null);
  readonly submitting = signal(false);
  readonly errorMessage = signal<string | null>(null);

  ngOnInit(): void {
    this.inviteToken.set(this.route.snapshot.queryParamMap.get('invite'));
  }

  submit(): void {
    this.errorMessage.set(null);
    this.submitting.set(true);
    this.auth.login(this.email.trim(), this.password).subscribe({
      next: () => {
        const token = this.inviteToken();
        if (token) {
          this.auth.acceptInvitation(token).subscribe({
            next: () => this.routeAfterLogin(),
            error: () => this.routeAfterLogin()
          });
        } else {
          this.routeAfterLogin();
        }
      },
      error: err => {
        this.submitting.set(false);
        const msg = err?.error?.message || err?.error?.description;
        if (msg) {
          this.errorMessage.set(msg);
        } else {
          this.toast.show('info', 'Identity servisi çevrimdışı; ilk giriş profil tamamlama ekranı açılıyor.');
          void this.router.navigateByUrl('/onboarding/profile');
        }
      }
    });
  }

  private routeAfterLogin(): void {
    this.auth.getMyOnboardingState().subscribe({
      next: state => {
        this.submitting.set(false);
        if (!state.profile.isProfileCompleted) {
          void this.router.navigateByUrl('/onboarding/profile');
        } else if (state.activeMemberships.length > 0) {
          void this.router.navigateByUrl('/portal');
        } else {
          void this.router.navigateByUrl('/onboarding/join');
        }
      },
      error: () => {
        this.submitting.set(false);
        void this.router.navigateByUrl('/onboarding/profile');
      }
    });
  }
}
