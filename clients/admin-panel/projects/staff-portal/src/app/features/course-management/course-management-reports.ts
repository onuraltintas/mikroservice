import type {
  CourseAssignment, CourseCollectionTotal, CourseCollectionsReport, CourseExpense, CourseProfitReport, CourseReceivable, TeacherPayLine, TeacherPayMonth, CourseFinanceSummary, CourseFinanceWorkspaceReport, CourseLesson,
  CourseReportCell, CourseReportTable, CourseStudent, CourseStudentAccount
} from './course-management.service';
import type { PanelPdfDocument } from './panel/panel-api.service';

const PAYMENT_METHODS: Record<string, string> = { Cash: 'Nakit', BankTransfer: 'Havale / EFT' };
const FEE_MODEL_LABELS: Record<string, string> = {
  Term: 'Dönemlik, taksitli',
  MonthlyFixed: 'Aylık sabit',
  PerLesson: 'Ders ya da saat başı',
  LessonPackage: 'Ders paketi',
  OneTime: 'Tek seferlik'
};
const PACKAGE_MOVEMENT_LABELS: Record<string, string> = {
  Granted: 'Paket tanımlandı',
  LessonConsumed: 'Ders kullanıldı',
  LessonRestored: 'Ders hakkı iade edildi'
};
const FINANCE_SUMMARY_HEADERS = ['Kalem', 'Dönem', 'Tutar (TL)'];

function financeSummaryRows(summary: CourseFinanceSummary): CourseReportCell[][] {
  return [
    ['Toplam borç', 'Bugüne kadar', money(summary.totalCharges)],
    ['Toplam tahsilat', 'Bugüne kadar', money(summary.totalPayments)],
    ['Bakiye', 'Bugün', money(summary.balance)],
    ['Geciken tutar', 'Bugün', money(summary.overdueAmount)],
    ['Önümüzdeki 30 gün', 'Bugün', money(summary.dueInNext30Days)],
    ...summary.collectionsByMethod.map(item => [`Tahsilat: ${PAYMENT_METHODS[item.method] ?? item.method}`,
      `${trDate(summary.from)}–${trDate(summary.to)}`, money(item.amount)])
  ];
}

export function buildCourseFinanceSummaryCsv(summary: CourseFinanceSummary): string {
  const rows: CourseReportCell[][] = [FINANCE_SUMMARY_HEADERS, ...financeSummaryRows(summary)];
  return `\uFEFF${rows.map(row => row.map(quoteCourseCsvCell).join(CSV_SEPARATOR)).join('\r\n')}\r\n`;
}

export function buildCourseStudentAccountCsv(workspaceName: string, studentName: string, account: CourseStudentAccount): string {
  const quote = (value: string) => {
    const safeValue = /^[\s]*[=+\-@]/.test(value) && !/^-?\d+(?:\.\d+)?$/.test(value) ? `'${value}` : value;
    return `"${safeValue.replaceAll('"', '""')}"`;
  };
  const money = (value: number) => value.toFixed(2);
  const rows: string[][] = [[
    'record_type', 'workspace', 'student', 'record_id', 'related_id', 'date', 'due_on', 'description',
    'amount_try', 'remaining_try', 'quantity', 'granted_quantity', 'expires_at', 'method'
  ]];
  const addRow = (values: (string | number | null)[]) => rows.push(values.map(value => value === null ? '' : String(value)));

  addRow(['summary', workspaceName, studentName, '', '', '', '', 'balance', money(account.balance), '', '', '', '', '']);
  addRow(['summary', workspaceName, studentName, '', '', '', '', 'total_charges', money(account.totalCharges), '', '', '', '', '']);
  addRow(['summary', workspaceName, studentName, '', '', '', '', 'total_payments', money(account.totalPayments), '', '', '', '', '']);
  addRow(['summary', workspaceName, studentName, '', '', '', '', 'unallocated_payment_amount', money(account.unallocatedPaymentAmount), '', '', '', '', '']);
  account.agreements.forEach(item => addRow(['agreement', '', '', item.id, item.courseId, item.createdAt, '', item.model,
    money(item.amount), '', item.packageSessions, '', item.packageExpiresAt, '']));
  account.installments.forEach(item => addRow(['installment', '', '', item.id, item.feeAgreementId, item.createdAt,
    item.dueOn, item.label, money(item.amount), money(item.remainingAmount), '', '', '', '']));
  account.payments.forEach(item => addRow(['payment', '', '', item.id, item.reversalOfPaymentId, item.receivedAt,
    '', item.reversalOfPaymentId ? 'payment_reversal' : 'payment', money(item.amount), '', '', '', '', item.method]));
  account.packageBalances.forEach(item => addRow(['package_balance', '', '', item.agreementId, '', '', '', 'remaining_entitlement',
    '', '', item.remainingSessions, item.grantedSessions, item.expiresAt, '']));
  account.packageMovements.forEach(item => addRow(['package_movement', '', '', item.id,
    item.lessonSessionId ?? item.feeAgreementId, item.occurredAt, '', item.type, '', '', item.quantity, '', '', '']));

  return `\uFEFF${rows.map(row => row.map(quote).join(',')).join('\r\n')}\r\n`;
}

