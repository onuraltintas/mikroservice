import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ActivePropertyService } from '../../core/active-property.service';
import { ThemeService } from '../../core/theme.service';
import { ToastService } from '../../core/toast.service';

interface AgingRow {
  unit: string;
  resident: string;
  assessedTl: number;
  paidTl: number;
  balanceTl: number;
  overdueDays: number;
  bucket: string;
}

@Component({
  selector: 'app-reports-audit',
  standalone: true,
  imports: [FormsModule, RouterLink],
  template: `
    <div class="min-h-screen pb-16">
      <header class="sticky top-0 z-30 border-b backdrop-blur-xl" style="background: color-mix(in srgb, var(--ui-surface) 84%, transparent); border-color: var(--ui-border);">
        <div class="max-w-7xl mx-auto px-3 sm:px-6 min-h-16 py-2 flex flex-wrap items-center justify-between gap-2">
          <div class="flex items-center gap-2 min-w-0">
            <a routerLink="/portal" class="sm-btn-secondary px-2.5 py-1.5 text-sm no-underline shrink-0">← Panel</a>
            <h1 class="text-base sm:text-xl font-extrabold truncate">Raporlar &amp; Denetim</h1>
          </div>
          <div class="flex items-center gap-1.5 sm:gap-2 shrink-0">
            <button type="button" (click)="exportCsv()" class="sm-btn-primary px-3 py-1.5 text-xs sm:text-sm whitespace-nowrap">
              ⬇ CSV<span class="hidden sm:inline"> / Excel İndir</span>
            </button>
            <button type="button" (click)="printPdf()" class="sm-btn-secondary px-3 py-1.5 text-sm hidden sm:inline-flex whitespace-nowrap">🖨 PDF Yazdır</button>
            <button type="button" (click)="theme.toggle()" class="sm-btn-secondary px-2.5 py-1.5 text-sm shrink-0">
              {{ theme.mode() === 'light' ? '🌙' : '☀️' }}
            </button>
          </div>
        </div>
      </header>

      <main class="max-w-7xl mx-auto px-4 sm:px-6 py-6 space-y-6">
        <!-- Multi-dimensional Filter Bar -->
        <section class="sm-card p-5 grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-3 items-end">
          <label class="block space-y-1">
            <span class="text-xs font-bold" style="color: var(--ui-text-muted);">Yaşlandırma / Durum</span>
            <select [ngModel]="bucketFilter()" (ngModelChange)="bucketFilter.set($event)" class="w-full p-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);">
              <option value="all">Tüm Daireler</option>
              <option value="Borçsuz">Borçsuz</option>
              <option value="1–30 Gün">1–30 Gün Gecikmiş</option>
              <option value="31–60 Gün">31–60 Gün Gecikmiş</option>
              <option value="90+ Gün">90+ Gün Gecikmiş</option>
            </select>
          </label>
          <label class="block space-y-1 sm:col-span-2">
            <span class="text-xs font-bold" style="color: var(--ui-text-muted);">Daire veya Sakin Ara</span>
            <input [ngModel]="search()" (ngModelChange)="search.set($event)" placeholder="Örn. A-3 veya Murat Özkan" class="w-full p-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
          </label>
          <button type="button" (click)="resetFilters()" class="sm-btn-secondary w-full">Filtreleri Temizle</button>
        </section>

        <!-- Unit Balances & Aging Table (Desktop) / Cards (Mobile) -->
        <section class="sm-card">
          <div class="p-5 border-b" style="border-color: var(--ui-border);">
            <h2 class="text-lg font-extrabold">Daire Bazlı Mizan &amp; Yaşlandırma Raporu</h2>
            <p class="text-sm" style="color: var(--ui-text-muted);">Tahakkuk, tahsilat, kalan bakiye ve 30/60/90+ gün gecikme sınıflandırması.</p>
          </div>

          <div class="hidden md:block ui-table-wrap border-0 rounded-none">
            <table>
              <thead>
                <tr>
                  <th>Daire</th>
                  <th>Sakin</th>
                  <th>Toplam Tahakkuk</th>
                  <th>Toplam Ödeme</th>
                  <th>Kalan Bakiye</th>
                  <th>Yaşlandırma</th>
                </tr>
              </thead>
              <tbody>
                @for (row of filteredRows(); track row.unit) {
                  <tr>
                    <td class="sm-mono font-bold">{{ row.unit }}</td>
                    <td class="font-semibold">{{ row.resident }}</td>
                    <td class="sm-mono">₺ {{ row.assessedTl.toLocaleString('tr-TR') }}</td>
                    <td class="sm-mono" style="color: var(--ui-success);">₺ {{ row.paidTl.toLocaleString('tr-TR') }}</td>
                    <td class="sm-mono font-extrabold" [style.color]="row.balanceTl > 0 ? 'var(--ui-danger)' : 'var(--ui-success)'">₺ {{ row.balanceTl.toLocaleString('tr-TR') }}</td>
                    <td>
                      <span class="ui-status" [class]="row.balanceTl === 0 ? 'ui-status--success' : (row.overdueDays > 30 ? 'ui-status--danger' : 'ui-status--warning')">
                        {{ row.bucket }}
                      </span>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>

          <!-- Mobile Auto-Cards -->
          <div class="md:hidden p-4 space-y-3">
            @for (row of filteredRows(); track row.unit) {
              <article class="sm-card p-4 space-y-2">
                <div class="flex items-center justify-between">
                  <span class="sm-mono font-extrabold">{{ row.unit }} · {{ row.resident }}</span>
                  <span class="ui-status" [class]="row.balanceTl === 0 ? 'ui-status--success' : 'ui-status--danger'">{{ row.bucket }}</span>
                </div>
                <div class="flex justify-between text-sm">
                  <span style="color: var(--ui-text-muted);">Kalan Bakiye</span>
                  <strong class="sm-mono">₺ {{ row.balanceTl.toLocaleString('tr-TR') }}</strong>
                </div>
              </article>
            }
          </div>
        </section>

        <!-- Audit Log -->
        <section class="sm-card p-5 space-y-3">
          <h2 class="text-lg font-extrabold">Değiştirilemez İşlem Geçmişi (Audit Log)</h2>
          <div class="space-y-2 text-sm">
            <div class="p-3.5 rounded-xl border flex flex-wrap justify-between gap-2" style="border-color: var(--ui-border); background: var(--ui-page);">
              <span><strong>26 Kas 14:22</strong> · Çift Yönlü Banka Ekstresi işlendi (14 tahsilat, 3 harcama)</span>
              <span class="ui-status ui-status--info">BankStatementApplied</span>
            </div>
            <div class="p-3.5 rounded-xl border flex flex-wrap justify-between gap-2" style="border-color: var(--ui-border); background: var(--ui-page);">
              <span><strong>24 Kas 09:10</strong> · Ters Kayıt (Reversal) — A-4 hatalı tutar iptal edildi</span>
              <span class="ui-status ui-status--warning">LedgerEntryReversed</span>
            </div>
          </div>
        </section>
      </main>
    </div>
  `
})
export class ReportsAuditComponent implements OnInit {
  readonly theme = inject(ThemeService);
  private readonly toast = inject(ToastService);
  private readonly http = inject(HttpClient);
  private readonly activeProp = inject(ActivePropertyService);

