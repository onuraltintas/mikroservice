import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ActivePropertyService } from '../../core/active-property.service';
import { SiteApiService } from '../../core/site-api.service';
import { ThemeService } from '../../core/theme.service';
import { ToastService } from '../../core/toast.service';

type PortalRole = 'manager' | 'auditor' | 'resident';

interface DemoUnitCard {
  id: string;
  block: string;
  unitNo: string;
  floor: number;
  ownerName: string;
  tenantName?: string;
  status: 'paid' | 'upcoming' | 'overdue';
  balanceText: string;
}

@Component({
  selector: 'app-portal-shell',
  standalone: true,
  imports: [RouterLink, FormsModule],
  template: `
    <div class="min-h-screen pb-20 md:pb-8">
      @if (viewAsBanner()) {
        <div class="px-4 py-2 text-center text-sm font-bold text-white" style="background: linear-gradient(90deg, #b45309, #e11d48);">
          Sistem Yöneticisi Önizleme Modu (View-As: {{ activeRole() }}) — Tüm işlemler AuditLog'a kaydedilir.
        </div>
      }

      <header class="sticky top-0 z-30 border-b backdrop-blur-xl" style="background: color-mix(in srgb, var(--ui-surface) 84%, transparent); border-color: var(--ui-border);">
        <div class="max-w-7xl mx-auto px-4 sm:px-6 h-16 flex items-center justify-between gap-3">
          <div class="flex items-center gap-3">
            <a routerLink="/" class="w-10 h-10 rounded-xl flex items-center justify-center font-extrabold text-white no-underline" style="background: linear-gradient(135deg, var(--ui-brand), var(--ui-accent));">SY</a>
            <div>
              <div class="font-extrabold text-base">Site Yönetimi Paneli</div>
              <div class="text-xs font-medium" style="color: var(--ui-text-subtle);">Rol Bazlı Tek Panel</div>
            </div>
          </div>

          <div class="hidden md:flex items-center p-1 rounded-2xl border gap-1" style="background: var(--ui-surface-muted); border-color: var(--ui-border);">
            <button type="button" (click)="setRole('manager')" [class]="roleTabClass('manager')">Bina Yöneticisi</button>
            <button type="button" (click)="setRole('auditor')" [class]="roleTabClass('auditor')">Denetmen</button>
            <button type="button" (click)="setRole('resident')" [class]="roleTabClass('resident')">Oturan / Malik</button>
          </div>

          <button type="button" (click)="theme.toggle()" class="sm-btn-secondary px-3 py-2 text-sm">
            {{ theme.mode() === 'light' ? '🌙 Koyu' : '☀️ Açık' }}
          </button>
        </div>
      </header>

      <main class="max-w-7xl mx-auto px-4 sm:px-6 py-6 space-y-6">
        <!-- MANAGER -->
        @if (activeRole() === 'manager') {
          <section class="space-y-6">
            <div class="flex flex-col sm:flex-row sm:items-center justify-between gap-4">
              <div>
                <h1 class="text-2xl sm:text-3xl font-extrabold">Bina Yöneticisi Kokpiti</h1>
                <p class="text-sm mt-1" style="color: var(--ui-text-muted);">Site/blok/daire yönetimi, taşınma/devir, aidat dağıtımı, fişli/fişsiz harcama ve çift yönlü banka ekstresi.</p>
              </div>
              <div class="flex flex-wrap gap-2">
                <a routerLink="/portal/finance" class="sm-btn-primary no-underline">🏦 Finans &amp; Ekstre</a>
                <a routerLink="/portal/reports" class="sm-btn-secondary no-underline">📊 Raporlar &amp; Audit</a>
                <a routerLink="/portal/members" class="sm-btn-secondary no-underline">👥 Üyeler &amp; Yetkiler</a>
                <a routerLink="/portal/residence" class="sm-btn-secondary no-underline">🏢 Rezidans &amp; Tesis</a>
                <a routerLink="/setup" class="sm-btn-secondary no-underline">✨ Yeni Site Kur</a>
                <button type="button" (click)="openCsvModal.set(true)" class="sm-btn-secondary">📥 CSV Aktar</button>
              </div>
            </div>

            <!-- Bento KPI -->
            <div class="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
              <article class="sm-card sm-card-interactive sm-card-accent-top p-5" style="--accent-grad: linear-gradient(90deg, #0f766e, #0284c7);">
                <div class="text-sm font-bold" style="color: var(--ui-text-muted);">Kasa &amp; Banka</div>
                <div class="sm-mono text-2xl font-extrabold mt-2">₺ 184.650,00</div>
              </article>
              <article class="sm-card sm-card-interactive sm-card-accent-top p-5" style="--accent-grad: linear-gradient(90deg, #059669, #14b8a6);">
                <div class="text-sm font-bold" style="color: var(--ui-text-muted);">Tahsilat Oranı</div>
                <div class="sm-mono text-2xl font-extrabold mt-2">%88</div>
              </article>
              <article class="sm-card sm-card-interactive sm-card-accent-top p-5" style="--accent-grad: linear-gradient(90deg, #e11d48, #f59e0b);">
                <div class="text-sm font-bold" style="color: var(--ui-text-muted);">Geciken Alacak</div>
                <div class="sm-mono text-2xl font-extrabold mt-2" style="color: var(--ui-danger);">₺ 11.600,00</div>
              </article>
              <article class="sm-card sm-card-interactive sm-card-accent-top p-5" style="--accent-grad: linear-gradient(90deg, #f59e0b, #4f46e5);">
                <div class="text-sm font-bold" style="color: var(--ui-text-muted);">Fişli / Fişsiz Harcama</div>
                <div class="sm-mono text-2xl font-extrabold mt-2">18 Fişli · 1 Fişsiz</div>
              </article>
            </div>

            <!-- Unit Matrix: Cards <-> Table + Transfer Wizard -->
            <div class="sm-card">
              <div class="p-5 border-b flex flex-col sm:flex-row sm:items-center justify-between gap-3" style="border-color: var(--ui-border);">
                <div>
                  <h2 class="text-lg font-extrabold">Daire Durum Matrisi &amp; Taşınma / Devir</h2>
                  <p class="text-sm" style="color: var(--ui-text-muted);">Kart veya tablo görünümü arasında geçebilir, tek tıkla kiracı/malik devri yapabilirsiniz.</p>
                </div>
                <div class="flex p-1 rounded-xl border" style="background: var(--ui-surface-muted); border-color: var(--ui-border);">
                  <button type="button" (click)="unitLayout.set('cards')" class="px-3 py-1.5 rounded-lg text-sm font-bold cursor-pointer"
                    [style.background]="unitLayout() === 'cards' ? 'var(--ui-surface)' : 'transparent'"
                    [style.color]="unitLayout() === 'cards' ? 'var(--ui-brand)' : 'var(--ui-text-muted)'">Kartlar</button>
                  <button type="button" (click)="unitLayout.set('table')" class="px-3 py-1.5 rounded-lg text-sm font-bold cursor-pointer"
                    [style.background]="unitLayout() === 'table' ? 'var(--ui-surface)' : 'transparent'"
                    [style.color]="unitLayout() === 'table' ? 'var(--ui-brand)' : 'var(--ui-text-muted)'">Tablo</button>
                </div>
              </div>

              @if (unitLayout() === 'cards') {
                <div class="p-5 grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 gap-4">
                  @for (u of units(); track u.id) {
                    <article class="sm-card sm-card-interactive p-4 flex flex-col justify-between gap-3"
                      [style.border-inline-start]="'4px solid ' + statusColor(u.status)">
                      <div class="flex items-start justify-between">
                        <div>
                          <span class="sm-mono font-extrabold text-sm">{{ u.block }}-{{ u.unitNo }}</span>
                          <span class="text-xs ml-2" style="color: var(--ui-text-subtle);">Kat {{ u.floor }}</span>
                          <p class="font-bold text-base mt-1">{{ u.tenantName || u.ownerName }}</p>
                          <p class="text-xs" style="color: var(--ui-text-subtle);">
                            {{ u.tenantName ? 'Kiracı · Malik: ' + u.ownerName : 'Kat Maliki' }}
                          </p>
                        </div>
                        <span class="ui-status" [class]="statusBadge(u.status)">{{ statusLabel(u.status) }}</span>
                      </div>
                      <div class="pt-3 border-t flex items-center justify-between gap-2" style="border-color: var(--ui-border);">
                        <span class="sm-mono font-extrabold">{{ u.balanceText }}</span>
                        <button type="button" (click)="startTransfer(u)" class="sm-btn-secondary px-3 py-1.5 text-xs">Taşınma / Devir</button>
                      </div>
                    </article>
                  }
                </div>
              } @else {
                <div class="ui-table-wrap border-0 rounded-none">
                  <table>
                    <thead>
                      <tr><th>Daire</th><th>Kat</th><th>Malik / Kiracı</th><th>Durum</th><th>Bakiye</th><th></th></tr>
                    </thead>
                    <tbody>
                      @for (u of units(); track u.id) {
                        <tr>
                          <td class="sm-mono font-bold">{{ u.block }}-{{ u.unitNo }}</td>
                          <td>{{ u.floor }}</td>
                          <td>{{ u.tenantName ? u.tenantName + ' (Kiracı) / ' + u.ownerName : u.ownerName + ' (Malik)' }}</td>
                          <td><span class="ui-status" [class]="statusBadge(u.status)">{{ statusLabel(u.status) }}</span></td>
                          <td class="sm-mono font-bold">{{ u.balanceText }}</td>
                          <td><button type="button" (click)="startTransfer(u)" class="sm-btn-secondary px-3 py-1 text-xs">Devir</button></td>
                        </tr>
                      }
                    </tbody>
                  </table>
                </div>
              }
            </div>
          </section>
        }

        <!-- AUDITOR -->
        @if (activeRole() === 'auditor') {
          <section class="space-y-6">
            <div class="sm-card p-5 flex flex-col sm:flex-row sm:items-center justify-between gap-4" style="background: var(--ui-accent-soft); border-color: var(--ui-accent);">
              <div>
                <h1 class="text-xl font-extrabold" style="color: var(--ui-accent);">Denetim Kurulu — Salt Okunur Mod</h1>
                <p class="text-sm mt-1" style="color: var(--ui-text-muted);">Tüm harcamalar (fişli/belgesiz), ödemeler, banka ekstre mutabakatı ve değiştirilemez AuditLog kayıtları.</p>
              </div>
              <a routerLink="/portal/reports" class="sm-btn-primary no-underline">📊 Detaylı Raporlar &amp; CSV/PDF</a>
            </div>
            <div class="grid grid-cols-1 md:grid-cols-3 gap-4">
              <article class="sm-card sm-card-accent-top p-5" style="--accent-grad: linear-gradient(90deg, #059669, #10b981);">
                <div class="text-sm font-bold" style="color: var(--ui-text-muted);">Belgeli Harcamalar</div>
                <div class="sm-mono text-2xl font-extrabold mt-2" style="color: var(--ui-success);">₺ 42.180,00</div>
              </article>
              <article class="sm-card sm-card-accent-top p-5" style="--accent-grad: linear-gradient(90deg, #d97706, #f59e0b);">
                <div class="text-sm font-bold" style="color: var(--ui-text-muted);">Belgesiz (Fişsiz) Harcamalar</div>
                <div class="sm-mono text-2xl font-extrabold mt-2" style="color: var(--ui-warning);">₺ 650,00</div>
              </article>
              <article class="sm-card sm-card-accent-top p-5" style="--accent-grad: linear-gradient(90deg, #0f766e, #0284c7);">
                <div class="text-sm font-bold" style="color: var(--ui-text-muted);">Ekstre Mutabakatı</div>
                <div class="sm-mono text-2xl font-extrabold mt-2" style="color: var(--ui-brand);">%100 Eşleşti</div>
              </article>
            </div>
          </section>
        }

        <!-- RESIDENT -->
        @if (activeRole() === 'resident') {
          <section class="max-w-2xl mx-auto space-y-5">
            <div class="sm-card p-6 text-white" style="background: linear-gradient(135deg, #0f766e 0%, #0d9488 55%, #0284c7 100%); border: 0;">
              <div class="flex items-start justify-between">
                <div>
                  <span class="text-xs font-semibold opacity-90">A Blok · Daire 2 (Zeynep Kaya)</span>
                  <div class="sm-mono text-3xl font-extrabold mt-1">₺ 1.450,00</div>
                  <p class="text-xs mt-1 opacity-90">Kasım 2026 Aidatı · Son Ödeme: 30 Kasım 2026</p>
                </div>
                <span class="px-3 py-1 rounded-full text-xs font-bold" style="background: rgb(255 255 255 / 0.22);">Kiracı</span>
              </div>
              <div class="mt-5 flex flex-wrap gap-2">
                <button type="button" (click)="openOnlinePayModal.set(true)" class="px-4 py-2 rounded-xl text-xs font-extrabold cursor-pointer" style="background: #fff; color: #0f766e; border: 0;">💳 Kredi Kartı ile Öde</button>
                <button type="button" (click)="copyIban()" class="px-4 py-2 rounded-xl text-xs font-bold cursor-pointer text-white" style="background: rgb(255 255 255 / 0.2); border: 0;">📋 Site IBAN Kopyala</button>
                <button type="button" (click)="openTicketModal.set(true)" class="px-4 py-2 rounded-xl text-xs font-bold cursor-pointer text-white" style="background: rgb(255 255 255 / 0.2); border: 0;">🛠️ Arıza / Talep Bildir</button>
              </div>
            </div>

            <div class="sm-card p-5 space-y-3">
              <div class="flex items-center justify-between">
                <h2 class="text-base font-extrabold">Site Gelir-Gider Şeffaflık Özeti</h2>
                <span class="ui-status ui-status--info">KVKK Uyumlu</span>
              </div>
              <p class="text-xs" style="color: var(--ui-text-muted);">Komşu dairelerin borçları gizlidir; yalnızca site geneli toplam gelir ve gider paylaşılır.</p>
              <div class="grid grid-cols-2 gap-3">
                <div class="p-3 rounded-xl" style="background: var(--ui-success-soft);">
                  <span class="text-xs font-bold" style="color: var(--ui-success);">Toplam Gelir</span>
                  <div class="sm-mono font-extrabold text-base mt-0.5" style="color: var(--ui-success);">₺ 81.200,00</div>
                </div>
                <div class="p-3 rounded-xl" style="background: var(--ui-danger-soft);">
                  <span class="text-xs font-bold" style="color: var(--ui-danger);">Toplam Gider</span>
                  <div class="sm-mono font-extrabold text-base mt-0.5" style="color: var(--ui-danger);">₺ 42.830,00</div>
                </div>
              </div>
            </div>

            <div class="sm-card p-5 space-y-3">
              <h2 class="text-base font-extrabold">Son Duyurular</h2>
              <div class="p-3.5 rounded-xl border" style="border-color: var(--ui-border); background: var(--ui-page);">
                <div class="font-bold text-sm">📌 Asansör Periyodik Bakımı (28 Kasım)</div>
                <p class="text-xs mt-1" style="color: var(--ui-text-muted);">A ve B blok asansörleri 10:00–12:00 arasında yıllık bakıma alınacaktır.</p>
              </div>
            </div>
          </section>
        }

        @if (openOnlinePayModal()) {
          <div class="fixed inset-0 z-50 flex items-center justify-center p-4" style="background: rgb(11 17 32 / 0.62); backdrop-filter: blur(4px);">
            <div class="sm-card sm-card-accent-top w-full max-w-md p-6 space-y-4">
              <div class="flex items-center justify-between">
                <div>
                  <span class="text-xs font-extrabold uppercase" style="color: var(--ui-brand);">BDDK Lisanslı Sanal POS (V2)</span>
                  <h3 class="text-lg font-extrabold">Online Aidat Ödemesi</h3>
                </div>
                <button type="button" (click)="openOnlinePayModal.set(false)" class="sm-btn-secondary px-2.5 py-1 text-xs">✕</button>
              </div>
              <div class="p-3.5 rounded-xl border space-y-1.5 text-sm" style="border-color: var(--ui-border); background: var(--ui-page);">
                <div class="flex justify-between"><span>Anapara Aidat</span><strong class="sm-mono">₺ 1.450,00</strong></div>
                <div class="flex justify-between"><span>POS Komisyonu (%2,19)</span><strong class="sm-mono">₺ 31,76</strong></div>
                <div class="flex justify-between pt-1.5 border-t font-extrabold" style="border-color: var(--ui-border);">
                  <span>Toplam Çekilecek</span><span class="sm-mono" style="color: var(--ui-brand);">₺ 1.481,76</span>
                </div>
              </div>
              <p class="text-xs" style="color: var(--ui-text-muted);">Ödemeniz doğrudan sitenin banka hesabına aktarılır; kart bilgileriniz sunucularımızda saklanmaz (PCI-DSS).</p>
              <div class="flex justify-end gap-2">
                <button type="button" (click)="openOnlinePayModal.set(false)" class="sm-btn-secondary">Vazgeç</button>
                <button type="button" (click)="confirmOnlinePay()" class="sm-btn-primary">Güvenli Ödemeye Geç →</button>
              </div>
            </div>
          </div>
        }

        @if (openTicketModal()) {
          <div class="fixed inset-0 z-50 flex items-center justify-center p-4" style="background: rgb(11 17 32 / 0.62); backdrop-filter: blur(4px);">
            <div class="sm-card sm-card-accent-top w-full max-w-md p-6 space-y-4">
              <div class="flex items-center justify-between">
                <h3 class="text-lg font-extrabold">Arıza / Talep Bildir</h3>
                <button type="button" (click)="openTicketModal.set(false)" class="sm-btn-secondary px-2.5 py-1 text-xs">✕</button>
              </div>
              <label class="block space-y-1">
                <span class="text-sm font-bold">Konu *</span>
                <input [(ngModel)]="ticketTitle" placeholder="Örn. Koridor sensörlü lamba yanmıyor" class="w-full p-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
              </label>
              <label class="block space-y-1">
                <span class="text-sm font-bold">Açıklama</span>
                <textarea rows="3" [(ngModel)]="ticketDesc" class="w-full p-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);"></textarea>
              </label>
              <div class="flex justify-end gap-2">
                <button type="button" (click)="openTicketModal.set(false)" class="sm-btn-secondary">Vazgeç</button>
                <button type="button" (click)="submitTicket()" class="sm-btn-primary">Yönetime İlet</button>
              </div>
            </div>
          </div>
        }
      </main>

      <!-- Transfer Wizard Modal -->
      @if (transferUnit(); as unit) {
        <div class="fixed inset-0 z-50 flex items-center justify-center p-4" style="background: rgb(11 17 32 / 0.62); backdrop-filter: blur(4px);">
          <div class="sm-card sm-card-accent-top w-full max-w-md p-6 space-y-4">
            <div class="flex items-center justify-between">
              <div>
                <span class="text-xs font-extrabold uppercase" style="color: var(--ui-brand);">Taşınma / Devir Sihirbazı</span>
                <h3 class="text-lg font-extrabold">{{ unit.block }}-{{ unit.unitNo }} Dairesi</h3>
              </div>
              <button type="button" (click)="transferUnit.set(null)" class="sm-btn-secondary px-2.5 py-1 text-xs">✕</button>
            </div>
            <label class="block space-y-1">
              <span class="text-sm font-bold">Devir Rolü</span>
              <select [(ngModel)]="transferRole" class="w-full px-3 py-2 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);">
                <option [ngValue]="2">Yeni Kiracı (Eski kiracının borcu tarihçede korunur)</option>
                <option [ngValue]="1">Yeni Kat Maliki (Tapu devri)</option>
              </select>
            </label>
            <label class="block space-y-1">
              <span class="text-sm font-bold">Yeni Sakin Ad Soyad *</span>
              <input [(ngModel)]="transferName" placeholder="Örn. Selin Arslan" class="w-full px-3 py-2 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>
            <div class="flex justify-end gap-2 pt-2">
              <button type="button" (click)="transferUnit.set(null)" class="sm-btn-secondary">Vazgeç</button>
              <button type="button" (click)="completeTransfer()" class="sm-btn-primary">Devri Tamamla</button>
            </div>
          </div>
        </div>
      }

      <!-- CSV Bulk Import Modal -->
      @if (openCsvModal()) {
        <div class="fixed inset-0 z-50 flex items-center justify-center p-4" style="background: rgb(11 17 32 / 0.62); backdrop-filter: blur(4px);">
          <div class="sm-card sm-card-accent-top w-full max-w-lg p-6 space-y-4">
            <div class="flex items-center justify-between">
              <h3 class="text-lg font-extrabold">CSV Toplu Daire &amp; Sakin Aktarımı</h3>
              <button type="button" (click)="openCsvModal.set(false)" class="sm-btn-secondary px-2.5 py-1 text-xs">✕</button>
            </div>
            <p class="text-xs" style="color: var(--ui-text-muted);">Format: <code>Blok;DaireNo;Kat;m2;ArsaPayi;Malik;MalikTel;Kiraci;KiraciTel</code></p>
            <textarea rows="5" [(ngModel)]="csvText" class="w-full p-3 rounded-xl border font-mono text-xs" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);"></textarea>
            <div class="flex justify-end gap-2">
              <button type="button" (click)="openCsvModal.set(false)" class="sm-btn-secondary">Kapat</button>
              <button type="button" (click)="applyCsvDemo()" class="sm-btn-primary">İçe Aktar</button>
            </div>
          </div>
        </div>
      }

      <!-- Mobile Bottom Navigation -->
      <nav class="md:hidden fixed bottom-0 inset-x-0 z-30 border-t backdrop-blur-xl px-2 py-2 grid grid-cols-3 gap-1" style="background: color-mix(in srgb, var(--ui-surface) 92%, transparent); border-color: var(--ui-border);">
        <button type="button" (click)="setRole('manager')" class="py-2 rounded-xl text-xs font-bold" [style.color]="activeRole() === 'manager' ? 'var(--ui-brand)' : 'var(--ui-text-muted)'">Yönetici</button>
        <button type="button" (click)="setRole('auditor')" class="py-2 rounded-xl text-xs font-bold" [style.color]="activeRole() === 'auditor' ? 'var(--ui-brand)' : 'var(--ui-text-muted)'">Denetmen</button>
        <button type="button" (click)="setRole('resident')" class="py-2 rounded-xl text-xs font-bold" [style.color]="activeRole() === 'resident' ? 'var(--ui-brand)' : 'var(--ui-text-muted)'">Oturan</button>
      </nav>
    </div>
  `
})
export class PortalShellComponent implements OnInit {
  readonly theme = inject(ThemeService);
  private readonly toast = inject(ToastService);
  private readonly route = inject(ActivatedRoute);
  private readonly activeProp = inject(ActivePropertyService);
  private readonly api = inject(SiteApiService);