export function buildCourseStudentAccountPrintHtml(workspaceName: string, studentName: string, account: CourseStudentAccount): string {
  const escapeHtml = (value: string) => value.replaceAll('&', '&amp;').replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;').replaceAll('"', '&quot;').replaceAll("'", '&#39;');
  const money = (value: number) => `${new Intl.NumberFormat('tr-TR', { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(value)} ₺`;
  const table = (headers: string[], rows: string[][]) => `<table><thead><tr>${headers.map(item => `<th>${escapeHtml(item)}</th>`).join('')}</tr></thead>`
    + `<tbody>${rows.length ? rows.map(row => `<tr>${row.map(item => `<td>${escapeHtml(item)}</td>`).join('')}</tr>`).join('')
      : `<tr><td colspan="${headers.length}">Kayıt yok</td></tr>`}</tbody></table>`;
  const agreements = account.agreements.map(item => [item.model, money(item.amount), item.isActive ? 'Etkin' : 'Kapalı',
    item.createdAt, item.closedAt ?? '', item.packageSessions?.toString() ?? '', item.packageExpiresAt ?? '']);
  const installments = account.installments.map(item => [item.label, item.dueOn, money(item.amount), money(item.remainingAmount), item.createdAt]);
  const payments = account.payments.map(item => [item.reversalOfPaymentId ? 'İade / ters kayıt' : 'Tahsilat', item.method,
    money(item.amount), money(item.allocatedAmount), item.receivedAt]);
  const packageBalances = account.packageBalances.map(item => [item.remainingSessions.toString(), item.grantedSessions.toString(), item.expiresAt ?? '']);
  const packageMovements = account.packageMovements.map(item => [item.type, item.quantity.toString(), item.occurredAt]);

  return `<!doctype html><html lang="tr"><head><meta charset="utf-8"><title>Öğrenci ekstresi</title>
    <style>body{font:14px Arial,sans-serif;color:#18212f;margin:32px}h1,h2{margin:0 0 12px}section{margin:24px 0}table{border-collapse:collapse;width:100%;margin-top:8px}th,td{border:1px solid #cbd2dc;padding:7px;text-align:left}th{background:#eef2f7}.summary{display:flex;gap:24px;flex-wrap:wrap}.summary p{margin:4px 0}@media print{body{margin:12mm}section{break-inside:avoid}button{display:none}}</style>
    </head><body><h1>Öğrenci ekstresi</h1><p><strong>Kurum:</strong> ${escapeHtml(workspaceName)}</p>
    <p><strong>Öğrenci:</strong> ${escapeHtml(studentName)}</p><section class="summary"><p><strong>Net bakiye:</strong> ${money(account.balance)}</p>
    <p><strong>Toplam borç:</strong> ${money(account.totalCharges)}</p><p><strong>Net tahsilat:</strong> ${money(account.totalPayments)}</p>
    <p><strong>Dağıtılmamış tahsilat:</strong> ${money(account.unallocatedPaymentAmount)}</p></section>
    <section><h2>Ücret anlaşmaları</h2>${table(['Model', 'Tutar', 'Durum', 'Oluşturulma', 'Kapanış', 'Paket dersi', 'Paket son kullanım'], agreements)}</section>
    <section><h2>Borç ve taksit hareketleri</h2>${table(['Açıklama', 'Vade', 'Tutar', 'Kalan', 'Oluşturulma'], installments)}</section>
    <section><h2>Tahsilat hareketleri</h2>${table(['İşlem', 'Yöntem', 'Tutar', 'Dağıtılan', 'Tarih'], payments)}</section>
    <section><h2>Kalan paket hakları</h2>${table(['Kalan', 'Verilen', 'Son kullanım'], packageBalances)}</section>
    <section><h2>Paket hakkı hareketleri</h2>${table(['İşlem', 'Hak değişimi', 'Tarih'], packageMovements)}</section></body></html>`;
}

