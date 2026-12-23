import { CoachingExpense, CoachingExpenseCategory, CoachingNetIncome } from './coaching-expense.service';
import { Rows } from '../../../../../../src/app/shared/spreadsheet';
import { monthName } from '../../../../../../src/app/features/coaching-portal/coaching-finance-export';

export const EXPENSE_CATEGORIES: readonly { value: CoachingExpenseCategory; label: string }[] = [
  { value: 'Rent', label: 'Kira' }, { value: 'Bills', label: 'Faturalar' }, { value: 'Materials', label: 'Kaynak ve kırtasiye' },
  { value: 'Transport', label: 'Ulaşım' }, { value: 'Staff', label: 'Personel ödemesi' }, { value: 'TaxAndAccounting', label: 'Vergi ve muhasebe' },
  { value: 'Advertising', label: 'Reklam' }, { value: 'Software', label: 'Yazılım ve abonelik' }, { value: 'Other', label: 'Diğer' }];
export function expenseCategoryName(value: CoachingExpenseCategory): string { return EXPENSE_CATEGORIES.find(item => item.value === value)?.label ?? 'Diğer'; }

/** Cancelled records keep their row with an amount of zero, so the column adds up to the total on screen. */
export function expenseRows(expenses: CoachingExpense[]): Rows {
  return [['Tarih', 'Tür', 'Açıklama', 'Tutar (TL)', 'Durum', 'İptal edilen tutar (TL)', 'İptal gerekçesi'],
    ...expenses.map(item => [item.spentOn.slice(0, 10).split('-').reverse().join('.'), expenseCategoryName(item.category), item.description ?? '',
      (item.isCancelled ? 0 : item.amount).toFixed(2), item.isCancelled ? 'İptal edildi' : 'Geçerli', item.isCancelled ? item.amount.toFixed(2) : '', item.cancellationReason ?? ''])];
}
export function netRows(report: CoachingNetIncome): Rows {
  return [['Ay', 'Alınan (TL)', 'Gider (TL)', 'Net kazanç (TL)'],
    ...report.months.map(item => [monthName(item.year, item.month), item.collected.toFixed(2), item.spent.toFixed(2), item.net.toFixed(2)])];
}
