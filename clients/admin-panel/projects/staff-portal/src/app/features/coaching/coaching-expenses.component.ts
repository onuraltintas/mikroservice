import { CommonModule } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Subscription, finalize } from 'rxjs';
import { CoachingExpense, CoachingExpenseCategory, CoachingExpenseInput, CoachingExpenseList, CoachingExpenseService, CoachingNetIncome } from './coaching-expense.service';
import { saveXlsx } from '../../../../../../src/app/shared/spreadsheet';
import { trMoney } from '../../../../../../../shared/utils/tr-number';
import { EXPENSE_CATEGORIES, expenseCategoryName, expenseRows, netRows } from './coaching-expense-export';
import { coachingFeedback, coachingToaster } from '../../../../../../src/app/features/coaching-portal/coaching-feedback';
import { monthName } from '../../../../../../src/app/features/coaching-portal/coaching-finance-export';
import { collectCoachingReportPages } from '../../../../../../src/app/features/coaching-portal/coaching-history-export';

/** Expenses and net income of the signed-in teacher or of the manager's institution. */
@Component({
  selector: 'app-coaching-expenses', standalone: true, imports: [CommonModule, FormsModule],
  templateUrl: './coaching-expenses.component.html', changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['../../../../../../src/app/features/coaching-portal/pages/coaching-finance.component.scss', './coaching-expenses.component.scss']
})
export class CoachingExpensesComponent implements OnInit, OnDestroy {
  private readonly api = inject(CoachingExpenseService);
  private readonly toaster = coachingToaster();
  readonly categories = EXPENSE_CATEGORIES;
  readonly categoryName = expenseCategoryName;
  readonly currency = (value: number) => trMoney(value);
  readonly monthName = monthName;
  readonly monthChoices = Array.from({ length: 12 }, (_, index) => index + 1);

  readonly net = signal<CoachingNetIncome | null>(null);
  readonly netLoading = signal(false);
  readonly netFailed = signal(false);
  readonly netMax = computed(() => Math.max(0, ...(this.net()?.months ?? []).flatMap(month => [month.collected, month.spent])));
  readonly list = signal<CoachingExpenseList | null>(null);
  /** What the list on screen was read with; the fields may have been edited since. */
  private shown = { from: '', to: '', category: '' as CoachingExpenseCategory | '' };
  readonly listLoading = signal(false);
  readonly listError = signal<string | null>(null);
  readonly exporting = signal(false);
  readonly notice = signal<string | null>(null);
  readonly error = signal<string | null>(null);
  readonly pending = signal(false);
  readonly form = signal<'create' | 'cancel' | null>(null);
  readonly cancelling = signal<CoachingExpense | null>(null);
  /** An unanswered save is sent again exactly as it was, so it is not entered twice. */
  readonly retry = signal<CoachingExpenseInput | null>(null);
  private netRead?: Subscription;
  private listRead?: Subscription;
  private write?: Subscription;
  private destroyed = false;

  fromDate = `${this.today().slice(0, 7)}-01`;
  toDate = this.today();
  filter: CoachingExpenseCategory | '' = '';
  category: CoachingExpenseCategory | '' = '';
  description = '';
  amount: number | null = null;
  spentOn = this.today();
  months = 1;
  reason = '';
  andLater = false;

  constructor() { coachingFeedback(this.notice, this.error); }
  ngOnInit(): void { this.loadNet(); this.loadList(); }
  ngOnDestroy(): void { this.destroyed = true; this.netRead?.unsubscribe(); this.listRead?.unsubscribe(); this.write?.unsubscribe(); }

  async canLeavePage(): Promise<boolean> {
    if (this.pending()) { this.error.set('Kayıt sürüyor. Tamamlanmasını bekleyin.'); return false; }
    return !this.form() || await this.toaster.confirm('Kaydedilmemiş gider işleminden ayrılmak istiyor musunuz?');
  }