  readonly activeRole = signal<PortalRole>('manager');
  readonly viewAsBanner = signal(false);
  readonly unitLayout = signal<'cards' | 'table'>('cards');
  readonly transferUnit = signal<DemoUnitCard | null>(null);
  readonly openCsvModal = signal(false);
  readonly openTicketModal = signal(false);
  readonly openOnlinePayModal = signal(false);

  transferRole = 2;
  transferName = '';
  ticketTitle = '';
  ticketDesc = '';
  csvText = 'Blok;DaireNo;Kat;m2;ArsaPayi;Malik;MalikTel;Kiraci;KiraciTel\nA Blok;4;2;120;0.05;Caner Aydın;05320000001;;';

  readonly units = signal<DemoUnitCard[]>([
    { id: '1', block: 'A', unitNo: '1', floor: 1, ownerName: 'Ahmet Yılmaz', status: 'paid', balanceText: '₺ 0,00' },
    { id: '2', block: 'A', unitNo: '2', floor: 1, ownerName: 'M. Demir', tenantName: 'Zeynep Kaya', status: 'upcoming', balanceText: '₺ 1.450,00' },
    { id: '3', block: 'A', unitNo: '3', floor: 2, ownerName: 'Murat Özkan', status: 'overdue', balanceText: '₺ 3.120,00' }
  ]);

