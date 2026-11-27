import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { PublicInvitationPreview, SiteAuthService } from '../../core/site-auth.service';
import { ThemeService } from '../../core/theme.service';
import { ToastService } from '../../core/toast.service';

@Component({
  selector: 'app-invite-accept',
  standalone: true,
  imports: [RouterLink],
  template: `
    <div class="min-h-screen flex items-center justify-center p-4">
      <div class="sm-card sm-card-accent-top w-full max-w-md p-6 sm:p-8 space-y-5">
        <div class="flex items-center justify-between">
          <a routerLink="/" class="font-extrabold text-sm no-underline" style="color: var(--ui-brand);">Site Yönetimi</a>
          <button type="button" (click)="theme.toggle()" class="sm-btn-secondary px-3 py-1.5 text-sm">
            {{ theme.mode() === 'light' ? '🌙' : '☀️' }}
          </button>
        </div>

        @if (loading()) {
          <p class="text-center py-6 text-sm" style="color: var(--ui-text-muted);">Davet bilgileri kontrol ediliyor…</p>
        } @else if (!preview()?.isValid) {
          <div class="text-center space-y-3 py-2">
            <div class="text-4xl">⚠️</div>
            <h1 class="text-xl font-extrabold">Davet Geçersiz</h1>
            <p class="text-sm" style="color: var(--ui-text-muted);">{{ preview()?.error || 'Davet linki iptal edilmiş veya süresi dolmuş.' }}</p>
            <a routerLink="/login" class="sm-btn-secondary w-full inline-block no-underline">Giriş Ekranına Git</a>
          </div>
        } @else {
          <div class="space-y-3">
            <span class="ui-status ui-status--info">{{ roleLabel(preview()?.role) }}</span>
            <h1 class="text-2xl font-extrabold">{{ preview()?.propertyName }} Daveti</h1>
            <p class="text-sm" style="color: var(--ui-text-muted);">
              <strong>{{ preview()?.maskedEmail }}</strong> adresi için bu siteye <strong>{{ roleLabel(preview()?.role) }}</strong> olarak davet edildiniz.
            </p>
          </div>

          @if (auth.accessToken()) {
            <button type="button" (click)="acceptNow()" [disabled]="accepting()" class="sm-btn-primary w-full">
              {{ accepting() ? 'Kabul ediliyor…' : 'Daveti Kabul Et ve Siteye Katıl →' }}
            </button>
          } @else {
            <div class="space-y-2.5 pt-2">
              <a [routerLink]="['/register']" [queryParams]="{ invite: token() }" class="sm-btn-primary w-full inline-block text-center no-underline">
                Bu Davetle Hesap Oluştur (E-posta Onaysız)
              </a>
              <a [routerLink]="['/login']" [queryParams]="{ invite: token() }" class="sm-btn-secondary w-full inline-block text-center no-underline">
                Zaten Hesabım Var, Giriş Yap
              </a>
            </div>
          }
        }
      </div>
    </div>
  `
})
export class InviteAcceptComponent implements OnInit {
  readonly theme = inject(ThemeService);
  readonly auth = inject(SiteAuthService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly toast = inject(ToastService);

  readonly token = signal('');
  readonly loading = signal(true);
  readonly accepting = signal(false);
  readonly preview = signal<PublicInvitationPreview | null>(null);

  ngOnInit(): void {
    const t = this.route.snapshot.paramMap.get('token') ?? '';
    this.token.set(t);
    this.auth.previewInvitation(t).subscribe({
      next: p => {
        this.preview.set(p);
        this.loading.set(false);
      },
      error: () => {
        this.preview.set({ isValid: false, error: 'Davet bilgisi okunamadı.' });
        this.loading.set(false);
      }
    });
  }

  acceptNow(): void {
    this.accepting.set(true);
    this.auth.acceptInvitation(this.token()).subscribe({
      next: () => {
        this.accepting.set(false);
        this.toast.show('success', 'Davet kabul edildi! Profil/panele yönlendiriliyorsunuz.');
        void this.router.navigateByUrl('/onboarding/profile');
      },
      error: err => {
        this.accepting.set(false);
        this.toast.show('error', err?.error?.message || 'Davet kabul edilemedi.');
      }
    });
  }

  roleLabel(role?: number | null): string {
    switch (role) {
      case 1: return 'Site Yöneticisi';
      case 2: return 'Yönetim Kurulu';
      case 3: return 'Denetmen';
      case 4: return 'Mülk Sahibi';
      case 5: return 'Kiracı';
      default: return 'Üye';
    }
  }
}
