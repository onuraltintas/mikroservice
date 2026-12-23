import type { CourseCollectionsReport } from './course-management.service';
import { buildCourseReceivablesReport, courseCollectionsPdf, courseCollectionsRows, courseReportPeriod } from './course-management-reports';

describe('detailed collections report', () => {
  const report: CourseCollectionsReport = {
    from: '2026-11-01', to: '2026-12-31',
    total: { key: '', name: '', collected: 1700.5, reversed: 500, net: 1200.5 },
    byMonth: [{ key: '2026-11', name: '2026-11', collected: 1700.5, reversed: 0, net: 1700.5 },
      { key: '2026-12', name: '2026-12', collected: 0, reversed: 500, net: -500 }],
    byMethod: [{ key: 'Cash', name: 'Cash', collected: 1700.5, reversed: 500, net: 1200.5 }],
    byCourse: [{ key: 'c1', name: 'Matematik', collected: 1500, reversed: 500, net: 1000 },
      { key: '', name: '', collected: 200.5, reversed: 0, net: 200.5 }],
    payments: [
      { id: 'p1', studentId: 's1', studentName: 'Ada', receivedAt: '2026-11-30T20:30:00Z', method: 'Cash', amount: 1700.5, isReversal: false, courseNames: ['Matematik', 'Müzik'] },
      { id: 'p2', studentId: 's1', studentName: 'Ada', receivedAt: '2026-12-02T10:00:00Z', method: 'Cash', amount: -500, isReversal: true, courseNames: [] }]
  };

  it('writes the totals, the three breakdowns and every payment for Excel', () => {
    const rows = courseCollectionsRows(report);
    expect(rows[0]).toEqual(['Tahsilat raporu', '01.11.2026–31.12.2026']);
    expect(rows).toContainEqual(['Net tahsilat (TL)', '1200,50']);
    expect(rows).toContainEqual(['Kasım 2026', '1700,50', '0,00', '1700,50']);
    expect(rows).toContainEqual(['Taksite bağlanmamış', '200,50', '0,00', '200,50']);
    expect(rows).toContainEqual(['Nakit', '1700,50', '500,00', '1200,50']);
    expect(rows).toContainEqual(['30.11.2026', 'Ada', 'Matematik, Müzik', 'Tahsilat', 'Nakit', '1700,50']);
    expect(rows).toContainEqual(['02.12.2026', 'Ada', '', 'Geri alma', 'Nakit', '-500,00']);
  });

  it('puts the same rows into the PDF', () => {
    const doc = courseCollectionsPdf(report);
    expect(doc.sections.map(section => section.heading)).toEqual([undefined, 'Aylara göre', 'Kurslara göre', 'Yönteme göre', 'Ödemeler']);
    expect(doc.sections[0].summary?.[2]).toEqual({ label: 'Net tahsilat', value: '1.200,50 TL' });
    expect(doc.sections[4].rows).toHaveLength(2);
  });

  it('lists every open installment with its total', () => {
    const table = buildCourseReceivablesReport([
      { studentName: 'Ada', courseName: 'Matematik', label: '1. taksit', amount: 1000, remaining: 0.1, dueOn: '2026-11-01', overdueDays: 52 },
      { studentName: 'Can', courseName: 'Müzik', label: '9. taksit', amount: 500, remaining: 0.2, dueOn: '2027-08-01', overdueDays: 0 }]);
    expect(table.rows[0]).toEqual(['Ada', 'Matematik', '1. taksit', '01.11.2026', 52, '1000,00', '0,10']);
    expect(table.rows[1][4]).toBeNull();
    expect(table.rows[2]).toEqual(['Toplam', null, null, null, null, null, '0,30']);
    expect(buildCourseReceivablesReport([]).rows).toEqual([]);
  });

  it('turns the period choices into Turkish days', () => {
    const now = new Date('2026-12-31T22:00:00Z'); // 1 January 2027 in Türkiye
    expect(courseReportPeriod('thisMonth', now)).toEqual({ from: '2027-01-01', to: '2027-01-01' });
    expect(courseReportPeriod('lastMonth', now)).toEqual({ from: '2026-12-01', to: '2026-12-31' });
    expect(courseReportPeriod('last3Months', now)).toEqual({ from: '2026-11-01', to: '2027-01-01' });
    expect(courseReportPeriod('lastYear', now)).toEqual({ from: '2026-01-01', to: '2026-12-31' });
  });
});
