import { CoachingFee, CoachingFeePayment, CoachingFinanceCoachRow } from '../../core/services/coaching-finance.service';
import { Rows } from '../../shared/spreadsheet';

const UNNAMED = 'Adı okunamadı';
const month = new Intl.DateTimeFormat('tr-TR', { month: 'long', year: 'numeric', timeZone: 'UTC' });

/** "Aralık 2026" */
export function monthName(year: number, monthNumber: number): string { return month.format(new Date(Date.UTC(year, monthNumber - 1, 1))); }

/** Whole kuruş, so Excel reads a number cell and sums it exactly. */
function money(value: number): string { return value.toFixed(2); }
function day(value: string): string { return value.slice(0, 10).split('-').reverse().join('.'); }

/** One row per receipt; corrections are negative, so the column adds up to the net receipts. */
export function cashRows(payments: CoachingFeePayment[]): Rows {
  return [['Tarih', 'Öğrenci', 'Tutar (TL)', 'Yöntem', 'Tür', 'Açıklama'],
    ...payments.map(item => [day(item.receivedOn), item.studentName ?? UNNAMED, money(item.amount),
      item.method === 'Cash' ? 'Nakit' : 'Banka havalesi', item.reversalOfPaymentId ? 'Düzeltme' : 'Tahsilat', item.reference ?? ''])];
}

export function coachRowName(row: CoachingFinanceCoachRow): string {
  return row.kind === 'SeveralCoaches' ? 'Birden fazla öğretmeni olan öğrenciler' : row.kind === 'NoCoach' ? 'Şu an öğretmeni olmayan öğrenciler' : row.coachName ?? UNNAMED;
}

export function coachRows(rows: CoachingFinanceCoachRow[]): Rows {
  return [['Öğretmen', 'Ücretli öğrenci', 'Alınan (TL)', 'Kalan borç (TL)', 'Vadesi geçen (TL)'],
    ...rows.map(row => [coachRowName(row), String(row.studentCount), money(row.collected), money(row.balance), money(row.overdueAmount)])];
}

/** One row per unpaid installment, the earliest due date first. */
export function receivableRows(fees: CoachingFee[]): Rows {
  return [['Vade', 'Öğrenci', 'Ücret', 'Taksit', 'Taksit tutarı (TL)', 'Kalan (TL)', 'Durum'],
    ...fees.flatMap(fee => fee.installments.filter(part => part.balance > 0).map(part => ({ fee, part })))
      .sort((a, b) => a.part.dueOn.localeCompare(b.part.dueOn))
      .map(({ fee, part }) => [day(part.dueOn), fee.studentName ?? UNNAMED, fee.title, String(part.sequence), money(part.amount), money(part.balance),
        part.isOverdue ? 'Vadesi geçti' : 'Bekliyor'])];
}
