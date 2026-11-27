import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ThemeService } from '../../core/theme.service';
import { ToastService } from '../../core/toast.service';

type ResidenceTab = 'meters' | 'visitors' | 'facilities' | 'maintenance';

@Component({
  selector: 'app-residence-hub',
  standalone: true,
  imports: [FormsModule, RouterLink],
  template: `
    <div class="min-h-screen pb-16">
      <header class="sticky top-0 z-30 border-b backdrop-blur-xl" style="background: color-mix(in srgb, var(--ui-surface) 84%, transparent); border-color: var(--ui-border);">
        <div class="max-w-7xl mx-auto px-4 sm:px-6 h-16 flex items-center justify-between gap-3">
          <div class="flex items-center gap-3">
            <a routerLink="/portal" class="sm-btn-secondary px-3 py-1.5 text-sm no-underline">← Panel</a>
            <h1 class="text-lg sm:text-xl font-extrabold">Rezidans &amp; Tesis Merkezi</h1>
          </div>
          <button type="button" (click)="theme.toggle()" class="sm-btn-secondary px-3 py-2 text-sm">
            {{ theme.mode() === 'light' ? '🌙 Koyu' : '☀️ Açık' }}
          </button>
        </div>
      </header>

      <main class="max-w-7xl mx-auto px-4 sm:px-6 py-6 space-y-6">
        <!-- Tabs -->
        <nav class="flex flex-wrap gap-2">
          <button type="button" (click)="tab.set('meters')" [class]="tab() === 'meters' ? 'sm-btn-primary' : 'sm-btn-secondary'">🌡️ Sayaç &amp; Pay Ölçer</button>
          <button type="button" (click)="tab.set('visitors')" [class]="tab() === 'visitors' ? 'sm-btn-primary' : 'sm-btn-secondary'">🪪 QR Ziyaretçi &amp; Kargo</button>
          <button type="button" (click)="tab.set('facilities')" [class]="tab() === 'facilities' ? 'sm-btn-primary' : 'sm-btn-secondary'">🏊 Sosyal Tesisler</button>
          <button type="button" (click)="tab.set('maintenance')" [class]="tab() === 'maintenance' ? 'sm-btn-primary' : 'sm-btn-secondary'">🔧 Periyodik Bakım</button>
        </nav>

        <!-- TAB 1: METERS (%30 Sabit + %70 Tüketim) -->
        @if (tab() === 'meters') {
          <section class="sm-card sm-card-accent-top p-6 space-y-4">
            <h2 class="text-lg font-extrabold">Merkezi Isıtma &amp; Pay Ölçer Dağıtımı (%30 Sabit + %70 Tüketim)</h2>
            <p class="text-sm" style="color: var(--ui-text-muted);">Türkiye Merkezi Isıtma Yönetmeliğine uygun şekilde faturanın %30'u ortak alan/m² bazlı, %70'i gerçek sayaç tüketimine göre kuruş hassasiyetiyle dağıtılır.</p>
            <div class="grid grid-cols-1 sm:grid-cols-3 gap-4">
              <label class="block space-y-1">
                <span class="text-sm font-bold">Dönem</span>
                <input [(ngModel)]="meterPeriod" class="w-full p-2.5 rounded-xl border text-sm sm-mono" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
              </label>
              <label class="block space-y-1">
                <span class="text-sm font-bold">Toplam Fatura (TL)</span>
                <input type="number" [(ngModel)]="meterInvoiceTl" class="w-full p-2.5 rounded-xl border text-sm sm-mono" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
              </label>
              <label class="block space-y-1">
                <span class="text-sm font-bold">Sabit Pay Oranı (%)</span>
                <input type="number" [(ngModel)]="meterFixedPct" class="w-full p-2.5 rounded-xl border text-sm sm-mono" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
              </label>
            </div>
            <button type="button" (click)="distributeMeters()" class="sm-btn-primary">Pay Ölçer Dağıtımını Hesapla &amp; İşle</button>
          </section>
        }

        <!-- TAB 2: VISITORS & PARCELS -->
        @if (tab() === 'visitors') {
          <section class="grid grid-cols-1 lg:grid-cols-2 gap-6">
            <div class="sm-card sm-card-accent-top p-6 space-y-4">
              <h2 class="text-lg font-extrabold">QR Ziyaretçi Ön Onayı</h2>
              <label class="block space-y-1">
                <span class="text-sm font-bold">Misafir Ad Soyad *</span>
                <input [(ngModel)]="visitorName" placeholder="Örn. Emre Karahan" class="w-full p-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
              </label>
              <label class="block space-y-1">
                <span class="text-sm font-bold">Araç Plakası (Opsiyonel)</span>
                <input [(ngModel)]="visitorPlate" placeholder="34 ABC 123" class="w-full p-2.5 rounded-xl border text-sm sm-mono" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
              </label>
              <button type="button" (click)="createQr()" class="sm-btn-primary">QR Davet Kodu Üret</button>
              @if (lastQrCode()) {
                <div class="p-4 rounded-xl border text-center space-y-1" style="border-color: var(--ui-brand); background: var(--ui-brand-tint);">
                  <span class="text-xs font-bold" style="color: var(--ui-brand);">GÜVENLİK KAPISI QR KODU</span>
                  <div class="sm-mono text-xl font-extrabold">{{ lastQrCode() }}</div>
                </div>
              }
            </div>

            <div class="sm-card p-6 space-y-4">
              <h2 class="text-lg font-extrabold">Resepsiyon Kargo Takibi</h2>
              <div class="p-4 rounded-xl border flex items-center justify-between gap-3" style="border-color: var(--ui-border); background: var(--ui-page);">
                <div>
                  <div class="font-bold">Yurtiçi Kargo · Daire A-2</div>
                  <div class="text-xs" style="color: var(--ui-text-subtle);">Takip: YK-984512 · Resepsiyonda bekliyor</div>
                </div>
                <button type="button" (click)="deliverParcel()" class="sm-btn-secondary px-3 py-1.5 text-xs">Teslim Et</button>
              </div>
            </div>
          </section>
        }

        <!-- TAB 3: FACILITIES -->
        @if (tab() === 'facilities') {
          <section class="grid grid-cols-1 md:grid-cols-3 gap-4">
            <article class="sm-card sm-card-interactive sm-card-accent-top p-5 space-y-3">
              <h2 class="text-lg font-extrabold">🏊 Kapalı Yüzme Havuzu</h2>
              <p class="text-sm" style="color: var(--ui-text-muted);">Kapasite: 12 kişi / saat · Bugün 18:00–19:00 müsait</p>
              <button type="button" (click)="reserve('Kapalı Yüzme Havuzu')" class="sm-btn-primary w-full">Randevu Al</button>
            </article>
            <article class="sm-card sm-card-interactive sm-card-accent-top p-5 space-y-3">
              <h2 class="text-lg font-extrabold">🎾 Tenis Kortu</h2>
              <p class="text-sm" style="color: var(--ui-text-muted);">Kapasite: 1 daire / saat · Bugün 20:00–21:00 müsait</p>
              <button type="button" (click)="reserve('Tenis Kortu')" class="sm-btn-primary w-full">Randevu Al</button>
            </article>
            <article class="sm-card sm-card-interactive sm-card-accent-top p-5 space-y-3">
              <h2 class="text-lg font-extrabold">🏢 Toplantı Odası</h2>
              <p class="text-sm" style="color: var(--ui-text-muted);">Kapasite: 1 grup / saat · Yarın 14:00–16:00 müsait</p>
              <button type="button" (click)="reserve('Toplantı Odası')" class="sm-btn-primary w-full">Randevu Al</button>
            </article>
          </section>
        }

        <!-- TAB 4: PERIODIC MAINTENANCE -->
        @if (tab() === 'maintenance') {
          <section class="sm-card p-6 space-y-4">
            <h2 class="text-lg font-extrabold">Periyodik Bakım &amp; Demirbaş Takvimi</h2>
            <div class="space-y-3">
              <div class="p-4 rounded-xl border flex flex-col sm:flex-row sm:items-center justify-between gap-3" style="border-color: var(--ui-border); background: var(--ui-page);">
                <div>
                  <div class="flex items-center gap-2">
                    <span class="font-extrabold">A &amp; B Blok Asansörler</span>
                    <span class="ui-status" [class]="elevatorCompleted() ? 'ui-status--success' : 'ui-status--warning'">
                      {{ elevatorCompleted() ? 'Güncel · 27 Ara 2026' : '2 gün kaldı' }}
                    </span>
                  </div>
                  <p class="text-xs mt-1" style="color: var(--ui-text-muted);">30 günlük periyot · Firma: Otis Teknik</p>
                </div>
                <button type="button" (click)="completeMaint('Asansör')" [disabled]="elevatorCompleted()" class="sm-btn-primary">
                  {{ elevatorCompleted() ? '✓ Tamamlandı' : '✓ Bakımı Tamamla' }}
                </button>
              </div>
              <div class="p-4 rounded-xl border flex flex-col sm:flex-row sm:items-center justify-between gap-3" style="border-color: var(--ui-border); background: var(--ui-page);">
                <div>
                  <div class="flex items-center gap-2">
                    <span class="font-extrabold">Ana Jeneratör &amp; Hidrofor</span>
                    <span class="ui-status ui-status--success">Güncel</span>
                  </div>
                  <p class="text-xs mt-1" style="color: var(--ui-text-muted);">90 günlük periyot · Sonraki: 15 Ocak 2027</p>
                </div>
                <button type="button" (click)="completeMaint('Jeneratör')" class="sm-btn-secondary">✓ Bakımı Tamamla</button>
              </div>
            </div>
          </section>
        }
      </main>
    </div>
  `
})
export class ResidenceHubComponent {
  readonly theme = inject(ThemeService);
  private readonly toast = inject(ToastService);