/**
 * CSV for Excel in Turkish: semicolon between columns, decimal comma, a header row in Turkish and nothing else
 * (20.11.2026 live test: English column names, ids and "metadata" rows made the files hard to read).
 */
const CSV_SEPARATOR = ';';
const trNumber = new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 2, useGrouping: false });
const trMoney = new Intl.NumberFormat('tr-TR', { minimumFractionDigits: 2, maximumFractionDigits: 2, useGrouping: false });

function quoteCourseCsvCell(value: CourseReportCell): string {
  const raw = value === null ? '' : typeof value === 'number' ? trNumber.format(value) : String(value);
  const safe = typeof value === 'string' && /^[\s]*[=+\-@]/.test(raw) && !/^-?\d+(?:[.,]\d+)?$/.test(raw)
    ? `'${raw}` : raw;
  return `"${safe.replaceAll('"', '""')}"`;
}

/** The report as a table: the column names in the first line, one line for each record. */
export function buildCourseReportCsv(_workspaceName: string, report: CourseReportTable): string {
  const rows: CourseReportCell[][] = [report.headers, ...report.rows];
  return `\uFEFF${rows.map(row => row.map(quoteCourseCsvCell).join(CSV_SEPARATOR)).join('\r\n')}\r\n`;
}

/** Folds Turkish letters and non-alphanumeric characters into a clean ASCII file-name slug. */
export function foldTurkishFileName(text: string): string {
  return text.toLocaleLowerCase('tr-TR').replace(/[çğıöşü]/g, letter => ({ ç: 'c', ğ: 'g', ı: 'i', ö: 'o', ş: 's', ü: 'u' })[letter] ?? letter)
    .replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');
}

/** A file name such as "ogrenci-listesi-2026-11-20" (no ids; Turkish letters folded). */
export function courseReportFileName(title: string, today = new Date()): string {
  const folded = foldTurkishFileName(title);
  const day = new Date(today.getTime() + 3 * 3_600_000).toISOString().slice(0, 10);
  return `${folded}-${day}`;
}