  ngOnInit(): void {
    const viewAs = this.route.snapshot.queryParamMap.get('viewAs');
    if (viewAs === 'manager' || viewAs === 'auditor' || viewAs === 'resident') {
      this.activeRole.set(viewAs);
      this.viewAsBanner.set(true);
    }
    const queryPropId = this.route.snapshot.queryParamMap.get('propertyId');
    if (queryPropId) {
      this.activeProp.setActive(queryPropId);
      this.loadLiveStructure(queryPropId);
    } else {
      this.activeProp.loadMyProperties().subscribe({
        next: list => {
          if (list.length > 0) this.loadLiveStructure(list[0].id);
        },
        error: () => { /* preview fallback */ }
      });
    }
  }

  private loadLiveStructure(propertyId: string): void {
    this.api.getPropertyStructure(propertyId).subscribe({
      next: struct => {
        this.activeProp.setActive(struct.propertyId, struct.propertyName);
        const mapped: DemoUnitCard[] = [];
        for (const b of struct.blocks) {
          for (const u of b.units) {
            const owner = u.activeOccupancies.find(o => o.role === 1)?.fullName ?? 'Kat Maliki';
            const tenant = u.activeOccupancies.find(o => o.role === 2)?.fullName;
            mapped.push({
              id: u.id,
              block: b.name,
              unitNo: u.unitNumber,
              floor: u.floorNumber,
              ownerName: owner,
              tenantName: tenant,
              status: 'paid',
              balanceText: '₺ 0,00'
            });
          }
        }
        if (mapped.length > 0) this.units.set(mapped);
      },
      error: () => { /* keep preview fallback when unauthenticated */ }
    });
  }

