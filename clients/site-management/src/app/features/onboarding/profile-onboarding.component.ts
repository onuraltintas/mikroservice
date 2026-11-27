import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { SiteAuthService } from '../../core/site-auth.service';
import { ThemeService } from '../../core/theme.service';
import { ToastService } from '../../core/toast.service';

@Component({
  selector: 'app-profile-onboarding',
  standalone: true,
  imports: [FormsModule, RouterLink],
  template: `
    <div class="min-h-screen flex items-center justify-center p-4">
      <div class="sm-card sm-card-accent-top w-full max-w-lg p-6 sm:p-8 space-y-6">
        <div class="flex items-center justify-between">
          <span class="text-xs font-extrabold uppercase tracking-wider" style="color: var(--ui-brand);">İlk Giriş · Profil Tamamlama</span>
          <button type="button" (click)="theme.toggle()" class="sm-btn-secondary px-3 py-1.5 text-sm">
            {{ theme.mode() === 'light' ? '🌙' : '☀️' }}
          </button>
        </div>

        <div>
          <h1 class="text-2xl font-extrabold">Hoş Geldiniz! Profilinizi Tamamlayın</h1>
          <p class="text-sm mt-1" style="color: var(--ui-text-muted);">
            Kimlik kaydınız tamamlandı. Site yönetimi profilinizi ve KVKK onayınızı kaydederek devam edin; e-postanıza tanımlı bir Denetmen veya Sakin daveti varsa otomatik olarak bağlanacaktır.
          </p>
        </div>

        <form (ngSubmit)="save()" class="space-y-4">
          <label class="block space-y-1">
            <span class="text-sm font-bold">Ad Soyad *</span>
            <input name="fullName" [(ngModel)]="fullName" required placeholder="Örn. Onur Yılmaz"
              class="w-full px-3.5 py-2.5 rounded-xl border text-sm"
              style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
          </label>

          <label class="block space-y-1">
            <span class="text-sm font-bold">Telefon Numarası</span>
            <input name="phone" [(ngModel)]="phoneNumber" placeholder="05XX XXX XX XX"
              class="w-full px-3.5 py-2.5 rounded-xl border text-sm sm-mono"
              style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
          </label>

          <label class="flex items-start gap-2.5 p-3.5 rounded-xl border text-sm cursor-pointer" style="border-color: var(--ui-border); background: var(--ui-page);">
            <input type="checkbox" name="kvkk" [(ngModel)]="acceptKvkk" class="mt-1" required />
            <span>
              <strong>KVKK Aydınlatma Metni</strong>'ni okudum; kişisel verilerimin Kat Mülkiyeti Kanunu kapsamında site yönetimi süreçlerinde işlenmesini onaylıyorum.
            </span>
          </label>

          <div class="flex flex-wrap justify-between items-center gap-3 pt-2">
            <a routerLink="/portal" class="text-sm font-bold no-underline" style="color: var(--ui-text-muted);">Şimdilik Geç</a>
            <button type="submit" [disabled]="saving() || !acceptKvkk" class="sm-btn-primary">
              {{ saving() ? 'Kaydediliyor…' : 'Profili Tamamla ve Devam Et →' }}
            </button>
          </div>
        </form>
      </div>
    </div>
  `
})
export class ProfileOnboardingComponent {
  readonly theme = inject(ThemeService);
  private readonly auth = inject(SiteAuthService);
  private readonly toast = inject(ToastService);
  private readonly router = inject(Router);

  fullName = '';
  phoneNumber = '';
  acceptKvkk = false;
  readonly saving = signal(false);

  save(): void {
    if (!this.fullName.trim() || !this.acceptKvkk) return;
    this.saving.set(true);
    this.auth.completeProfile({
      fullName: this.fullName.trim(),
      phoneNumber: this.phoneNumber.trim(),
      preferredTheme: this.theme.mode(),
      acceptKvkk: true,
      autoAcceptPendingInvitations: true
    }).subscribe({
      next: () => {
        this.auth.getMyOnboardingState().subscribe({
          next: state => {
            this.saving.set(false);
            if (state.activeMemberships.length > 0) {
              this.toast.show('success', 'Profiliniz tamamlandı ve davetiniz otomatik eşleştirildi!');
              void this.router.navigateByUrl('/portal');
            } else {
              this.toast.show('success', 'Profiliniz kaydedildi; şimdi sitenize katılabilir veya yeni bina kurabilirsiniz.');
              void this.router.navigateByUrl('/onboarding/join');
            }
          },
          error: () => {
            this.saving.set(false);
            void this.router.navigateByUrl('/onboarding/join');
          }
        });
      },
      error: () => {
        this.saving.set(false);
        this.toast.show('success', 'Profiliniz yerel önizlemede tamamlandı.');
        void this.router.navigateByUrl('/onboarding/join');
      }
    });
  }
}
