import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { PropertyDirectoryItem, PropertyJoinRequestItem, SiteAuthService } from '../../core/site-auth.service';
import { ThemeService } from '../../core/theme.service';
import { ToastService } from '../../core/toast.service';

@Component({
  selector: 'app-join-property',
  standalone: true,
  imports: [FormsModule, RouterLink],
  template: `
    <div class="min-h-screen py-8 px-4">
      <div class="max-w-3xl mx-auto space-y-6">
        <div class="flex items-center justify-between">
          <div>
            <span class="text-xs font-extrabold uppercase tracking-wider" style="color: var(--ui-brand);">Profil Tamamlandı · Son Adım</span>
            <h1 class="text-2xl sm:text-3xl font-extrabold mt-1">Bina veya Sitenizi Seçin</h1>
          </div>
          <button type="button" (click)="theme.toggle()" class="sm-btn-secondary px-3 py-1.5 text-sm">
            {{ theme.mode() === 'light' ? '🌙' : '☀️' }}
          </button>
        </div>

        <!-- Bekleyen Katılım Talepleri -->
        @if (myRequests().length) {
          <section class="sm-card p-5 space-y-3" style="border-color: var(--ui-brand);">
            <h2 class="text-base font-extrabold">Gönderdiğiniz Katılım Talepleri</h2>
            @for (r of myRequests(); track r.id) {
              <div class="p-3.5 rounded-xl border flex flex-wrap items-center justify-between gap-2 text-sm" style="border-color: var(--ui-border); background: var(--ui-page);">
                <div>
                  <strong>{{ r.propertyName }}</strong> · {{ r.blockName ? r.blockName + ' / ' : '' }}Daire {{ r.unitNumber }}
                  <span class="text-xs ml-1" style="color: var(--ui-text-muted);">({{ r.requestedRole === 4 ? 'Mülk Sahibi' : 'Kiracı' }})</span>
                  @if (r.rejectionReason) {
                    <div class="text-xs mt-1" style="color: #dc2626;">Red Gerekçesi: {{ r.rejectionReason }}</div>
                  }
                </div>
                <span class="ui-status" [class]="r.status === 1 ? 'ui-status--warning' : (r.status === 2 ? 'ui-status--success' : 'ui-status--danger')">
                  {{ r.status === 1 ? 'Yönetici Onayı Bekliyor' : (r.status === 2 ? 'Onaylandı' : 'Reddedildi') }}
                </span>
              </div>
            }
          </section>
        }

        <div class="grid grid-cols-1 md:grid-cols-2 gap-5">
          <!-- Seçenek 1: Mevcut Siteye Katıl -->
          <section class="sm-card sm-card-accent-top p-6 space-y-4">
            <div>
              <h2 class="text-lg font-extrabold">🏠 Mevcut Bir Siteye / Binaya Katıl</h2>
              <p class="text-sm mt-1" style="color: var(--ui-text-muted);">
                Site Kodu veya site adı ile binanızı bulun; talebiniz doğrudan <strong>Site Yöneticisinin onayına</strong> düşer.
              </p>
            </div>

            <div class="flex gap-2">
              <input type="text" name="search" [(ngModel)]="searchTerm" placeholder="Site kodu (ör. PALMIY-4821) veya site adı"
                class="flex-1 px-3 py-2 rounded-xl border text-sm"
                style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
              <button type="button" (click)="search()" class="sm-btn-secondary px-3.5 py-2 text-sm">Ara</button>
            </div>

            @if (results().length) {
              <div class="space-y-2 max-h-44 overflow-y-auto">
                @for (p of results(); track p.id) {
                  <button type="button" (click)="selectProperty(p)"
                    class="w-full text-left p-3 rounded-xl border text-sm transition"
                    [style.border-color]="selectedProperty()?.id === p.id ? 'var(--ui-brand)' : 'var(--ui-border)'"
                    [style.background]="selectedProperty()?.id === p.id ? 'var(--ui-brand-soft)' : 'var(--ui-page)'">
                    <div class="font-extrabold">{{ p.name }}</div>
                    <div class="text-xs" style="color: var(--ui-text-muted);">
                      {{ p.city || 'Türkiye' }} {{ p.district ? '· ' + p.district : '' }} · Kod: <span class="sm-mono font-bold">{{ p.joinCode }}</span>
                    </div>
                  </button>
                }
              </div>
            }

            <form (ngSubmit)="submitJoinRequest()" class="space-y-3 pt-1">
              <label class="block space-y-1">
                <span class="text-xs font-bold" style="color: var(--ui-text-muted);">Site Kodu *</span>
                <input type="text" name="joinCode" [(ngModel)]="joinCode" required placeholder="Örn. PALMIY-4821"
                  class="w-full px-3 py-2 rounded-xl border text-sm sm-mono uppercase"
                  style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
              </label>

              <div class="grid grid-cols-2 gap-2.5">
                <label class="block space-y-1">
                  <span class="text-xs font-bold" style="color: var(--ui-text-muted);">Blok (Varsa)</span>
                  <input type="text" name="blockName" [(ngModel)]="blockName" placeholder="A Blok"
                    class="w-full px-3 py-2 rounded-xl border text-sm"
                    style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
                </label>
                <label class="block space-y-1">
                  <span class="text-xs font-bold" style="color: var(--ui-text-muted);">Daire No *</span>
                  <input type="text" name="unitNumber" [(ngModel)]="unitNumber" required placeholder="12"
                    class="w-full px-3 py-2 rounded-xl border text-sm"
                    style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
                </label>
              </div>

              <label class="block space-y-1">
                <span class="text-xs font-bold" style="color: var(--ui-text-muted);">Sitedeki Durumunuz</span>
                <select name="requestedRole" [(ngModel)]="requestedRole"
                  class="w-full px-3 py-2 rounded-xl border text-sm"
                  style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);">
                  <option [ngValue]="5">Kiracı</option>
                  <option [ngValue]="4">Mülk Sahibi (Kat Maliki)</option>
                </select>
              </label>

              <label class="block space-y-1">
                <span class="text-xs font-bold" style="color: var(--ui-text-muted);">Yöneticiye Not (Opsiyonel)</span>
                <input type="text" name="note" [(ngModel)]="note" placeholder="Örn. Kasım ayında taşındım"
                  class="w-full px-3 py-2 rounded-xl border text-sm"
                  style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
              </label>

              <button type="submit" [disabled]="submitting()" class="sm-btn-primary w-full">
                {{ submitting() ? 'Gönderiliyor…' : 'Katılım Talebi Gönder' }}
              </button>
            </form>
          </section>

          <!-- Seçenek 2: Yeni Bina / Site Kur -->
          <section class="sm-card p-6 flex flex-col justify-between space-y-5">
            <div class="space-y-3">
              <h2 class="text-lg font-extrabold">🏢 Yeni Bina / Site Yönetimi Kur</h2>
              <p class="text-sm" style="color: var(--ui-text-muted);">
                Apartman veya sitenizin yöneticisiyseniz, <strong>Sistem Yöneticisi onayı beklemeden</strong> 4 adımlı kurulum sihirbazıyla binanızı anında oluşturabilirsiniz.
              </p>
              <ul class="text-sm space-y-2 pt-2" style="color: var(--ui-text);">
                <li>✓ 14 gün ücretsiz deneme veya paket seçimiyle anında aktif</li>
                <li>✓ Tek apartmandan çok bloklu rezidansa ölçeklenebilir</li>
                <li>✓ Otomatik Site Katılım Kodu ve davet linkleri</li>
                <li>✓ Aidat, banka ekstresi, PDF defter ve denetmen erişimi</li>
              </ul>
            </div>

            <div class="space-y-2.5">
              <a routerLink="/setup" class="sm-btn-primary w-full inline-block text-center no-underline">
                Yeni Bina / Site Oluştur →
              </a>
              <a routerLink="/portal" class="sm-btn-secondary w-full inline-block text-center no-underline text-sm">
                Önizleme Paneline Geç
              </a>
            </div>
          </section>
        </div>
      </div>
    </div>
  `
})
export class JoinPropertyComponent implements OnInit {
  readonly theme = inject(ThemeService);
  private readonly auth = inject(SiteAuthService);
  private readonly toast = inject(ToastService);
  private readonly router = inject(Router);

