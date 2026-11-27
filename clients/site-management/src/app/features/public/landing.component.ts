import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { PublicCmsSection, SiteApiService } from '../../core/site-api.service';
import { ThemeService } from '../../core/theme.service';
import { ToastService } from '../../core/toast.service';

@Component({
  selector: 'app-landing',
  standalone: true,
  imports: [RouterLink, FormsModule],
  template: `
    @if (announcement(); as bar) {
      <div class="text-center text-sm font-bold py-2 px-4 text-white" style="background: linear-gradient(90deg, var(--ui-brand), var(--ui-accent));">
        {{ bar.title }} @if (bar.subtitle) { — {{ bar.subtitle }} }
      </div>
    }

    <header class="sticky top-0 z-30 border-b backdrop-blur-xl" style="background: color-mix(in srgb, var(--ui-surface) 84%, transparent); border-color: var(--ui-border);">
      <div class="max-w-7xl mx-auto px-4 sm:px-6 h-16 flex items-center justify-between gap-3">
        <a routerLink="/" class="flex items-center gap-3 no-underline" style="color: var(--ui-text);">
          <span class="w-10 h-10 rounded-xl flex items-center justify-center font-extrabold text-base text-white" style="background: linear-gradient(135deg, var(--ui-brand), var(--ui-accent)); box-shadow: var(--ui-btn-shadow);">SY</span>
          <span class="font-extrabold text-base sm:text-lg tracking-tight">Site Yönetimi</span>
        </a>
        <div class="flex items-center gap-2 sm:gap-3">
          <button type="button" (click)="toggleTheme()" class="sm-btn-secondary px-3 py-2 text-sm">
            {{ theme.mode() === 'light' ? '🌙 Koyu' : '☀️ Açık' }}
          </button>
          <a routerLink="/login" class="sm-btn-secondary no-underline">Giriş Yap</a>
          <a routerLink="/setup" class="sm-btn-primary no-underline hidden sm:inline-flex">✨ Site / Apartman Kur</a>
        </div>
      </div>
    </header>

    <main class="max-w-7xl mx-auto px-4 sm:px-6 py-12 sm:py-16 space-y-16">
      <!-- Hero -->
      <section class="grid grid-cols-1 lg:grid-cols-2 gap-10 items-center">
        <div class="space-y-6">
          <span class="inline-flex items-center gap-2 px-3.5 py-1.5 rounded-full text-sm font-bold" style="background: var(--ui-brand-soft); color: var(--ui-brand);">
            Tek Apartmandan Büyük Rezidansa
          </span>
          <h1 class="text-3xl sm:text-5xl font-extrabold tracking-tight leading-tight">
            {{ heroTitle() }}
          </h1>
          <p class="text-base sm:text-lg" style="color: var(--ui-text-muted);">
            {{ heroSubtitle() }}
          </p>
          <div class="flex flex-wrap gap-3">
            <a routerLink="/setup" class="sm-btn-primary no-underline">✨ 4 Adımda Kurulum Sihirbazı</a>
            <a routerLink="/portal" class="sm-btn-secondary no-underline">Paneli İncele</a>
          </div>
        </div>

        <div class="grid grid-cols-1 sm:grid-cols-2 gap-4">
          <article class="sm-card sm-card-interactive sm-card-accent-top p-5" style="--accent-grad: linear-gradient(90deg, #0f766e, #0284c7);">
            <h2 class="text-base font-extrabold">Çift Yönlü Ekstre</h2>
            <p class="text-sm mt-2" style="color: var(--ui-text-muted);">Gelen aidatları dairelere, giden ödemeleri harcama kategorilerine otomatik eşleştirin.</p>
          </article>
          <article class="sm-card sm-card-interactive sm-card-accent-top p-5" style="--accent-grad: linear-gradient(90deg, #059669, #14b8a6);">
            <h2 class="text-base font-extrabold">Fişli &amp; Fişsiz Harcama</h2>
            <p class="text-sm mt-2" style="color: var(--ui-text-muted);">Telefondan fiş fotoğrafı yükleyin veya belgesiz harcama girip denetim raporunda izleyin.</p>
          </article>
          <article class="sm-card sm-card-interactive sm-card-accent-top p-5" style="--accent-grad: linear-gradient(90deg, #d97706, #ef4444);">
            <h2 class="text-base font-extrabold">Rol Bazlı Tek Panel</h2>
            <p class="text-sm mt-2" style="color: var(--ui-text-muted);">Bina Yöneticisi, Denetmen ve Oturan/Malik aynı modern uygulamada kendi yetkisiyle çalışır.</p>
          </article>
          <article class="sm-card sm-card-interactive sm-card-accent-top p-5" style="--accent-grad: linear-gradient(90deg, #4f46e5, #0284c7);">
            <h2 class="text-base font-extrabold">KMK &amp; KVKK Uyumlu</h2>
            <p class="text-sm mt-2" style="color: var(--ui-text-muted);">Malik/kiracı sorumluluk ayrımı, değiştirilemez defter ve komşu borç gizliliği en baştan hazır.</p>
          </article>
        </div>
      </section>

      <!-- Kademeli Paketler -->
      <section class="space-y-6">
        <div class="text-center max-w-2xl mx-auto">
          <h2 class="text-2xl sm:text-3xl font-extrabold">Daire Sayınıza Göre Şeffaf Paketler</h2>
          <p class="text-sm sm:text-base mt-2" style="color: var(--ui-text-muted);">İster 8 daireli apartman, ister 500 daireli rezidans — büyüdükçe kesintisiz ölçeklenir.</p>
        </div>
        <div class="grid grid-cols-1 md:grid-cols-3 gap-5">
          <article class="sm-card sm-card-interactive p-6 space-y-3">
            <span class="text-xs font-bold uppercase" style="color: var(--ui-brand);">Apartman</span>
            <h3 class="text-xl font-extrabold">1 – 25 Daire</h3>
            <p class="text-sm" style="color: var(--ui-text-muted);">Tek apartman için sade arayüz, aidat dağıtımı, fişli/fişsiz harcama ve sakin portalı.</p>
          </article>
          <article class="sm-card sm-card-interactive sm-card-accent-top p-6 space-y-3" style="border-color: var(--ui-brand);">
            <span class="text-xs font-bold uppercase" style="color: var(--ui-brand);">Site · En Popüler</span>
            <h3 class="text-xl font-extrabold">26 – 150 Daire</h3>
            <p class="text-sm" style="color: var(--ui-text-muted);">Çok bloklu yapı, çift yönlü banka ekstresi, Denetim Kurulu paneli ve detaylı PDF/Excel raporlar.</p>
          </article>
          <article class="sm-card sm-card-interactive p-6 space-y-3">
            <span class="text-xs font-bold uppercase" style="color: var(--ui-accent);">Rezidans &amp; Yönetim Firması</span>
            <h3 class="text-xl font-extrabold">150+ Daire</h3>
            <p class="text-sm" style="color: var(--ui-text-muted);">Çoklu site yönetimi, yüksek kapasite, öncelikli destek ve V2/V3 kurumsal modüller.</p>
          </article>
        </div>
      </section>

      <!-- Demo / İletişim Formu -->
      <section class="sm-card sm-card-accent-top p-6 sm:p-8 max-w-3xl mx-auto space-y-5">
        <div>
          <h2 class="text-2xl font-extrabold">Demo veya Bilgi Talep Edin</h2>
          <p class="text-sm mt-1" style="color: var(--ui-text-muted);">Bilgilerinizi bırakın, apartman veya siteniz için en uygun kurulumu birlikte planlayalım.</p>
        </div>
        <form (ngSubmit)="sendInquiry()" class="grid grid-cols-1 sm:grid-cols-2 gap-4">
          <label class="block space-y-1">
            <span class="text-sm font-bold">Ad Soyad *</span>
            <input name="fullName" [(ngModel)]="fullName" required class="w-full px-3.5 py-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
          </label>
          <label class="block space-y-1">
            <span class="text-sm font-bold">E-posta *</span>
            <input type="email" name="email" [(ngModel)]="email" required class="w-full px-3.5 py-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
          </label>
          <label class="block space-y-1">
            <span class="text-sm font-bold">Site / Apartman Adı</span>
            <input name="propertyName" [(ngModel)]="propertyName" class="w-full px-3.5 py-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
          </label>
          <label class="block space-y-1">
            <span class="text-sm font-bold">Tahmini Daire Sayısı</span>
            <input type="number" min="1" name="estimatedUnitCount" [(ngModel)]="estimatedUnitCount" class="w-full px-3.5 py-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
          </label>
          <label class="block space-y-1 sm:col-span-2">
            <span class="text-sm font-bold">Mesajınız *</span>
            <textarea name="message" rows="3" [(ngModel)]="message" required class="w-full px-3.5 py-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);"></textarea>
          </label>
          <div class="sm:col-span-2 flex justify-end">
            <button type="submit" [disabled]="sending()" class="sm-btn-primary">
              {{ sending() ? 'Gönderiliyor…' : 'Demo Talebi Gönder' }}
            </button>
          </div>
        </form>
      </section>
    </main>
  `
})
export class LandingComponent implements OnInit {
  readonly theme = inject(ThemeService);
  private readonly toast = inject(ToastService);
  private readonly api = inject(SiteApiService);