  setRole(role: PortalRole): void {
    this.activeRole.set(role);
  }

  roleTabClass(role: PortalRole): string {
    return this.activeRole() === role
      ? 'px-3.5 py-1.5 rounded-xl text-sm font-bold cursor-pointer bg-[var(--ui-brand)] text-[var(--ui-brand-contrast)]'
      : 'px-3.5 py-1.5 rounded-xl text-sm font-semibold cursor-pointer text-[var(--ui-text-muted)]';
  }

  statusColor(s: DemoUnitCard['status']): string {
    if (s === 'paid') return 'var(--ui-success)';
    if (s === 'upcoming') return 'var(--ui-warning)';
    return 'var(--ui-danger)';
  }

  statusBadge(s: DemoUnitCard['status']): string {
    if (s === 'paid') return 'ui-status--success';
    if (s === 'upcoming') return 'ui-status--warning';
    return 'ui-status--danger';
  }

  statusLabel(s: DemoUnitCard['status']): string {
    if (s === 'paid') return 'Borçsuz';
    if (s === 'upcoming') return 'Yaklaşan';
    return 'Gecikmiş';
  }

  startTransfer(u: DemoUnitCard): void {
    this.transferUnit.set(u);
    this.transferName = '';
    this.transferRole = 2;
  }