  loadNet(): void {
    this.netRead?.unsubscribe(); this.netLoading.set(true); this.netFailed.set(false);
    this.netRead = this.api.net().pipe(finalize(() => this.netLoading.set(false)))
      .subscribe({ next: value => this.net.set(value), error: () => { this.net.set(null); this.netFailed.set(true); } });
  }
  loadList(page = 1): void {
    const from = page === 1 ? this.fromDate : this.shown.from, to = page === 1 ? this.toDate : this.shown.to, category = page === 1 ? this.filter : this.shown.category;
    const days = (Date.parse(to) - Date.parse(from)) / 86_400_000;
    if (!(days >= 0 && days <= 366)) { this.listError.set('Başlangıç bitişten önce olmalı ve aralık bir yılı geçmemelidir.'); return; }
    this.listRead?.unsubscribe(); this.listLoading.set(true); this.listError.set(null);
    this.listRead = this.api.list(from, to, category, page).pipe(finalize(() => this.listLoading.set(false))).subscribe({
      next: value => { this.shown = { from, to, category }; this.list.set(value); },
      error: error => { this.list.set(null); this.listError.set(this.message(error, 'Giderler yüklenemedi. Yeniden deneyin.')); }
    });
  }
  /** Everything dated after today; a record can be at most one year ahead. */
  showPlanned(): void { this.fromDate = this.shift(1); this.toDate = this.shift(366); this.filter = ''; this.loadList(); }

  async openCreate(): Promise<void> {
    if (this.pending() || !await this.canLeavePage()) return;
    this.closeForm(); this.notice.set(null); this.form.set('create');
  }
  async openCancel(expense: CoachingExpense): Promise<void> {
    if (this.pending() || expense.isCancelled || !await this.canLeavePage()) return;
    this.closeForm(); this.notice.set(null); this.cancelling.set(expense); this.form.set('cancel');
  }
  async leaveForm(): Promise<void> { if (await this.canLeavePage()) this.closeForm(); }
  private closeForm(): void {
    this.form.set(null); this.cancelling.set(null); this.retry.set(null); this.error.set(null);
    this.category = ''; this.description = ''; this.amount = null; this.spentOn = this.today(); this.months = 1; this.reason = ''; this.andLater = false;
  }
  /** The date of the last monthly record, as the server counts it: a short month takes its last day. */
  lastDate(): string {
    const [year, month, day] = this.spentOn.split('-').map(Number), target = month - 1 + Number(this.months) - 1;
    return new Date(Date.UTC(year, target, Math.min(day, new Date(Date.UTC(year, target + 1, 0)).getUTCDate()))).toISOString().slice(0, 10);
  }

  save(): void {
    if (this.pending() || this.form() !== 'create') return;
    const input = this.retry() ?? this.input(); if (!input) return;
    this.pending.set(true); this.error.set(null); this.retry.set(input);
    this.write = this.api.create(input).pipe(finalize(() => this.pending.set(false))).subscribe({
      next: () => {
        this.closeForm();
        this.notice.set(input.months > 1 ? `${input.months} aylık gider kaydedildi.` : 'Gider kaydedildi.');
        if (input.spentOn < this.fromDate || input.spentOn > this.toDate) { this.fromDate = `${input.spentOn.slice(0, 7)}-01`; this.toDate = this.monthEnd(input.spentOn); }
        if (this.filter && this.filter !== input.category) this.filter = '';
        this.loadNet(); this.loadList();
      },
      error: error => {
        if (!this.unanswered(error)) this.retry.set(null);
        this.error.set(this.message(error, 'Gider kaydedilemedi. Aynı işlemi yeniden deneyin; iki kez kaydedilmez.'));
      }
    });
  }
  confirmCancel(): void {
    const expense = this.cancelling(), reason = this.reason.trim();
    if (this.pending() || !expense) return;
    if (!reason) { this.error.set('İptal gerekçesini yazın.'); return; }
    this.pending.set(true); this.error.set(null);
    this.write = this.api.cancel(expense.id, { expectedVersion: expense.version, reason, andLater: this.andLater }).pipe(finalize(() => this.pending.set(false))).subscribe({
      next: count => { this.closeForm(); this.notice.set(count > 1 ? `${count} aylık gider iptal edildi.` : 'Gider iptal edildi.'); this.loadNet(); this.loadList(this.list()?.pageNumber); },
      error: error => {
        // Someone else, or an earlier unanswered attempt, changed it: the list shows what it is now.
        if (error instanceof HttpErrorResponse && error.status === 409) { this.closeForm(); this.loadNet(); this.loadList(this.list()?.pageNumber); }
        this.error.set(this.message(error, 'Gider iptal edilemedi. Yeniden deneyin.'));
      }
    });
  }

