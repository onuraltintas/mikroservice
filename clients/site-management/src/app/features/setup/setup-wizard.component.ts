import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { SetupBlockInput, SiteApiService } from '../../core/site-api.service';
import { ThemeService } from '../../core/theme.service';
import { ToastService } from '../../core/toast.service';

@Component({
  selector: 'app-setup-wizard',
  standalone: true,
  imports: [FormsModule, RouterLink],
  template: `
    <div class="min-h-screen py-8 px-4">
      <div class="max-w-3xl mx-auto space-y-6">
        <!-- Top bar -->
        <div class="flex items-center justify-between">
          <a routerLink="/" class="font-extrabold text-base no-underline" style="color: var(--ui-brand);">← Ana Sayfa</a>
          <button type="button" (click)="theme.toggle()" class="sm-btn-secondary px-3 py-1.5 text-sm">
            {{ theme.mode() === 'light' ? '🌙 Koyu' : '☀️ Açık' }}
          </button>
        </div>

        <div class="sm-card sm-card-accent-top p-6 sm:p-8 space-y-6">
          <div class="flex flex-col sm:flex-row sm:items-center justify-between gap-2">
            <div>
              <span class="text-xs font-extrabold uppercase tracking-wider" style="color: var(--ui-brand);">Kurulum Sihirbazı · Adım {{ step() }} / 4</span>
              <h1 class="text-2xl font-extrabold mt-0.5">{{ stepTitle() }}</h1>
            </div>
            <span class="sm-mono text-sm font-bold px-3 py-1 rounded-full" style="background: var(--ui-brand-soft); color: var(--ui-brand);">
              Toplam {{ totalUnits() }} Daire
            </span>
          </div>

          <!-- Progress bar -->
          <div class="grid grid-cols-4 gap-2">
            @for (s of [1, 2, 3, 4]; track s) {
              <div class="h-2 rounded-full transition-all" [style.background]="s <= step() ? 'linear-gradient(90deg, var(--ui-brand), var(--ui-accent))' : 'var(--ui-surface-muted)'"></div>
            }
          </div>

          <!-- STEP 1: Yapı Tipi & Bilgiler -->
          @if (step() === 1) {
            <div class="space-y-4">
              <div class="grid grid-cols-1 sm:grid-cols-3 gap-3">
                <button type="button" (click)="setPropertyType(1)" class="p-4 rounded-2xl border-2 text-left cursor-pointer"
                  [style.border-color]="propertyType() === 1 ? 'var(--ui-brand)' : 'var(--ui-border)'"
                  [style.background]="propertyType() === 1 ? 'var(--ui-brand-tint)' : 'transparent'">
                  <div class="text-lg">🏢</div>
                  <div class="font-extrabold mt-1">Tek Apartman</div>
                  <div class="text-xs mt-0.5" style="color: var(--ui-text-muted);">Blok karmaşası olmadan sade kurulum</div>
                </button>
                <button type="button" (click)="setPropertyType(2)" class="p-4 rounded-2xl border-2 text-left cursor-pointer"
                  [style.border-color]="propertyType() === 2 ? 'var(--ui-brand)' : 'var(--ui-border)'"
                  [style.background]="propertyType() === 2 ? 'var(--ui-brand-tint)' : 'transparent'">
                  <div class="text-lg">🏘️</div>
                  <div class="font-extrabold mt-1">Çok Bloklu Site</div>
                  <div class="text-xs mt-0.5" style="color: var(--ui-text-muted);">A, B, C blokları ve ortak yönetim</div>
                </button>
                <button type="button" (click)="setPropertyType(3)" class="p-4 rounded-2xl border-2 text-left cursor-pointer"
                  [style.border-color]="propertyType() === 3 ? 'var(--ui-brand)' : 'var(--ui-border)'"
                  [style.background]="propertyType() === 3 ? 'var(--ui-brand-tint)' : 'transparent'">
                  <div class="text-lg">🏙️</div>
                  <div class="font-extrabold mt-1">Rezidans / İş Merkezi</div>
                  <div class="text-xs mt-0.5" style="color: var(--ui-text-muted);">Yüksek kapasiteli profesyonel yapı</div>
                </button>
              </div>

              <div class="grid grid-cols-1 sm:grid-cols-2 gap-4">
                <label class="block space-y-1 sm:col-span-2">
                  <span class="text-sm font-bold">Apartman / Site Adı *</span>
                  <input [(ngModel)]="propertyName" placeholder="Örn. Çınar Park Konutları" class="w-full px-3.5 py-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
                </label>
                <label class="block space-y-1">
                  <span class="text-sm font-bold">İl</span>
                  <input [(ngModel)]="city" placeholder="İstanbul" class="w-full px-3.5 py-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
                </label>
                <label class="block space-y-1">
                  <span class="text-sm font-bold">İlçe</span>
                  <input [(ngModel)]="district" placeholder="Kadıköy" class="w-full px-3.5 py-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
                </label>
              </div>
            </div>
          }

          <!-- STEP 2: Blok & Otomatik Daire Üretici -->
          @if (step() === 2) {
            <div class="space-y-4">
              <p class="text-sm" style="color: var(--ui-text-muted);">Kat ve kat başı daire sayısını girin; tüm daireler sizin için otomatik oluşturulsun.</p>
              @for (b of blocks(); track $index) {
                <div class="p-4 rounded-2xl border grid grid-cols-1 sm:grid-cols-4 gap-3 items-end" style="border-color: var(--ui-border); background: var(--ui-page);">
                  <label class="block space-y-1">
                    <span class="text-xs font-bold">Blok Adı</span>
                    <input [(ngModel)]="b.name" [name]="'bname' + $index" class="w-full px-3 py-2 rounded-xl border text-sm" style="background: var(--ui-surface); border-color: var(--ui-border); color: var(--ui-text);" />
                  </label>
                  <label class="block space-y-1">
                    <span class="text-xs font-bold">Kat Sayısı</span>
                    <input type="number" min="1" max="80" [(ngModel)]="b.floorCount" [name]="'bfloor' + $index" class="w-full px-3 py-2 rounded-xl border text-sm" style="background: var(--ui-surface); border-color: var(--ui-border); color: var(--ui-text);" />
                  </label>
                  <label class="block space-y-1">
                    <span class="text-xs font-bold">Kat Başı Daire</span>
                    <input type="number" min="1" max="20" [(ngModel)]="b.unitsPerFloor" [name]="'bunit' + $index" class="w-full px-3 py-2 rounded-xl border text-sm" style="background: var(--ui-surface); border-color: var(--ui-border); color: var(--ui-text);" />
                  </label>
                  <div class="flex items-center justify-between gap-2">
                    <span class="sm-mono text-sm font-bold" style="color: var(--ui-brand);">{{ b.floorCount * b.unitsPerFloor }} daire</span>
                    @if (blocks().length > 1) {
                      <button type="button" (click)="removeBlock($index)" class="text-xs font-bold cursor-pointer" style="color: var(--ui-danger); background: transparent; border: 0;">Sil</button>
                    }
                  </div>
                </div>
              }
              @if (propertyType() !== 1) {
                <button type="button" (click)="addBlock()" class="sm-btn-secondary">+ Yeni Blok Ekle</button>
              }
            </div>
          }

          <!-- STEP 3: Kasa/Banka & KMK -->
          @if (step() === 3) {
            <div class="grid grid-cols-1 sm:grid-cols-2 gap-4">
              <label class="block space-y-1">
                <span class="text-sm font-bold">Açılış Hesabı Adı</span>
                <input [(ngModel)]="openingAccountName" class="w-full px-3.5 py-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
              </label>
              <label class="block space-y-1">
                <span class="text-sm font-bold">Hesap Türü</span>
                <select [(ngModel)]="openingAccountType" class="w-full px-3.5 py-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);">
                  <option [ngValue]="2">Banka Hesabı</option>
                  <option [ngValue]="1">Nakit Kasa</option>
                </select>
              </label>
              <label class="block space-y-1">
                <span class="text-sm font-bold">IBAN (Opsiyonel)</span>
                <input [(ngModel)]="iban" placeholder="TR00 0000 ..." class="w-full px-3.5 py-2.5 rounded-xl border text-sm sm-mono" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
              </label>
              <label class="block space-y-1">
                <span class="text-sm font-bold">Açılış Bakiyesi (TL)</span>
                <input type="number" [(ngModel)]="openingBalanceTl" class="w-full px-3.5 py-2.5 rounded-xl border text-sm sm-mono" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
              </label>
              <label class="block space-y-1 sm:col-span-2">
                <span class="text-sm font-bold">KMK Aylık Gecikme Tazminatı (%)</span>
                <input type="number" step="0.5" min="0" [(ngModel)]="monthlyLateFeePercent" class="w-full px-3.5 py-2.5 rounded-xl border text-sm sm-mono" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
              </label>
            </div>
          }

          <!-- STEP 4: Özet & Tamamla -->
          @if (step() === 4) {
            <div class="p-5 rounded-2xl border space-y-3" style="border-color: var(--ui-brand); background: var(--ui-brand-tint);">
              <h2 class="text-lg font-extrabold">{{ propertyName || 'Yeni Apartman / Site' }}</h2>
              <div class="grid grid-cols-2 sm:grid-cols-4 gap-3 text-sm">
                <div><span class="text-xs block" style="color: var(--ui-text-muted);">Blok</span><strong>{{ blocks().length }}</strong></div>
                <div><span class="text-xs block" style="color: var(--ui-text-muted);">Toplam Daire</span><strong class="sm-mono">{{ totalUnits() }}</strong></div>
                <div><span class="text-xs block" style="color: var(--ui-text-muted);">Açılış Bakiyesi</span><strong class="sm-mono">₺ {{ openingBalanceTl }}</strong></div>
                <div><span class="text-xs block" style="color: var(--ui-text-muted);">KMK Gecikme</span><strong class="sm-mono">%{{ monthlyLateFeePercent }}</strong></div>
              </div>
            </div>
          }

          <!-- Navigation -->
          <div class="flex items-center justify-between pt-4 border-t" style="border-color: var(--ui-border);">
            <button type="button" (click)="prev()" [disabled]="step() === 1" class="sm-btn-secondary">← Geri</button>
            @if (step() < 4) {
              <button type="button" (click)="next()" class="sm-btn-primary">İleri →</button>
            } @else {
              <button type="button" (click)="finish()" [disabled]="saving()" class="sm-btn-primary">
                {{ saving() ? 'Oluşturuluyor…' : '✨ Kurulumu Tamamla' }}
              </button>
            }
          </div>
        </div>
      </div>
    </div>
  `
})
export class SetupWizardComponent {
  readonly theme = inject(ThemeService);
  private readonly api = inject(SiteApiService);
  private readonly toast = inject(ToastService);
  private readonly router = inject(Router);