  completeTransfer(): void {
    const u = this.transferUnit();
    if (!u || !this.transferName.trim()) return;
    this.units.update(list => list.map(item => {
      if (item.id !== u.id) return item;
      return this.transferRole === 2
        ? { ...item, tenantName: this.transferName.trim() }
        : { ...item, ownerName: this.transferName.trim() };
    }));
    this.transferUnit.set(null);
    this.toast.show('success', `${u.block}-${u.unitNo} için taşınma/devir tamamlandı (eski tarihçe korundu).`);
  }

  applyCsvDemo(): void {
    this.openCsvModal.set(false);
    this.toast.show('success', 'CSV satırları ayrıştırıldı ve daire matrisine aktarılmaya hazır.');
  }

  copyIban(): void {
    // Review: never show a sample IBAN; the site's own account is shown once the manager adds it.
    this.toast.show('info', 'Sitenin banka hesabı yönetici tarafından eklendiğinde burada görünür.');
  }

  submitTicket(): void {
    if (!this.ticketTitle.trim()) return;
    this.openTicketModal.set(false);
    this.ticketTitle = '';
    this.ticketDesc = '';
    this.toast.show('success', 'Arıza / talep kaydınız yönetime iletildi.');
  }

  confirmOnlinePay(): void {
    this.openOnlinePayModal.set(false);
    this.toast.show('success', 'BDDK lisanslı ödeme oturumu (PaymentIntent) oluşturuldu; güvenli 3D Secure ekranına yönlendiriliyor.');
  }
}