const trPdfNumber = new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 2 });
const trPdfMoney = new Intl.NumberFormat('tr-TR', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const pdfMoney = (value: number) => `${trPdfMoney.format(value)} TL`;

export function courseReportPdf(report: CourseReportTable): PanelPdfDocument {
  return {
    title: report.title,
    scope: report.scope,
    sections: [{
      headers: [...report.headers],
      rows: report.rows.map(row => row.map(cell => cell === null ? '' : typeof cell === 'number' ? trPdfNumber.format(cell) : String(cell)))
    }]
  };
}

export function courseFinanceSummaryPdf(summary: CourseFinanceSummary): PanelPdfDocument {
  return {
    title: 'Tahsilat özeti',
    sections: [{
      headers: [...FINANCE_SUMMARY_HEADERS],
      rows: financeSummaryRows(summary).map(row => row.map(cell => cell === null ? '' : String(cell)))
    }]
  };
}

export function courseStudentStatementPdf(studentName: string, account: CourseStudentAccount): PanelPdfDocument {
  const agreements = account.agreements.map(item => [
    FEE_MODEL_LABELS[item.model] ?? item.model,
    pdfMoney(item.amount),
    item.isActive ? 'Etkin' : 'Kapalı',
    trDate(item.createdAt) ?? '',
    trDate(item.closedAt) ?? '',
    item.packageSessions?.toString() ?? '',
    trDate(item.packageExpiresAt) ?? ''
  ]);
  const installments = account.installments.map(item => [
    item.label,
    trDate(item.dueOn) ?? '',
    pdfMoney(item.amount),
    pdfMoney(item.remainingAmount),
    trDate(item.createdAt) ?? ''
  ]);
  const payments = account.payments.map(item => [
    item.reversalOfPaymentId ? 'İade / ters kayıt' : 'Tahsilat',
    PAYMENT_METHODS[item.method] ?? item.method,
    pdfMoney(item.amount),
    pdfMoney(item.allocatedAmount),
    trDate(item.receivedAt) ?? ''
  ]);
  const packageBalances = account.packageBalances.map(item => [
    item.remainingSessions.toString(),
    item.grantedSessions.toString(),
    trDate(item.expiresAt) ?? ''
  ]);
  const packageMovements = account.packageMovements.map(item => [
    PACKAGE_MOVEMENT_LABELS[item.type] ?? item.type,
    item.quantity.toString(),
    trDate(item.occurredAt) ?? ''
  ]);

  return {
    title: 'Öğrenci ekstresi',
    scope: `Öğrenci: ${studentName}`,
    sections: [
      {
        summary: [
          { label: 'Net bakiye', value: pdfMoney(account.balance) },
          { label: 'Toplam borç', value: pdfMoney(account.totalCharges) },
          { label: 'Net tahsilat', value: pdfMoney(account.totalPayments) },
          { label: 'Dağıtılmamış tahsilat', value: pdfMoney(account.unallocatedPaymentAmount) }
        ]
      },
      { heading: 'Ücret anlaşmaları', headers: ['Model', 'Tutar', 'Durum', 'Oluşturulma', 'Kapanış', 'Paket dersi', 'Paket son kullanım'], rows: agreements },
      { heading: 'Borç ve taksit hareketleri', headers: ['Açıklama', 'Vade', 'Tutar', 'Kalan', 'Oluşturulma'], rows: installments },
      { heading: 'Tahsilat hareketleri', headers: ['İşlem', 'Yöntem', 'Tutar', 'Dağıtılan', 'Tarih'], rows: payments },
      { heading: 'Kalan paket hakları', headers: ['Kalan', 'Verilen', 'Son kullanım'], rows: packageBalances },
      { heading: 'Paket hakkı hareketleri', headers: ['İşlem', 'Hak değişimi', 'Tarih'], rows: packageMovements }
    ]
  };
}

export function courseStudentStatementRows(studentName: string, account: CourseStudentAccount): (string | number | null)[][] {
  const rows: (string | number | null)[][] = [
    ['Öğrenci ekstresi', studentName],
    [],
    ['Net bakiye (TL)', account.balance],
    ['Toplam borç (TL)', account.totalCharges],
    ['Net tahsilat (TL)', account.totalPayments],
    ['Dağıtılmamış tahsilat (TL)', account.unallocatedPaymentAmount]
  ];
  const sections: { heading: string; headers: string[]; rows: (string | number | null)[][] }[] = [
    {
      heading: 'Ücret anlaşmaları',
      headers: ['Model', 'Tutar (TL)', 'Durum', 'Oluşturulma', 'Kapanış', 'Paket dersi', 'Paket son kullanım'],
      rows: account.agreements.map(item => [
        FEE_MODEL_LABELS[item.model] ?? item.model,
        item.amount,
        item.isActive ? 'Etkin' : 'Kapalı',
        trDate(item.createdAt),
        trDate(item.closedAt),
        item.packageSessions,
        trDate(item.packageExpiresAt)
      ])
    },
    {
      heading: 'Borç ve taksit hareketleri',
      headers: ['Açıklama', 'Vade', 'Tutar (TL)', 'Kalan (TL)', 'Oluşturulma'],
      rows: account.installments.map(item => [
        item.label,
        trDate(item.dueOn),
        item.amount,
        item.remainingAmount,
        trDate(item.createdAt)
      ])
    },
    {
      heading: 'Tahsilat hareketleri',
      headers: ['İşlem', 'Yöntem', 'Tutar (TL)', 'Dağıtılan (TL)', 'Tarih'],
      rows: account.payments.map(item => [
        item.reversalOfPaymentId ? 'İade / ters kayıt' : 'Tahsilat',
        PAYMENT_METHODS[item.method] ?? item.method,
        item.amount,
        item.allocatedAmount,
        trDate(item.receivedAt)
      ])
    },
    {
      heading: 'Kalan paket hakları',
      headers: ['Kalan', 'Verilen', 'Son kullanım'],
      rows: account.packageBalances.map(item => [
        item.remainingSessions,
        item.grantedSessions,
        trDate(item.expiresAt)
      ])
    },
    {
      heading: 'Paket hakkı hareketleri',
      headers: ['İşlem', 'Hak değişimi', 'Tarih'],
      rows: account.packageMovements.map(item => [
        PACKAGE_MOVEMENT_LABELS[item.type] ?? item.type,
        item.quantity,
        trDate(item.occurredAt)
      ])
    }
  ];
  for (const section of sections) {
    rows.push([], [section.heading], section.headers, ...(section.rows.length ? section.rows : [['Kayıt yok']]));
  }
  return rows;
}

const LESSON_STATUS: Record<string, string> = { Scheduled: 'Planlandı', InProgress: 'Sürüyor', Completed: 'Tamamlandı', Cancelled: 'İptal edildi' };
const ATTENDANCE_STATUS: Record<string, string> = { Present: 'Geldi', Absent: 'Gelmedi', Late: 'Geç', Excused: 'İzinli' };
const trDate = (value: string | null) => value ? new Intl.DateTimeFormat('tr-TR', { timeZone: 'Europe/Istanbul', day: '2-digit', month: '2-digit', year: 'numeric' }).format(new Date(value.length === 10 ? `${value}T12:00:00+03:00` : value)) : null;
const trTime = (value: string) => new Intl.DateTimeFormat('tr-TR', { timeZone: 'Europe/Istanbul', hour: '2-digit', minute: '2-digit' }).format(new Date(value));
const money = (value: number | null) => value === null ? null : trMoney.format(value);

export function buildCourseReportPrintHtml(workspaceName: string, report: CourseReportTable): string {
  const escapeHtml = (value: string) => value.replaceAll('&', '&amp;').replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;').replaceAll('"', '&quot;').replaceAll("'", '&#39;');
  const headers = report.headers.map(item => `<th>${escapeHtml(item)}</th>`).join('');
  const rows = report.rows.length
    ? report.rows.map(row => `<tr>${row.map(cell => `<td>${escapeHtml(cell === null ? '' : String(cell))}</td>`).join('')}</tr>`).join('')
    : `<tr><td colspan="${report.headers.length}">Kayıt yok</td></tr>`;
  return `<!doctype html><html lang="tr"><head><meta charset="utf-8"><title>${escapeHtml(report.title)}</title>
    <style>body{font:14px Arial,sans-serif;color:#18212f;margin:32px}table{border-collapse:collapse;width:100%;margin-top:16px}th,td{border:1px solid #cbd2dc;padding:7px;text-align:left}th{background:#eef2f7}@media print{body{margin:12mm}}</style>
    </head><body><h1>${escapeHtml(report.title)}</h1><p><strong>Kurum:</strong> ${escapeHtml(workspaceName)}</p>
    <p>${escapeHtml(report.scope)}</p><table><thead><tr>${headers}</tr></thead><tbody>${rows}</tbody></table></body></html>`;
}

export function buildCourseStudentRosterReport(students: CourseStudent[]): CourseReportTable {
  return {
    title: 'Öğrenci listesi',
    scope: 'Etkin ve arşivdeki öğrenciler. E-posta ve telefon bilgileri dosyaya yazılmaz.',
    headers: ['Öğrenci', 'Durum'],
    rows: [...students].sort((a, b) => a.displayName.localeCompare(b.displayName, 'tr'))
      .map(item => [item.displayName, item.isActive ? 'Etkin' : 'Arşivde'])
  };
}

export function buildCourseLessonAttendanceReport(lessons: CourseLesson[], teacherName: (userId: string) => string = () => ''): CourseReportTable {
  const headers = ['Tarih', 'Saat', 'Kurs', 'Grup', 'Öğretmen', 'Şube', 'Derslik', 'Ders', 'Öğrenci', 'Yoklama'];
  const rows: CourseReportCell[][] = [...lessons].sort((a, b) => a.startsAt.localeCompare(b.startsAt)).flatMap(lesson => {
    const session = [trDate(lesson.startsAt), `${trTime(lesson.startsAt)}–${trTime(lesson.endsAt)}`, lesson.courseName,
      lesson.groupName, teacherName(lesson.teacherUserId) || null, lesson.branchName, lesson.roomName, LESSON_STATUS[lesson.status] ?? lesson.status];
    return lesson.students.length
      ? lesson.students.map(student => [...session, student.displayName,
        student.attendanceStatus ? ATTENDANCE_STATUS[student.attendanceStatus] ?? student.attendanceStatus : 'İşaretlenmedi'])
      : [[...session, null, null]];
  });
  return {
    title: 'Ders ve yoklama',
    scope: 'Son 7 gün ile önümüzdeki 30 gündeki dersler ve her öğrencinin yoklaması.',
    headers,
    rows
  };
}

export function buildCourseAssignmentProgressReport(assignments: CourseAssignment[],
  groupName: (groupId: string) => string = () => '', teacherName: (userId: string) => string = () => ''): CourseReportTable {
  return {
    title: 'Ödev durumu',
    scope: 'Verilen ödevler ve kaç öğrenciye verildiği.',
    headers: ['Ödev', 'Kurs', 'Grup', 'Teslim', 'Öğretmen', 'Öğrenci sayısı', 'Teslim eden', 'Teslim oranı (%)'],
    rows: [...assignments].sort((a, b) => b.dueAt.localeCompare(a.dueAt)).map(item => [item.title, item.courseName,
      item.groupId ? groupName(item.groupId) || null : 'Birebir', trDate(item.dueAt), teacherName(item.teacherUserId) || null,
      item.recipientCount, item.submissionCount,
      item.submissionCount === null || item.recipientCount === 0
        ? null : Math.round(item.submissionCount / item.recipientCount * 10000) / 100])
  };
}

export function buildCourseFinanceWorkspaceReport(report: CourseFinanceWorkspaceReport): CourseReportTable {
  const headers = ['Kayıt', 'Öğrenci', 'Kurs', 'Açıklama', 'Son gün', 'Tutar (TL)', 'Kalan (TL)', 'Verilen ders', 'Kalan ders', 'Son kullanım'];
  const installmentRows = (items: CourseFinanceWorkspaceReport['overdueInstallments'] | CourseFinanceWorkspaceReport['upcomingInstallments'], type: string) =>
    items.map(item => [type, item.studentName, item.courseName, item.label, trDate(item.dueOn), money(item.amount), money(item.remainingAmount), null, null, null]);
  const packageRows = report.packageBalances.map(item => ['Kullanılmamış ders paketi', item.studentName, item.courseName, 'Ders paketi', null,
    money(item.amount), null, item.grantedSessions, item.remainingSessions, trDate(item.expiresAt)]);
  return {
    title: 'Borç ve paket durumu',
    scope: `Geciken taksitler, ${trDate(report.generatedOn)}–${trDate(report.upcomingThrough)} arasında vadesi gelen taksitler ve kalan paket hakları. İletişim bilgisi ve ödeme notları dosyaya yazılmaz.`,
    headers,
    rows: [
      ...installmentRows(report.overdueInstallments, 'Geciken taksit'),
      ...installmentRows(report.upcomingInstallments, 'Yaklaşan taksit'),
      ...packageRows
    ]
  };
}

/** First and last day of a report period; Turkish days (UTC+3). */
export type CoursePeriodId = 'thisMonth' | 'lastMonth' | 'last3Months' | 'thisYear' | 'lastYear';
export function courseReportPeriod(id: CoursePeriodId, now = new Date()): { from: string; to: string } {
  const today = new Date(now.getTime() + 3 * 3_600_000);
  const year = today.getUTCFullYear(), month = today.getUTCMonth();
  const day = (y: number, m: number, d: number) => new Date(Date.UTC(y, m, d)).toISOString().slice(0, 10);
  const end = today.toISOString().slice(0, 10);
  switch (id) {
    case 'lastMonth': return { from: day(year, month - 1, 1), to: day(year, month, 0) };
    case 'last3Months': return { from: day(year, month - 2, 1), to: end };
    case 'thisYear': return { from: day(year, 0, 1), to: end };
    case 'lastYear': return { from: day(year - 1, 0, 1), to: day(year - 1, 11, 31) };
    default: return { from: day(year, month, 1), to: end };
  }
}

export const monthName = (key: string) => new Intl.DateTimeFormat('tr-TR', { timeZone: 'UTC', month: 'long', year: 'numeric' })
  .format(new Date(`${key}-01T00:00:00Z`));

/** The detailed collections report as sections; Excel and PDF hold the same rows. */
function collectionSections(report: CourseCollectionsReport): ReportSection[] {
  const totals = (items: CourseCollectionTotal[], label: (item: CourseCollectionTotal) => string) =>
    items.map(item => [label(item), money(item.collected), money(item.reversed), money(item.net)]);
  const amounts = ['Tahsilat (TL)', 'Geri alınan (TL)', 'Net (TL)'];
  return [
    { heading: 'Aylara göre', headers: ['Ay', ...amounts], rows: totals(report.byMonth, item => monthName(item.key)) },
    { heading: 'Kurslara göre', headers: ['Kurs', ...amounts], rows: totals(report.byCourse, item => item.key ? item.name : 'Taksite bağlanmamış') },
    { heading: 'Yönteme göre', headers: ['Yöntem', ...amounts], rows: totals(report.byMethod, item => PAYMENT_METHODS[item.key] ?? item.key) },
    {
      heading: 'Ödemeler', headers: ['Tarih', 'Öğrenci', 'Kurs', 'İşlem', 'Yöntem', 'Tutar (TL)'],
      rows: report.payments.map(item => [trDate(item.receivedAt), item.studentName, item.courseNames.join(', ') || null,
        item.isReversal ? 'Geri alma' : 'Tahsilat', PAYMENT_METHODS[item.method] ?? item.method, money(item.amount)])
    }
  ];
}
const collectionsScope = (report: CourseCollectionsReport) => `${trDate(report.from)}–${trDate(report.to)}`;

type ReportSection = { heading: string; headers: string[]; rows: CourseReportCell[][] };
const cellText = (cell: CourseReportCell) => cell === null ? '' : String(cell);
function sectionRows(head: CourseReportCell[][], sections: ReportSection[]): string[][] {
  const rows = [...head];
  for (const section of sections) rows.push([], [section.heading], section.headers, ...(section.rows.length ? section.rows : [['Kayıt yok']]));
  return rows.map(row => row.map(cellText));
}

/** `value` is the number the API takes, `key` the name it returns. */
export const EXPENSE_CATEGORIES = [
  { value: 1, key: 'Rent', label: 'Kira' }, { value: 2, key: 'Salary', label: 'Maaş ve öğretmen ödemesi' },
  { value: 3, key: 'Utilities', label: 'Faturalar' }, { value: 4, key: 'Materials', label: 'Malzeme ve kitap' },
  { value: 5, key: 'Marketing', label: 'Reklam' }, { value: 6, key: 'Tax', label: 'Vergi ve sigorta' },
  { value: 7, key: 'Maintenance', label: 'Bakım ve onarım' }, { value: 8, key: 'Other', label: 'Diğer' }
];
export const expenseCategoryLabel = (key: string) => EXPENSE_CATEGORIES.find(item => item.key === key)?.label ?? key;

/** What the expense was for; a payment to a teacher names the teacher and the month. */
export function expenseNote(item: CourseExpense): string | null {
  const pay = item.teacherName && item.payMonth ? `Hakediş: ${item.teacherName}, ${monthName(item.payMonth.slice(0, 7))}` : null;
  return [pay, item.description].filter(Boolean).join('. ') || null;
}

/** How a line of a teacher's month was worked out, for example "12 ders × 400,00 TL". */
export function teacherPayLineText(line: TeacherPayLine, month: string): string {
  const count = new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 2 }).format(line.quantity);
  const [year, monthNumber] = month.split('-').map(Number);
  switch (line.kind) {
    case 'PerLesson': return `${count} ders × ${pdfMoney(line.rate)}`;
    case 'PerHour': return `${count} saat × ${pdfMoney(line.rate)}`;
    case 'Percent': return `${pdfMoney(line.quantity)} tahsilatın %${new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 2 }).format(line.rate)} payı`;
    default: return line.quantity === new Date(Date.UTC(year, monthNumber, 0)).getUTCDate()
      ? `Aylık ${pdfMoney(line.rate)}` : `Aylık ${pdfMoney(line.rate)}, ${count} gün`;
  }
}