  exportNet(): void { const report = this.net(); if (report) saveXlsx(netRows(report), `net-kazanc-${this.today()}`, 'Net kazanç'); }
  /** Every record of the range, not only the page on screen; the file is given only when it is complete. */
  async exportExpenses(): Promise<void> {
    if (this.exporting() || !this.list()?.totalCount) return;
    const { from, to, category } = this.shown; this.exporting.set(true); this.listError.set(null);
    try {
      const rows = expenseRows(await collectCoachingReportPages((page, size) => this.api.list(from, to, category, page, size), item => item.id));
      if (!this.destroyed) saveXlsx(rows, `giderler-${from}-${to}`, 'Giderler');
    } catch { this.listError.set('Excel dosyası hazırlanamadı. Yeniden deneyin.'); }
    finally { this.exporting.set(false); }
  }

  share(value: number): number { return this.netMax() > 0 ? Math.max(0, value) / this.netMax() * 100 : 0; }
  planned(expense: CoachingExpense): boolean { return !expense.isCancelled && expense.spentOn > this.today(); }

  private input(): CoachingExpenseInput | null {
    const description = this.description.trim(), months = Number(this.months), amount = this.amount;
    if (!this.category) return this.invalid('Gider türünü seçin.');
    if (this.category === 'Other' && !description) return this.invalid('Diğer türündeki gider için açıklama yazın.');
    if (typeof amount !== 'number' || !(amount > 0) || amount > 999_999_999.99 || Number(amount.toFixed(2)) !== amount) return this.invalid('Tutar sıfırdan büyük olmalı ve en çok iki ondalık içermelidir.');
    if (!/^\d{4}-\d{2}-\d{2}$/.test(this.spentOn) || this.spentOn < this.yearsFromToday(-5)) return this.invalid('Son beş yıl içinden geçerli bir tarih seçin.');
    if (this.lastDate() > this.yearsFromToday(1)) return this.invalid('Son kayıt bugünden en çok bir yıl sonra olabilir. Tarihi veya ay sayısını azaltın.');
    return { requestId: crypto.randomUUID(), category: this.category, description: description || null, amount, spentOn: this.spentOn, months };
  }
  private invalid(message: string): null { this.error.set(message); return null; }
  private unanswered(error: unknown): boolean { return !(error instanceof HttpErrorResponse) || error.status === 0 || error.status >= 500; }
  private message(error: unknown, fallback: string): string {
    if (this.unanswered(error)) return fallback;
    const { status, error: body } = error as HttpErrorResponse;
    return status === 403 ? 'Gider kayıtları için yetkiniz yok.' : status === 429 ? 'Çok sık işlem yapıldı. Biraz bekleyip yeniden deneyin.'
      : typeof body?.message === 'string' ? body.message : fallback;
  }
  today(): string { return new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Istanbul', year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date()); }
  private shift(days: number): string { return new Date(Date.parse(this.today()) + days * 86_400_000).toISOString().slice(0, 10); }
  private monthEnd(day: string): string { return new Date(Date.UTC(Number(day.slice(0, 4)), Number(day.slice(5, 7)), 0)).toISOString().slice(0, 10); }
  private yearsFromToday(years: number): string {
    const [year, month, day] = this.today().split('-').map(Number);
    return new Date(Date.UTC(year + years, month - 1, Math.min(day, new Date(Date.UTC(year + years, month, 0)).getUTCDate()))).toISOString().slice(0, 10);
  }
}
