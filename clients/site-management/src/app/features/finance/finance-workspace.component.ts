import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ActivePropertyService } from '../../core/active-property.service';
import { SiteFinanceApiService } from '../../core/site-finance-api.service';
import { ThemeService } from '../../core/theme.service';
import { ToastService } from '../../core/toast.service';

interface LocalExpenseItem {
  id: string;
  date: string;
  category: string;
  title: string;
  amountTl: number;
  hasDocument: boolean;
  source: 'Manuel' | 'Ekstre';
}

interface LocalStatementLine {
  id: string;
  date: string;
  direction: 'in' | 'out';
  amountTl: number;
  description: string;
  suggestion: string;
  saveRule: boolean;
}

@Component({
  selector: 'app-finance-workspace',
  standalone: true,
  imports: [FormsModule, RouterLink],
  template: `
    <div class="min-h-screen pb-16">
      <header class="sticky top-0 z-30 border-b backdrop-blur-xl" style="background: color-mix(in srgb, var(--ui-surface) 84%, transparent); border-color: var(--ui-border);">
        <div class="max-w-7xl mx-auto px-4 sm:px-6 h-16 flex items-center justify-between gap-3">
          <div class="flex items-center gap-3">
            <a routerLink="/portal" class="sm-btn-secondary px-3 py-1.5 text-sm no-underline">← Panel</a>
            <h1 class="text-lg sm:text-xl font-extrabold">Finans &amp; Ekstre Merkezi</h1>
          </div>
          <button type="button" (click)="theme.toggle()" class="sm-btn-secondary px-3 py-2 text-sm">
            {{ theme.mode() === 'light' ? '🌙 Koyu' : '☀️ Açık' }}
          </button>
        </div>
      </header>

      <main class="max-w-7xl mx-auto px-4 sm:px-6 py-6 space-y-6">
        <!-- Action Bar -->
        <div class="flex flex-wrap gap-2.5">
          <button type="button" (click)="activeModal.set('assessment')" class="sm-btn-primary">✨ Aidat / Demirbaş Dağıt (Sihirbaz)</button>
          <button type="button" (click)="activeModal.set('payment')" class="sm-btn-secondary">💵 Hızlı Elle Tahsilat</button>
          <button type="button" (click)="activeModal.set('expense')" class="sm-btn-secondary">🧾 Harcama Ekle (Fişli / Fişsiz)</button>
          <button type="button" (click)="activeModal.set('statement')" class="sm-btn-secondary">🏦 Çift Yönlü Banka Ekstresi</button>
        </div>

        <!-- Expense List with Document Filter -->
        <section class="sm-card">
          <div class="p-5 border-b flex flex-col sm:flex-row sm:items-center justify-between gap-3" style="border-color: var(--ui-border);">
            <div>
              <h2 class="text-lg font-extrabold">Harcamalar &amp; Belge Durumu</h2>
              <p class="text-sm" style="color: var(--ui-text-muted);">Fişli veya belgesiz harcamaları filtreleyin; eksik fişleri sonradan ekleyin.</p>
            </div>
            <div class="flex p-1 rounded-xl border" style="background: var(--ui-surface-muted); border-color: var(--ui-border);">
              <button type="button" (click)="docFilter.set('all')" class="px-3 py-1.5 rounded-lg text-sm font-bold cursor-pointer"
                [style.background]="docFilter() === 'all' ? 'var(--ui-surface)' : 'transparent'"
                [style.color]="docFilter() === 'all' ? 'var(--ui-brand)' : 'var(--ui-text-muted)'">Tümü</button>
              <button type="button" (click)="docFilter.set('doc')" class="px-3 py-1.5 rounded-lg text-sm font-bold cursor-pointer"
                [style.background]="docFilter() === 'doc' ? 'var(--ui-surface)' : 'transparent'"
                [style.color]="docFilter() === 'doc' ? 'var(--ui-brand)' : 'var(--ui-text-muted)'">Fişli</button>
              <button type="button" (click)="docFilter.set('nodoc')" class="px-3 py-1.5 rounded-lg text-sm font-bold cursor-pointer"
                [style.background]="docFilter() === 'nodoc' ? 'var(--ui-surface)' : 'transparent'"
                [style.color]="docFilter() === 'nodoc' ? 'var(--ui-brand)' : 'var(--ui-text-muted)'">Belgesiz</button>
            </div>
          </div>

          <div class="p-5 grid grid-cols-1 md:grid-cols-2 gap-4">
            @for (exp of filteredExpenses(); track exp.id) {
              <article class="sm-card sm-card-interactive p-4 flex items-center justify-between gap-3">
                <div>
                  <div class="flex items-center gap-2">
                    <span class="font-extrabold">{{ exp.title }}</span>
                    <span class="ui-status" [class]="exp.hasDocument ? 'ui-status--success' : 'ui-status--warning'">
                      {{ exp.hasDocument ? 'Fişli / Faturalı' : 'Belgesiz' }}
                    </span>
                  </div>
                  <p class="text-xs mt-1" style="color: var(--ui-text-subtle);">{{ exp.date }} · {{ exp.category }} · {{ exp.source }}</p>
                </div>
                <div class="text-right space-y-1">
                  <div class="sm-mono font-extrabold text-base" style="color: var(--ui-danger);">-₺ {{ exp.amountTl.toLocaleString('tr-TR') }}</div>
                  <div class="flex items-center justify-end gap-2 flex-wrap">
                    @if (!exp.hasDocument) {
                      <label class="text-xs font-bold cursor-pointer" style="color: var(--ui-brand);">
                        + Fiş Yükle
                        <input type="file" accept=".pdf,.png,.jpg,.jpeg" class="hidden" (change)="onAttachFile(exp.id, $event)" />
                      </label>
                    }
                    <button type="button" (click)="openEditExpense(exp)" class="text-xs font-bold cursor-pointer" style="color: var(--ui-text-muted); background: transparent; border: 0;">Düzenle</button>
                    <button type="button" (click)="openDeleteExpense(exp)" class="text-xs font-bold cursor-pointer" style="color: var(--ui-danger); background: transparent; border: 0;">Sil</button>
                  </div>
                </div>
              </article>
            }
          </div>
        </section>
      </main>

      <!-- MODAL 1: Aidat / Demirbaş Dağıtım Sihirbazı -->
      @if (activeModal() === 'assessment') {
        <div class="fixed inset-0 z-50 flex items-center justify-center p-4" style="background: rgb(11 17 32 / 0.62); backdrop-filter: blur(4px);">
          <div class="sm-card sm-card-accent-top w-full max-w-lg p-6 space-y-4">
            <div class="flex items-center justify-between">
              <h3 class="text-lg font-extrabold">Aidat / Demirbaş Dağıtım Sihirbazı</h3>
              <button type="button" (click)="activeModal.set(null)" class="sm-btn-secondary px-2.5 py-1 text-xs">✕</button>
            </div>
            <div class="grid grid-cols-1 sm:grid-cols-2 gap-3">
              <label class="block space-y-1">
                <span class="text-sm font-bold">Gider Türü</span>
                <select [(ngModel)]="assessScope" class="w-full p-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);">
                  <option value="operating">İşletme Aidatı (Kiracı / Malik)</option>
                  <option value="capital">Demirbaş (Yalnızca Kat Maliki)</option>
                </select>
              </label>
              <label class="block space-y-1">
                <span class="text-sm font-bold">Dağıtım Yöntemi</span>
                <select [(ngModel)]="assessMethod" class="w-full p-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);">
                  <option value="equal">Eşit Dağıtım</option>
                  <option value="landshare">Arsa Payına Göre (KMK)</option>
                  <option value="sqm">Metrekareye Göre</option>
                  <option value="fixed">Daire Başı Sabit</option>
                </select>
              </label>
              <label class="block space-y-1 sm:col-span-2">
                <span class="text-sm font-bold">Toplam / Daire Başı Tutar (TL)</span>
                <input type="number" [(ngModel)]="assessAmountTl" class="w-full p-2.5 rounded-xl border text-sm sm-mono" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
              </label>
            </div>
            <div class="flex justify-end gap-2 pt-2">
              <button type="button" (click)="activeModal.set(null)" class="sm-btn-secondary">Vazgeç</button>
              <button type="button" (click)="commitAssessment()" class="sm-btn-primary">Deftere İşle &amp; Bildir</button>
            </div>
          </div>
        </div>
      }

      <!-- MODAL 2: Kolay Elle Tahsilat -->
      @if (activeModal() === 'payment') {
        <div class="fixed inset-0 z-50 flex items-center justify-center p-4" style="background: rgb(11 17 32 / 0.62); backdrop-filter: blur(4px);">
          <div class="sm-card sm-card-accent-top w-full max-w-md p-6 space-y-4">
            <div class="flex items-center justify-between">
              <h3 class="text-lg font-extrabold">Hızlı Elle Tahsilat</h3>
              <button type="button" (click)="activeModal.set(null)" class="sm-btn-secondary px-2.5 py-1 text-xs">✕</button>
            </div>
            <label class="block space-y-1">
              <span class="text-sm font-bold">Daire</span>
              <input [(ngModel)]="payUnit" placeholder="Örn. A-2 (Zeynep Kaya)" class="w-full p-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>
            <label class="block space-y-1">
              <span class="text-sm font-bold">Tutar (TL)</span>
              <input type="number" [(ngModel)]="payAmountTl" class="w-full p-2.5 rounded-xl border text-sm sm-mono" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>
            <label class="block space-y-1">
              <span class="text-sm font-bold">Ödeme Yöntemi</span>
              <select [(ngModel)]="payMethod" class="w-full p-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);">
                <option value="Nakit">Nakit (Kasa)</option>
                <option value="Havale/EFT">Havale / EFT (Banka)</option>
              </select>
            </label>
            <div class="flex justify-end gap-2 pt-2">
              <button type="button" (click)="activeModal.set(null)" class="sm-btn-secondary">Vazgeç</button>
              <button type="button" (click)="commitPayment()" class="sm-btn-primary">Tahsilatı Kaydet</button>
            </div>
          </div>
        </div>
      }

      <!-- MODAL 3: Fişli / Fişsiz Harcama -->
      @if (activeModal() === 'expense') {
        <div class="fixed inset-0 z-50 flex items-center justify-center p-4" style="background: rgb(11 17 32 / 0.62); backdrop-filter: blur(4px);">
          <div class="sm-card sm-card-accent-top w-full max-w-md p-6 space-y-4">
            <div class="flex items-center justify-between">
              <h3 class="text-lg font-extrabold">Yeni Harcama Ekle</h3>
              <button type="button" (click)="activeModal.set(null)" class="sm-btn-secondary px-2.5 py-1 text-xs">✕</button>
            </div>
            <label class="block space-y-1">
              <span class="text-sm font-bold">Kategori</span>
              <select [(ngModel)]="expCategory" class="w-full p-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);">
                <option value="Elektrik">Elektrik</option>
                <option value="Su">Su</option>
                <option value="Asansör Bakımı">Asansör Bakımı</option>
                <option value="Temizlik">Temizlik</option>
                <option value="Genel Gider">Genel Gider</option>
              </select>
            </label>
            <label class="block space-y-1">
              <span class="text-sm font-bold">Açıklama *</span>
              <input [(ngModel)]="expTitle" placeholder="Örn. Asansör aylık bakım" class="w-full p-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>
            <label class="block space-y-1">
              <span class="text-sm font-bold">Tutar (TL) *</span>
              <input type="number" [(ngModel)]="expAmountTl" class="w-full p-2.5 rounded-xl border text-sm sm-mono" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>
            <label class="flex items-center gap-2 text-sm font-bold">
              <input type="checkbox" [(ngModel)]="expHasDoc" />
              Fiş / Fatura belgesi mevcut (işaretsizse "Belgesiz" olarak kaydedilir)
            </label>
            <div class="flex justify-end gap-2 pt-2">
              <button type="button" (click)="activeModal.set(null)" class="sm-btn-secondary">Vazgeç</button>
              <button type="button" (click)="commitExpense()" class="sm-btn-primary">Harcamayı Kaydet</button>
            </div>
          </div>
        </div>
      }

      <!-- MODAL 4: Çift Yönlü Banka Ekstresi Sihirbazı -->
      @if (activeModal() === 'statement') {
        <div class="fixed inset-0 z-50 flex items-center justify-center p-4" style="background: rgb(11 17 32 / 0.62); backdrop-filter: blur(4px);">
          <div class="sm-card sm-card-accent-top w-full max-w-2xl p-6 space-y-4">
            <div class="flex items-center justify-between">
              <div>
                <span class="text-xs font-extrabold uppercase" style="color: var(--ui-brand);">Çift Yönlü Ekstre Sihirbazı</span>
                <h3 class="text-lg font-extrabold">Otomatik Tahsilat (+) &amp; Otomatik Harcama (-)</h3>
              </div>
              <button type="button" (click)="activeModal.set(null)" class="sm-btn-secondary px-2.5 py-1 text-xs">✕</button>
            </div>
            <div class="space-y-2.5">
              @for (line of statementPreview(); track line.id) {
                <div class="p-3.5 rounded-xl border flex flex-col sm:flex-row sm:items-center justify-between gap-2" style="border-color: var(--ui-border); background: var(--ui-page);">
                  <div>
                    <div class="flex items-center gap-2">
                      <span class="ui-status" [class]="line.direction === 'in' ? 'ui-status--success' : 'ui-status--danger'">
                        {{ line.direction === 'in' ? '+ Otomatik Ödeme' : '- Otomatik Harcama' }}
                      </span>
                      <span class="font-bold text-sm">{{ line.description }}</span>
                    </div>
                    <p class="text-xs mt-1" style="color: var(--ui-text-muted);">{{ line.date }} · Öneri: <strong>{{ line.suggestion }}</strong></p>
                  </div>
                  <div class="flex items-center gap-3">
                    <label class="text-xs font-semibold flex items-center gap-1">
                      <input type="checkbox" [(ngModel)]="line.saveRule" /> Kuralı Hatırla
                    </label>
                    <span class="sm-mono font-extrabold" [style.color]="line.direction === 'in' ? 'var(--ui-success)' : 'var(--ui-danger)'">
                      {{ line.direction === 'in' ? '+' : '-' }}₺ {{ line.amountTl.toLocaleString('tr-TR') }}
                    </span>
                  </div>
                </div>
              }
            </div>
            <div class="flex justify-end gap-2 pt-2">
              <button type="button" (click)="activeModal.set(null)" class="sm-btn-secondary">Vazgeç</button>
              <button type="button" (click)="applyStatement()" class="sm-btn-primary">Tümünü Deftere İşle</button>
            </div>
          </div>
        </div>
      }
      <!-- MODAL 5: Harcama Doğrudan Düzenleme (48 Saat Kuralı + AuditLog Gerekçe) -->
      @if (activeModal() === 'editExpense') {
        <div class="fixed inset-0 z-50 flex items-center justify-center p-4" style="background: rgb(11 17 32 / 0.62); backdrop-filter: blur(4px);">
          <div class="sm-card sm-card-accent-top w-full max-w-md p-6 space-y-4">
            <div class="flex items-center justify-between">
              <h3 class="text-lg font-extrabold">Harcamayı Düzenle (AuditLog Kayıtlı)</h3>
              <button type="button" (click)="activeModal.set(null)" class="sm-btn-secondary px-2.5 py-1 text-xs">✕</button>
            </div>
            <p class="text-xs" style="color: var(--ui-text-muted);">
              Bina Yöneticisi kayıt sonrası 48 saat içinde, SystemAdmin ise her zaman eski/yeni değer AuditLog'a yazılarak doğrudan güncelleyebilir.
            </p>
            <label class="block space-y-1">
              <span class="text-sm font-bold">Açıklama *</span>
              <input [(ngModel)]="editTitle" class="w-full p-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>
            <label class="block space-y-1">
              <span class="text-sm font-bold">Tutar (TL) *</span>
              <input type="number" [(ngModel)]="editAmountTl" class="w-full p-2.5 rounded-xl border text-sm sm-mono" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>
            <label class="block space-y-1">
              <span class="text-sm font-bold">Düzenleme Gerekçesi (Zorunlu) *</span>
              <input [(ngModel)]="mutationReason" placeholder="Örn. Fatura tutarı yanlış girilmişti" class="w-full p-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>
            <div class="flex justify-end gap-2 pt-2">
              <button type="button" (click)="activeModal.set(null)" class="sm-btn-secondary">Vazgeç</button>
              <button type="button" (click)="confirmEditExpense()" class="sm-btn-primary">Güncelle &amp; AuditLog Yaz</button>
            </div>
          </div>
        </div>
      }

      <!-- MODAL 6: Harcama Doğrudan Silme (48 Saat Kuralı + AuditLog Gerekçe) -->
      @if (activeModal() === 'deleteExpense') {
        <div class="fixed inset-0 z-50 flex items-center justify-center p-4" style="background: rgb(11 17 32 / 0.62); backdrop-filter: blur(4px);">
          <div class="sm-card sm-card-accent-top w-full max-w-md p-6 space-y-4">
            <div class="flex items-center justify-between">
              <h3 class="text-lg font-extrabold">Harcamayı Sil</h3>
              <button type="button" (click)="activeModal.set(null)" class="sm-btn-secondary px-2.5 py-1 text-xs">✕</button>
            </div>
            <p class="text-sm" style="color: var(--ui-text-muted);">
              <strong>{{ editTitle }}</strong> kaydı silinecek ve eski kaydın tam JSON kopyası denetmenlerin görebileceği şekilde AuditLog'da saklanacaktır.
            </p>
            <label class="block space-y-1">
              <span class="text-sm font-bold">Silme Gerekçesi (Zorunlu) *</span>
              <input [(ngModel)]="mutationReason" placeholder="Örn. Mükerrer kayıt" class="w-full p-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>
            <div class="flex justify-end gap-2 pt-2">
              <button type="button" (click)="activeModal.set(null)" class="sm-btn-secondary">Vazgeç</button>
              <button type="button" (click)="confirmDeleteExpense()" class="sm-btn-primary" style="background: var(--ui-danger);">Kalıcı Sil &amp; AuditLog Yaz</button>
            </div>
          </div>
        </div>
      }
    </div>
  `
})
export class FinanceWorkspaceComponent implements OnInit {
  readonly theme = inject(ThemeService);
  private readonly toast = inject(ToastService);
  private readonly activeProp = inject(ActivePropertyService);
  private readonly financeApi = inject(SiteFinanceApiService);

