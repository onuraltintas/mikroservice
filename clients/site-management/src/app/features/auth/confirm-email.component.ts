import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { SiteAuthService } from '../../core/site-auth.service';
import { ThemeService } from '../../core/theme.service';

@Component({
  selector: 'app-confirm-email',
  standalone: true,
  imports: [RouterLink],
  template: `
    <div class="min-h-screen flex items-center justify-center p-4">
      <div class="sm-card sm-card-accent-top w-full max-w-md p-6 sm:p-8 text-center space-y-5">
        @if (state() === 'loading') {
          <div class="text-4xl">⏳</div>
          <h1 class="text-xl font-extrabold">E-posta Doğrulanıyor…</h1>
        } @else if (state() === 'ok') {
          <div class="text-4xl">✅</div>
          <h1 class="text-2xl font-extrabold">E-posta Adresiniz Doğrulandı</h1>
          <p class="text-sm" style="color: var(--ui-text-muted);">
            Artık Site Yönetimi hesabınızla giriş yapabilir, profilinizi tamamlayarak sitenize katılabilir veya yeni bina kurabilirsiniz.
          </p>
          <a routerLink="/login" class="sm-btn-primary w-full inline-block no-underline">Giriş Yap →</a>
        } @else {
          <div class="text-4xl">⚠️</div>
          <h1 class="text-2xl font-extrabold">Bağlantı Geçersiz veya Süresi Dolmuş</h1>
          <p class="text-sm" style="color: var(--ui-text-muted);">{{ error() }}</p>
          <a routerLink="/login" class="sm-btn-secondary w-full inline-block no-underline">Giriş Ekranına Dön</a>
        }
      </div>
    </div>
  `
})
export class ConfirmEmailComponent implements OnInit {
  readonly theme = inject(ThemeService);
  private readonly route = inject(ActivatedRoute);
  private readonly auth = inject(SiteAuthService);

  readonly state = signal<'loading' | 'ok' | 'error'>('loading');
  readonly error = signal('Doğrulama bağlantısı geçersiz. Lütfen giriş ekranından yeni bağlantı isteyin.');

  ngOnInit(): void {
    const token = this.route.snapshot.queryParamMap.get('token');
    if (!token) {
      this.state.set('error');
      return;
    }
    this.auth.confirmEmail(token).subscribe({
      next: () => this.state.set('ok'),
      error: err => {
        this.error.set(err?.error?.message || 'Bağlantının süresi dolmuş olabilir.');
        this.state.set('error');
      }
    });
  }
}
