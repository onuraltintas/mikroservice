import type { CourseFinanceSummary, CourseReportTable, CourseStudentAccount } from './course-management.service';
import {
  courseFinanceSummaryPdf, courseReportPdf, courseStudentStatementPdf, courseStudentStatementRows
} from './course-management-reports';
import { problemTextAsync } from './panel/panel-state';

describe('course-management-reports PDF and readable Excel builders', () => {
  it('converts a CourseReportTable to a PDF document with tr-TR numbers and empty strings for null', () => {
    const report: CourseReportTable = {
      title: 'Ödev durumu',
      scope: 'Verilen ödevler.',
      headers: ['Ödev', 'Öğrenci', 'Teslim oranı (%)', 'Not'],
      rows: [
        ['Kesirler', 1200, 33.33, null],
        ['Denklemler', 0, null, 'Birebir']
      ]
    };

    const doc = courseReportPdf(report);

    expect(doc.title).toBe('Ödev durumu');
    expect(doc.scope).toBe('Verilen ödevler.');
    expect(doc.sections).toHaveLength(1);
    expect(doc.sections[0].headers).toEqual(['Ödev', 'Öğrenci', 'Teslim oranı (%)', 'Not']);
    expect(doc.sections[0].rows).toEqual([
      ['Kesirler', '1.200', '33,33', ''],
      ['Denklemler', '0', '', 'Birebir']
    ]);
  });

  it('builds a Tahsilat özeti PDF document with the same rows as the CSV summary', () => {
    const summary: CourseFinanceSummary = {
      from: '2026-10-01', to: '2026-10-13', totalCharges: 1234.5, totalPayments: 500,
      balance: 734.5, overdueAmount: 100, dueInNext30Days: 200,
      collectionsByMethod: [
        { method: 'Cash', amount: 300 },
        { method: 'BankTransfer', amount: 200 }
      ]
    };

    const doc = courseFinanceSummaryPdf(summary);

    expect(doc.title).toBe('Tahsilat özeti');
    expect(doc.sections).toHaveLength(1);
    expect(doc.sections[0].headers).toEqual(['Kalem', 'Dönem', 'Tutar (TL)']);
    expect(doc.sections[0].rows).toHaveLength(7);
    expect(doc.sections[0].rows?.[5]?.[0]).toBe('Tahsilat: Nakit');
    expect(doc.sections[0].rows?.[6]?.[0]).toBe('Tahsilat: Havale / EFT');
  });

  const account: CourseStudentAccount = {
    studentId: 'student-1', balance: 1234.5, totalCharges: 2000, totalPayments: 765.5, unallocatedPaymentAmount: 0,
    agreements: [{ id: 'agreement-1', studentId: 'student-1', courseId: 'course-1', model: 'LessonPackage', amount: 2000,
      billingUnit: null, packageSessions: 8, packageExpiresAt: '2026-12-31T00:00:00Z', isActive: true,
      createdAt: '2026-10-01T00:00:00Z', closedAt: null }],
    installments: [{ id: 'installment-1', feeAgreementId: 'agreement-1', studentId: 'student-1', sourceLessonId: null,
      reversalOfInstallmentId: null, label: '1. taksit', amount: 2000, remainingAmount: 1234.5, dueOn: '2026-11-01',
      createdAt: '2026-10-01T00:00:00Z' }],
    payments: [{ id: 'payment-1', studentId: 'student-1', reversalOfPaymentId: null, method: 'BankTransfer', amount: 765.5,
      receivedAt: '2026-10-05T10:00:00Z', note: 'GİZLİ NOT', allocatedAmount: 765.5 }],
    packageBalances: [{ agreementId: 'agreement-1', grantedSessions: 8, expiresAt: '2026-12-31T00:00:00Z', remainingSessions: 7 }],
    packageMovements: [{ id: 'movement-1', feeAgreementId: 'agreement-1', lessonSessionId: 'lesson-1',
      reversalOfMovementId: null, type: 'LessonConsumed', quantity: -1, occurredAt: '2026-10-06T10:00:00Z' }]
  };

  it('builds a student statement PDF with 6 sections and Turkish money and date formatting', () => {
    const doc = courseStudentStatementPdf('Ayşe Yılmaz', account);

    expect(doc.title).toBe('Öğrenci ekstresi');
    expect(doc.scope).toBe('Öğrenci: Ayşe Yılmaz');
    expect(doc.sections).toHaveLength(6);
    expect(doc.sections[0].summary).toEqual([
      { label: 'Net bakiye', value: '1.234,50 TL' },
      { label: 'Toplam borç', value: '2.000,00 TL' },
      { label: 'Net tahsilat', value: '765,50 TL' },
      { label: 'Dağıtılmamış tahsilat', value: '0,00 TL' }
    ]);
    expect(doc.sections.slice(1).map(s => s.heading)).toEqual([
      'Ücret anlaşmaları',
      'Borç ve taksit hareketleri',
      'Tahsilat hareketleri',
      'Kalan paket hakları',
      'Paket hakkı hareketleri'
    ]);
    expect(doc.sections[1].rows?.[0]).toEqual(['Ders paketi', '2.000,00 TL', 'Etkin', '01.10.2026', '', '8', '31.12.2026']);
    expect(doc.sections[2].rows?.[0]).toEqual(['1. taksit', '01.11.2026', '2.000,00 TL', '1.234,50 TL', '01.10.2026']);
    expect(doc.sections[3].rows?.[0]).toEqual(['Tahsilat', 'Havale / EFT', '765,50 TL', '765,50 TL', '05.10.2026']);
    expect(doc.sections[5].rows?.[0]).toEqual(['Ders kullanıldı', '-1', '06.10.2026']);
    expect(JSON.stringify(doc)).not.toContain('GİZLİ NOT');
  });

  it('builds readable Turkish student statement rows for Excel without English record_type headers', () => {
    const rows = courseStudentStatementRows('Ayşe Yılmaz', account);
    const flat = rows.flat().map(cell => String(cell ?? ''));

    expect(rows[0]).toEqual(['Öğrenci ekstresi', 'Ayşe Yılmaz']);
    expect(flat).not.toContain('record_type');
    expect(flat).not.toContain('GİZLİ NOT');
    expect(rows).toContainEqual(['Net bakiye (TL)', 1234.5]);
    expect(rows).toContainEqual(['Ücret anlaşmaları']);
    expect(rows).toContainEqual(['Tahsilat hareketleri']);
    expect(rows).toContainEqual(['Tahsilat', 'Havale / EFT', 765.5, 765.5, '05.10.2026']);
  });

  it('maps Blob error responses from PDF downloads to Turkish problem messages', async () => {
    const tooManyRows = { status: 400, error: new Blob([JSON.stringify({ code: 'Pdf.TooManyRows' })], { type: 'application/json' }) };
    const tooManyCols = { status: 400, error: new Blob([JSON.stringify({ code: 'Pdf.TooManyColumns' })], { type: 'application/json' }) };
    const invalid = { status: 400, error: new Blob([JSON.stringify({ code: 'Pdf.InvalidDocument' })], { type: 'application/json' }) };

    expect(await problemTextAsync(tooManyRows)).toBe('Rapor PDF için çok uzun (en çok 5.000 satır). Excel olarak indirin.');
    expect(await problemTextAsync(tooManyCols)).toBe('Rapor PDF için çok geniş. Excel olarak indirin.');
    expect(await problemTextAsync(invalid)).toBe('PDF hazırlanamadı.');
  });
});