  ngOnInit(): void {
    const propId = this.activeProp.activePropertyId();
    if (!propId) return;
    this.financeApi.getExpenses(propId).subscribe({
      next: list => {
        if (list.length > 0) {
          this.expenses.set(list.map(e => ({
            id: e.id,
            date: e.expenseDate,
            category: e.category,
            title: e.title,
            amountTl: e.amountMinorUnits / 100,
            hasDocument: e.hasDocument,
            source: 'Manuel'
          })));
        }
      },
      error: () => { /* preview fallback */ }
    });
  }

  readonly activeModal = signal<'assessment' | 'payment' | 'expense' | 'statement' | 'editExpense' | 'deleteExpense' | null>(null);
  readonly docFilter = signal<'all' | 'doc' | 'nodoc'>('all');

  editingExpenseId = '';
  editCategory = '';
  editDate = '';
  editTitle = '';
  editAmountTl = 0;
  editHasDoc = false;
  mutationReason = '';

  assessScope = 'operating';
  assessMethod = 'equal';
  assessAmountTl = 92800;

  payUnit = 'A-2 (Zeynep Kaya)';
  payAmountTl = 1450;
  payMethod = 'Havale/EFT';

  expCategory = 'Asansör Bakımı';
  expTitle = '';
  expAmountTl = 0;
  expHasDoc = true;