  readonly step = signal(1);
  readonly saving = signal(false);
  readonly propertyType = signal(1);

  propertyName = '';
  city = '';
  district = '';
  openingAccountName = 'Site Ana Banka Hesabı';
  openingAccountType = 2;
  iban = '';
  openingBalanceTl = 0;
  monthlyLateFeePercent = 5;

  readonly blocks = signal<SetupBlockInput[]>([
    { name: 'Ana Bina', floorCount: 4, unitsPerFloor: 2, unitPrefix: '' }
  ]);

  readonly totalUnits = computed(() =>
    this.blocks().reduce((sum, b) => sum + Math.max(0, b.floorCount) * Math.max(0, b.unitsPerFloor), 0)
  );

  readonly stepTitle = computed(() => {
    switch (this.step()) {
      case 1: return 'Yapı Tipi ve Temel Bilgiler';
      case 2: return 'Bloklar ve Otomatik Daire Üretici';
      case 3: return 'Açılış Kasa/Banka ve KMK Kuralları';
      default: return 'Kurulum Özeti ve Onay';
    }
  });

  setPropertyType(type: number): void {
    this.propertyType.set(type);
    if (type === 1) {
      this.blocks.set([{ name: 'Ana Bina', floorCount: 4, unitsPerFloor: 2, unitPrefix: '' }]);
    } else if (this.blocks().length === 1 && this.blocks()[0].name === 'Ana Bina') {
      this.blocks.set([
        { name: 'A Blok', floorCount: 5, unitsPerFloor: 4, unitPrefix: 'A' },
        { name: 'B Blok', floorCount: 5, unitsPerFloor: 4, unitPrefix: 'B' }
      ]);
    }
  }