export function buildTeacherPayReport(report: TeacherPayMonth): CourseReportTable {
  const sum = (pick: 'earned' | 'paid' | 'remaining') => report.teachers.reduce((total, item) => total + Math.round(item[pick] * 100), 0) / 100;
  return {
    title: 'Öğretmen hakedişleri',
    scope: `${monthName(report.month)}. Yüzde, tahsil edilen paradan hesaplanır.`,
    headers: ['Öğretmen', 'Hesap', 'Hakediş (TL)', 'Ödenen (TL)', 'Kalan (TL)'],
    rows: [
      ...report.teachers.map(item => [item.teacherName ?? 'Adı girilmemiş', item.lines.map(line => teacherPayLineText(line, report.month)).join('; ') || null,
        money(item.earned), money(item.paid), money(item.remaining)]),
      ...(report.teachers.length ? [['Toplam', null, money(sum('earned')), money(sum('paid')), money(sum('remaining'))]] : [])
    ]
  };
}

/** Net income (23.12.2026): money collected less money spent in the period. */
function profitSections(report: CourseProfitReport): ReportSection[] {
  return [
    { heading: 'Aylara göre', headers: ['Ay', 'Net tahsilat (TL)', 'Gider (TL)', 'Net kazanç (TL)'],
      rows: report.byMonth.map(item => [monthName(item.month), money(item.income), money(item.expense), money(item.net)]) },
    { heading: 'Kategoriye göre gider', headers: ['Kategori', 'Tutar (TL)'], rows: report.byCategory.map(item => [expenseCategoryLabel(item.category), money(item.amount)]) },
    { heading: 'Giderler', headers: ['Tarih', 'Kategori', 'Açıklama', 'Tutar (TL)'],
      rows: report.expenses.map(item => [trDate(item.spentOn), expenseCategoryLabel(item.category), expenseNote(item), money(item.amount)]) }
  ];
}
const profitScope = (report: CourseProfitReport) => `${trDate(report.from)}–${trDate(report.to)}`;