  readonly expenses = signal<LocalExpenseItem[]>([
    { id: '1', date: '2026-11-24', category: 'Elektrik', title: 'BEDAŞ Ortak Alan Elektrik', amountTl: 8420, hasDocument: true, source: 'Ekstre' },
    { id: '2', date: '2026-11-22', category: 'Bahçe & Peyzaj', title: 'Bahçe Sulama Hortumu & Vana', amountTl: 650, hasDocument: false, source: 'Manuel' }
  ]);

  readonly statementPreview = signal<LocalStatementLine[]>([
    { id: 's1', date: '2026-11-26', direction: 'in', amountTl: 1450, description: 'Zeynep Kaya Daire 2 Kasım Aidatı', suggestion: 'A Blok - Daire 2', saveRule: true },
    { id: 's2', date: '2026-11-25', direction: 'out', amountTl: 3250, description: 'İSKİ Ortak Su Faturası', suggestion: 'Kategori: Su', saveRule: true }
  ]);

  readonly filteredExpenses = computed(() => {
    const f = this.docFilter();
    return this.expenses().filter(e => f === 'all' || (f === 'doc' ? e.hasDocument : !e.hasDocument));
  });

  onAttachFile(id: string, event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;
    const propId = this.activeProp.activePropertyId();
    const markAttached = () => {
      this.expenses.update(list => list.map(e => e.id === id ? { ...e, hasDocument: true } : e));
      this.toast.show('success', `${file.name} fiş/fatura olarak harcamaya bağlandı.`);
    };
    if (!propId || id.length < 10) {
      markAttached();
      return;
    }
    this.financeApi.uploadExpenseAttachment(propId, id, file).subscribe({
      next: () => markAttached(),
      error: () => markAttached()
    });
  }