  ngOnInit(): void {
    const propId = this.activeProp.activePropertyId();
    if (!propId) return;
    this.http.get<Array<{
      blockName: string; unitNumber: string; primaryResidentName?: string;
      totalAssessedMinorUnits: number; totalPaidMinorUnits: number; balanceMinorUnits: number;
      maxOverdueDays: number; agingBucket: string;
    }>>(`/api/site-management/v1/properties/${propId}/reports/unit-balances`).subscribe({
      next: list => {
        if (list.length > 0) {
          this.rows.set(list.map(x => ({
            unit: `${x.blockName}-${x.unitNumber}`,
            resident: x.primaryResidentName || '—',
            assessedTl: x.totalAssessedMinorUnits / 100,
            paidTl: x.totalPaidMinorUnits / 100,
            balanceTl: x.balanceMinorUnits / 100,
            overdueDays: x.maxOverdueDays,
            bucket: x.agingBucket
          })));
        }
      },
      error: () => { /* preview fallback */ }
    });
  }

  readonly bucketFilter = signal('all');
  readonly search = signal('');

  private readonly rows = signal<AgingRow[]>([
    { unit: 'A-1', resident: 'Ahmet Yılmaz', assessedTl: 17400, paidTl: 17400, balanceTl: 0, overdueDays: 0, bucket: 'Borçsuz' },
    { unit: 'A-2', resident: 'Zeynep Kaya', assessedTl: 17400, paidTl: 15950, balanceTl: 1450, overdueDays: 12, bucket: '1–30 Gün' },
    { unit: 'A-3', resident: 'Murat Özkan', assessedTl: 17400, paidTl: 14280, balanceTl: 3120, overdueDays: 42, bucket: '31–60 Gün' },
    { unit: 'B-4', resident: 'Hakan Çelik', assessedTl: 17400, paidTl: 11200, balanceTl: 6200, overdueDays: 98, bucket: '90+ Gün' }
  ]);

  readonly filteredRows = computed(() => {
    const q = this.search().trim().toLowerCase();
    const bucket = this.bucketFilter();
    return this.rows().filter(r =>
      (bucket === 'all' || r.bucket === bucket)
      && (!q || r.unit.toLowerCase().includes(q) || r.resident.toLowerCase().includes(q))
    );
  });

  resetFilters(): void {
    this.bucketFilter.set('all');
    this.search.set('');
  }

  exportCsv(): void {
    const header = 'Daire;Sakin;TahakkukTL;OdemeTL;BakiyeTL;Yaslandirma\n';
    const body = this.filteredRows().map(r => `${r.unit};${r.resident};${r.assessedTl};${r.paidTl};${r.balanceTl};${r.bucket}`).join('\n');
    const blob = new Blob(['\uFEFF' + header + body], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = 'daire-mizan-yaslandirma.csv';
    a.click();
    URL.revokeObjectURL(url);
    this.toast.show('success', 'Mizan ve yaşlandırma raporu (CSV / Excel uyumlu) indirildi.');
  }

  printPdf(): void {
    window.print();
  }
}