  searchTerm = '';
  joinCode = '';
  blockName = '';
  unitNumber = '';
  requestedRole = 5;
  note = '';

  readonly results = signal<PropertyDirectoryItem[]>([]);
  readonly selectedProperty = signal<PropertyDirectoryItem | null>(null);
  readonly myRequests = signal<PropertyJoinRequestItem[]>([]);
  readonly submitting = signal(false);

  ngOnInit(): void {
    this.auth.getMyOnboardingState().subscribe({
      next: state => {
        this.myRequests.set(state.pendingJoinRequests);
        if (state.activeMemberships.length > 0) {
          void this.router.navigateByUrl('/portal');
        }
      },
      error: () => {}
    });
  }

  search(): void {
    this.auth.searchPropertiesDirectory(this.searchTerm).subscribe({
      next: list => this.results.set(list),
      error: () => this.toast.show('info', 'Arama sırasında bağlantı kurulamadı.')
    });
  }

  selectProperty(p: PropertyDirectoryItem): void {
    this.selectedProperty.set(p);
    this.joinCode = p.joinCode;
    if (p.blockNames.length === 1) this.blockName = p.blockNames[0];
  }

  submitJoinRequest(): void {
    if (!this.joinCode.trim() || !this.unitNumber.trim()) {
      this.toast.show('error', 'Site kodu ve daire numarası zorunludur.');
      return;
    }
    this.submitting.set(true);
    this.auth.createJoinRequest({
      propertyId: this.selectedProperty()?.id ?? null,
      joinCode: this.joinCode.trim().toUpperCase(),
      requestedRole: this.requestedRole,
      blockName: this.blockName.trim() || null,
      unitNumber: this.unitNumber.trim(),
      note: this.note.trim() || null
    }).subscribe({
      next: created => {
        this.submitting.set(false);
        this.myRequests.update(list => [created, ...list]);
        this.toast.show('success', 'Katılım talebiniz Site Yöneticisinin onayına gönderildi.');
      },
      error: err => {
        this.submitting.set(false);
        this.toast.show('error', err?.error?.message || 'Katılım talebi gönderilemedi.');
      }
    });
  }
}