export function courseProfitRows(report: CourseProfitReport): string[][] {
  return sectionRows([['Net kazanç raporu', profitScope(report)], [], ['Net tahsilat (TL)', money(report.income)],
    ['Gider (TL)', money(report.expense)], ['Net kazanç (TL)', money(report.net)]], profitSections(report));
}

export function courseProfitPdf(report: CourseProfitReport): PanelPdfDocument {
  return {
    title: 'Net kazanç raporu',
    scope: `Dönem: ${profitScope(report)}. Alınan ödemelerden giderler düşülür; ödenmemiş taksitler sayılmaz.`,
    sections: [
      { summary: [
        { label: 'Net tahsilat', value: pdfMoney(report.income) }, { label: 'Gider', value: pdfMoney(report.expense) },
        { label: 'Net kazanç', value: pdfMoney(report.net) }
      ] },
      ...profitSections(report).map(section => ({ ...section, rows: section.rows.map(row => row.map(cellText)) }))
    ]
  };
}

export function courseCollectionsRows(report: CourseCollectionsReport): string[][] {
  return sectionRows([
    ['Tahsilat raporu', collectionsScope(report)], [],
    ['Tahsilat (TL)', money(report.total.collected)], ['Geri alınan (TL)', money(report.total.reversed)], ['Net tahsilat (TL)', money(report.total.net)]
  ], collectionSections(report));
}