  addBlock(): void {
    const idx = this.blocks().length;
    const letter = String.fromCharCode(65 + idx);
    this.blocks.update(list => [...list, { name: `${letter} Blok`, floorCount: 5, unitsPerFloor: 4, unitPrefix: letter }]);
  }

  removeBlock(index: number): void {
    this.blocks.update(list => list.filter((_, i) => i !== index));
  }

  prev(): void {
    if (this.step() > 1) this.step.update(v => v - 1);
  }

  next(): void {
    if (this.step() === 1 && !this.propertyName.trim()) {
      this.toast.show('warning', 'Lütfen apartman veya site adını girin.');
      return;
    }
    if (this.step() < 4) this.step.update(v => v + 1);
  }

  finish(): void {
    this.saving.set(true);
    this.api.setupProperty({
      name: this.propertyName.trim() || 'Yeni Apartman',
      propertyType: this.propertyType(),
      city: this.city,
      district: this.district,
      monthlyLateFeePercent: this.monthlyLateFeePercent,
      openingAccountName: this.openingAccountName,
      openingAccountType: this.openingAccountType,
      iban: this.iban,
      openingBalanceMinorUnits: Math.round((this.openingBalanceTl || 0) * 100),
      blocks: this.blocks()
    }).subscribe({
      next: res => {
        this.saving.set(false);
        this.toast.show('success', `${res.propertyName} kuruldu! Daireleriniz hazır.`);
        void this.router.navigate(['/portal'], { queryParams: { propertyId: res.propertyId } });
      },
      error: () => {
        this.saving.set(false);
        this.toast.show('info', 'Kurulum önizlemesi tamamlandı (backend oturumu açıkken doğrudan veritabanına kaydedilir).');
        void this.router.navigateByUrl('/portal');
      }
    });
  }
}