  readonly announcement = signal<PublicCmsSection | null>(null);
  readonly heroTitle = signal('Aidat, Harcama ve Şeffaf Denetim Tek Ekranda');
  readonly heroSubtitle = signal(
    'Karmaşık muhasebe ekranlarına boğulmadan dairelerinizi yönetin, banka ekstresiyle ödemeleri ve harcamaları otomatik işleyin, denetmenlere ve sakinlere KVKK uyumlu tam şeffaflık sunun.'
  );

  fullName = '';
  email = '';
  propertyName = '';
  estimatedUnitCount: number | null = null;
  message = '';
  readonly sending = signal(false);

  ngOnInit(): void {
    this.api.getPublicCms().subscribe({
      next: res => {
        for (const sec of res.sections) {
          if (sec.sectionKey === 'announcement') this.announcement.set(sec);
          if (sec.sectionKey === 'hero') {
            this.heroTitle.set(sec.title);
            if (sec.subtitle) this.heroSubtitle.set(sec.subtitle);
          }
        }
      },
      error: () => {
        // Fallback default copy stays active if backend is offline
      }
    });
  }

  toggleTheme(): void {
    const mode = this.theme.toggle();
    this.toast.show('info', mode === 'dark' ? 'Koyu mod aktif edildi.' : 'Açık mod aktif edildi.');
  }

  sendInquiry(): void {
    if (!this.fullName.trim() || !this.email.trim() || !this.message.trim()) return;
    this.sending.set(true);
    this.api.submitInquiry({
      fullName: this.fullName,
      email: this.email,
      propertyName: this.propertyName,
      estimatedUnitCount: this.estimatedUnitCount,
      message: this.message
    }).subscribe({
      next: () => {
        this.sending.set(false);
        this.fullName = '';
        this.email = '';
        this.propertyName = '';
        this.estimatedUnitCount = null;
        this.message = '';
        this.toast.show('success', 'Talebiniz alındı! Ekibimiz en kısa sürede sizinle iletişime geçecektir.');
      },
      error: () => {
        this.sending.set(false);
        this.toast.show('error', 'Talep gönderilemedi. Lütfen bağlantınızı kontrol edip tekrar deneyin.');
      }
    });
  }
}