export function courseCollectionsPdf(report: CourseCollectionsReport): PanelPdfDocument {
  return {
    title: 'Tahsilat raporu',
    scope: `Dönem: ${collectionsScope(report)}. Ödeme notları dosyaya yazılmaz.`,
    sections: [
      { summary: [
        { label: 'Tahsilat', value: pdfMoney(report.total.collected) },
        { label: 'Geri alınan', value: pdfMoney(report.total.reversed) },
        { label: 'Net tahsilat', value: pdfMoney(report.total.net) }
      ] },
      ...collectionSections(report).map(section => ({ ...section, rows: section.rows.map(row => row.map(cellText)) }))
    ]
  };
}

export function buildCourseReceivablesReport(items: CourseReceivable[]): CourseReportTable {
  const total = items.reduce((sum, item) => sum + Math.round(item.remaining * 100), 0) / 100;
  return {
    title: 'Açık alacaklar',
    scope: 'Son günü ne olursa olsun ödenmemiş bütün taksitler.',
    headers: ['Öğrenci', 'Kurs', 'Açıklama', 'Son gün', 'Gecikme (gün)', 'Tutar (TL)', 'Kalan (TL)'],
    rows: [
      ...items.map(item => [item.studentName, item.courseName, item.label, trDate(item.dueOn), item.overdueDays || null, money(item.amount), money(item.remaining)]),
      ...(items.length ? [['Toplam', null, null, null, null, null, money(total)]] : [])
    ]
  };
}