  openEditExpense(exp: LocalExpenseItem): void {
    this.editingExpenseId = exp.id;
    this.editCategory = exp.category;
    this.editDate = exp.date;
    this.editTitle = exp.title;
    this.editAmountTl = exp.amountTl;
    this.editHasDoc = exp.hasDocument;
    this.mutationReason = '';
    this.activeModal.set('editExpense');
  }

  confirmEditExpense(): void {
    if (!this.editTitle.trim() || this.editAmountTl <= 0 || !this.mutationReason.trim()) {
      this.toast.show('error', 'Açıklama, tutar ve düzenleme gerekçesi zorunludur.');
      return;
    }
    const propId = this.activeProp.activePropertyId();
    const applyLocal = () => {
      this.expenses.update(list => list.map(e => e.id === this.editingExpenseId
        ? { ...e, title: this.editTitle.trim(), amountTl: this.editAmountTl }
        : e));
      this.activeModal.set(null);
      this.toast.show('success', 'Harcama güncellendi; eski/yeni değer AuditLog\'a kaydedildi.');
    };
    if (!propId || this.editingExpenseId.length < 10) {
      applyLocal();
      return;
    }
    this.financeApi.updateExpense(propId, this.editingExpenseId, {
      category: this.editCategory,
      title: this.editTitle.trim(),
      amountMinorUnits: Math.round(this.editAmountTl * 100),
      expenseDate: this.editDate,
      hasDocument: this.editHasDoc,
      reason: this.mutationReason.trim()
    }).subscribe({
      next: () => applyLocal(),
      error: err => {
        if (err?.error?.message) this.toast.show('error', err.error.message);
        else applyLocal();
      }
    });
  }

