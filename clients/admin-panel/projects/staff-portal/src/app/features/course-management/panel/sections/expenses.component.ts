import { Component, effect, inject, signal, untracked, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CourseExpense, CourseManagementService, EXPENSE_CATEGORIES, courseReportPeriod, expenseCategoryLabel, expenseNote } from '../../course-management.service';
import { CoursePanelState, formatDate, formatMoney, problemText } from '../panel-state';

interface ExpenseForm { id: string; isNew: boolean; isPay: boolean; category: string; amount: number; day: string; description: string; monthly: boolean; months: number; }

/** Giderler (23.12.2026): what the owner spends, once or every month. Net income is in Raporlar. Owner only. */
@Component({
  selector: 'course-expenses-section',
  standalone: true,
  imports: [FormsModule],
  styleUrl: '../panel.scss',
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <header class="page-head">
      <div><h1>Giderler</h1><p>Kira, maaş, malzeme gibi harcamalar. Net kazancı Raporlar'dan indirebilirsiniz.</p></div>
      @if (!state.readOnly()) { <div class="actions"><button type="button" class="btn" (click)="openNew()">Gider ekle</button></div> }
    </header>
    @if (notice()) { <p class="notice" role="status">{{ notice() }}</p> }
    @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
    <section class="card">
      <form class="filters" (ngSubmit)="load(0)" role="search">
        <label class="field">Başlangıç<input name="from" type="date" [(ngModel)]="filter.from" (ngModelChange)="load(0)"></label>
        <label class="field">Bitiş<input name="to" type="date" [(ngModel)]="filter.to" (ngModelChange)="load(0)"></label>
        <label class="field">Kategori<select name="category" [(ngModel)]="filter.category" (ngModelChange)="load(0)"><option value="">Tümü</option>
          @for (item of categories; track item.key) { <option [value]="item.key">{{ item.label }}</option> }</select></label>
      </form>
      @if (page(); as list) {
        @if (list.items.length) {
          <div class="table-wrap"><table>
            <thead><tr><th scope="col">Tarih</th><th scope="col">Kategori</th><th scope="col">Açıklama</th><th scope="col" class="right">Tutar</th>
              @if (!state.readOnly()) { <th scope="col"><span class="sr-only">İşlem</span></th> }</tr></thead>
            <tbody>
              @for (row of list.items; track row.id) {
                <tr>
                  <td class="num">{{ day(row.spentOn) }}</td>
                  <th scope="row">{{ label(row.category) }}</th>
                  <td>@if (row.isMonthly) { <span class="badge">Her ay</span> } {{ note(row) ?? '' }}</td>
                  <td class="right num">{{ money(row.amount) }}</td>
                  @if (!state.readOnly()) {
                    <td class="right"><button type="button" class="btn-quiet" (click)="openEdit(row)">Düzenle</button>
                      <button type="button" class="btn-quiet" (click)="openCancel(row)">Sil</button></td>
                  }
                </tr>
              }
            </tbody>
          </table></div>
          <nav class="pager" aria-label="Gider sayfaları">
            <span class="num">{{ list.skip + 1 }}–{{ list.skip + list.items.length }} / {{ list.total }}, toplam {{ money(list.sum) }}</span>
            <div class="actions">
              <button type="button" class="btn-secondary btn-small" (click)="load(list.skip - list.take)" [disabled]="list.skip === 0">Önceki</button>
              <button type="button" class="btn-secondary btn-small" (click)="load(list.skip + list.take)" [disabled]="list.skip + list.take >= list.total">Sonraki</button>
            </div>
          </nav>
        } @else { <p class="empty">Bu tarihlerde gider kaydı yok.</p> }
      }
    </section>

    @if (form(); as item) {
      <div class="dialog-backdrop" (click)="form.set(null)">
        <section class="dialog" role="dialog" aria-modal="true" aria-labelledby="expense-title" (click)="$event.stopPropagation()" (keydown.escape)="form.set(null)">
          <h2 id="expense-title">{{ item.isNew ? 'Gider ekle' : 'Gideri düzenle' }}</h2>
          @if (dialogError()) { <p class="alert" role="alert">{{ dialogError() }}</p> }
          <div class="form-grid">
            <label class="field">Kategori<select [(ngModel)]="item.category" [disabled]="item.isPay">
              @for (option of categories; track option.key) { <option [value]="option.key">{{ option.label }}</option> }</select></label>
            <label class="field">Tutar (TL)<input type="number" min="0.01" step="0.01" [(ngModel)]="item.amount"></label>
            <label class="field">Tarih<input type="date" [(ngModel)]="item.day"></label>
            @if (item.isNew) {
              <label class="field">Tekrar<select [(ngModel)]="item.monthly"><option [ngValue]="false">Bir kez</option><option [ngValue]="true">Her ay</option></select></label>
              @if (item.monthly) { <label class="field">Kaç ay<input type="number" min="2" max="24" step="1" [(ngModel)]="item.months"></label> }
            }
          </div>
          <label class="field">Açıklama<input [(ngModel)]="item.description" maxlength="200" placeholder="İsteğe bağlı"></label>
          @if (item.isNew && item.monthly) { <p class="muted" style="margin: 0">Seçtiğiniz tarihten başlayarak her ay için ayrı bir kayıt açılır; tutar değişirse o ayı düzenleyebilirsiniz.</p> }
          <div class="dialog-actions">
            <button type="button" class="btn-secondary" (click)="form.set(null)">Vazgeç</button>
            <button type="button" class="btn" (click)="save(item)" [disabled]="busy() || !valid(item)">Gideri kaydet</button>
          </div>
        </section>
      </div>
    }

    @if (cancelling(); as row) {
      <div class="dialog-backdrop" (click)="cancelling.set(null)">
        <section class="dialog" role="dialog" aria-modal="true" aria-labelledby="cancel-title" (click)="$event.stopPropagation()" (keydown.escape)="cancelling.set(null)" style="max-width: 480px">
          <h2 id="cancel-title">Gider silinsin mi?</h2>
          @if (dialogError()) { <p class="alert" role="alert">{{ dialogError() }}</p> }
          <p style="margin: 0">{{ label(row.category) }}, {{ day(row.spentOn) }}, {{ money(row.amount) }}. Listeden ve raporlardan çıkar.</p>
          @if (row.isMonthly) {
            <label class="field">Hangi aylar<select [(ngModel)]="withFollowing"><option [ngValue]="false">Yalnızca bu ay</option><option [ngValue]="true">Bu ay ve sonraki aylar</option></select></label>
          }
          <div class="dialog-actions">
            <button type="button" class="btn-secondary" (click)="cancelling.set(null)">Vazgeç</button>
            <button type="button" class="btn" (click)="cancel(row)" [disabled]="busy()">Gideri sil</button>
          </div>
        </section>
      </div>
    }
  `
})
export class ExpensesSectionComponent {
  readonly state = inject(CoursePanelState);
  private readonly service = inject(CourseManagementService);
  readonly categories = EXPENSE_CATEGORIES;
  readonly label = expenseCategoryLabel;
  readonly note = expenseNote;
  readonly money = formatMoney;
  readonly page = signal<{ total: number; sum: number; skip: number; take: number; items: CourseExpense[] } | null>(null);
  readonly form = signal<ExpenseForm | null>(null);
  readonly cancelling = signal<CourseExpense | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly dialogError = signal('');
  readonly notice = signal('');
  withFollowing = false;
  /** The whole current month, so the total does not count the coming months of a monthly expense. */
  filter = { from: courseReportPeriod('thisMonth').from, to: this.monthEnd(), category: '' };

  constructor() { effect(() => { this.state.id(); this.state.version(); untracked(() => void this.load(0)); }); }

  private monthEnd(): string {
    const [year, month] = courseReportPeriod('thisMonth').from.split('-').map(Number);
    return new Date(Date.UTC(year, month, 0)).toISOString().slice(0, 10);
  }
  day(value: string): string { return formatDate(`${value}T12:00:00+03:00`); }
  valid(item: ExpenseForm): boolean {
    return item.amount > 0 && !!item.day && (!item.monthly || (Number.isInteger(item.months) && item.months >= 2 && item.months <= 24));
  }

  async load(skip: number): Promise<void> {
    const id = this.state.id();
    if (!id) return;
    try { this.page.set(await this.service.getExpenses(id, { ...this.filter, skip: Math.max(0, skip), take: 25 })); this.error.set(''); }
    catch (error) { this.error.set(problemText(error, 'Giderler yüklenemedi.')); }
  }

  openNew(): void {
    this.dialogError.set('');
    // The id is made once for the dialog, so pressing save again after a lost answer does not record the expense twice.
    this.form.set({ id: crypto.randomUUID(), isNew: true, isPay: false, category: 'Rent', amount: 0, day: courseReportPeriod('thisMonth').to, description: '', monthly: false, months: 12 });
  }
  openEdit(row: CourseExpense): void {
    this.dialogError.set('');
    this.form.set({ id: row.id, isNew: false, isPay: !!row.teacherName, category: row.category, amount: row.amount, day: row.spentOn, description: row.description ?? '', monthly: false, months: 1 });
  }
  openCancel(row: CourseExpense): void { this.dialogError.set(''); this.withFollowing = false; this.cancelling.set(row); }

  async save(item: ExpenseForm): Promise<void> {
    const body = { category: EXPENSE_CATEGORIES.find(option => option.key === item.category)!.value, amount: item.amount, spentOn: item.day, description: item.description.trim() || null };
    const months = item.monthly ? item.months : 1;
    await this.run(async () => {
      if (item.isNew) await this.service.createExpense(this.state.id(), { id: item.id, ...body, months });
      else await this.service.updateExpense(this.state.id(), item.id, body);
      this.form.set(null);
      this.notice.set(!item.isNew ? 'Gider güncellendi.' : months > 1 ? `Gider ${months} ay için kaydedildi.` : 'Gider kaydedildi.');
    });
  }
  async cancel(row: CourseExpense): Promise<void> {
    await this.run(async () => {
      const { cancelled } = await this.service.cancelExpense(this.state.id(), row.id, row.isMonthly && this.withFollowing);
      this.cancelling.set(null);
      this.notice.set(cancelled > 1 ? `${cancelled} aylık gider silindi.` : 'Gider silindi.');
    });
  }
  private async run(action: () => Promise<void>): Promise<void> {
    this.busy.set(true); this.dialogError.set('');
    try { await action(); await this.load(this.page()?.skip ?? 0); }
    catch (error) { this.dialogError.set(problemText(error, 'Gider kaydedilemedi.')); }
    finally { this.busy.set(false); }
  }
}