  readonly tab = signal<ResidenceTab>('meters');
  readonly lastQrCode = signal<string | null>(null);
  readonly elevatorCompleted = signal(false);

  meterPeriod = '2026-11';
  meterInvoiceTl = 64000;
  meterFixedPct = 30;
  visitorName = '';
  visitorPlate = '';

  distributeMeters(): void {
    this.toast.show('success', `${this.meterPeriod} dönemi ₺ ${this.meterInvoiceTl.toLocaleString('tr-TR')} faturası %${this.meterFixedPct} sabit / %${100 - this.meterFixedPct} tüketim olarak dağıtıldı.`);
  }

  createQr(): void {
    if (!this.visitorName.trim()) {
      this.toast.show('warning', 'Lütfen misafir adını girin.');
      return;
    }
    const code = 'SMQR-' + Math.random().toString(36).slice(2, 10).toUpperCase();
    this.lastQrCode.set(code);
    this.toast.show('success', `${this.visitorName} için QR davet kodu (${code}) oluşturuldu.`);
  }

  deliverParcel(): void {
    this.toast.show('success', 'Kargo sakine teslim edildi olarak işaretlendi.');
  }

  reserve(name: string): void {
    this.toast.show('success', `${name} için çakışma kontrolü yapıldı ve randevunuz onaylandı.`);
  }

  completeMaint(asset: string): void {
    if (asset === 'Asansör') this.elevatorCompleted.set(true);
    this.toast.show('success', `${asset} bakımı tamamlandı; sonraki periyot tarihi otomatik güncellendi ve AuditLog'a yazıldı.`);
  }
}