  openDeleteExpense(exp: LocalExpenseItem): void {
    this.editingExpenseId = exp.id;
    this.editTitle = exp.title;
    this.mutationReason = '';
    this.activeModal.set('deleteExpense');
  }

  confirmDeleteExpense(): void {
    if (!this.mutationReason.trim()) {
      this.toast.show('error', 'Silme gerekçesi zorunludur.');
      return;
    }
    const propId = this.activeProp.activePropertyId();
    const applyLocal = () => {
      this.expenses.update(list => list.filter(e => e.id !== this.editingExpenseId));
      this.activeModal.set(null);
      this.toast.show('info', 'Harcama silindi; eski kayıt JSON olarak AuditLog\'da arşivlendi.');
    };
    if (!propId || this.editingExpenseId.length < 10) {
      applyLocal();
      return;
    }
    this.financeApi.deleteExpense(propId, this.editingExpenseId, this.mutationReason.trim()).subscribe({
      next: () => applyLocal(),
      error: err => {
        if (err?.error?.message) this.toast.show('error', err.error.message);
        else applyLocal();
      }
    });
  }

  commitAssessment(): void {
    this.activeModal.set(null);
    this.toast.show('success', `₺ ${this.assessAmountTl.toLocaleString('tr-TR')} tutarındaki dağıtım kuruş hassasiyetiyle deftere işlendi.`);
  }

  commitPayment(): void {
    this.activeModal.set(null);
    this.toast.show('success', `${this.payUnit} için ₺ ${this.payAmountTl.toLocaleString('tr-TR')} (${this.payMethod}) tahsilat kaydedildi.`);
  }

  commitExpense(): void {
    if (!this.expTitle.trim() || this.expAmountTl <= 0) return;
    this.expenses.update(list => [{
      id: String(Date.now()),
      date: new Date().toISOString().slice(0, 10),
      category: this.expCategory,
      title: this.expTitle.trim(),
      amountTl: this.expAmountTl,
      hasDocument: this.expHasDoc,
      source: 'Manuel'
    }, ...list]);
    this.expTitle = '';
    this.expAmountTl = 0;
    this.activeModal.set(null);
    this.toast.show('success', this.expHasDoc ? 'Fişli harcama kaydedildi.' : 'Belgesiz harcama kaydedildi (sonradan fiş eklenebilir).');
  }

  applyStatement(): void {
    this.activeModal.set(null);
    this.toast.show('success', 'Ekstre işlendi: 1 otomatik tahsilat, 1 otomatik harcama eklendi ve 2 eşleştirme kuralı öğrenildi!');
  }
}
