import type { CourseProfitReport } from './course-management.service';
import { EXPENSE_CATEGORIES, courseProfitPdf, courseProfitRows, expenseCategoryLabel } from './course-management-reports';

describe('net income report', () => {
  const report: CourseProfitReport = {
    from: '2026-11-01', to: '2026-12-31', income: 1000, expense: 1250.5, net: -250.5,
    byMonth: [{ month: '2026-11', income: 1000, expense: 0, net: 1000 }, { month: '2026-12', income: 0, expense: 1250.5, net: -1250.5 }],
    byCategory: [{ category: 'Rent', amount: 1250.5 }],
    expenses: [{ id: 'e1', category: 'Rent', amount: 1250.5, spentOn: '2026-12-01', description: null, isMonthly: true }]
  };

  it('writes the totals, months, categories and expenses', () => {
    const rows = courseProfitRows(report);
    expect(rows).toContainEqual(['Net kazanç (TL)', '-250,50']);
    expect(rows).toContainEqual(['Aralık 2026', '0,00', '1250,50', '-1250,50']);
    expect(rows).toContainEqual(['Kira', '1250,50']);
    expect(rows).toContainEqual(['01.12.2026', 'Kira', '', '1250,50']);
    expect(courseProfitPdf(report).sections.map(section => section.heading)).toEqual([undefined, 'Aylara göre', 'Kategoriye göre gider', 'Giderler']);
  });

  it('names every category and says so when there is nothing to list', () => {
    expect(EXPENSE_CATEGORIES.map(item => item.value)).toEqual([1, 2, 3, 4, 5, 6, 7, 8]);
    expect(expenseCategoryLabel('Tax')).toBe('Vergi ve sigorta');
    expect(courseProfitRows({ ...report, byMonth: [], byCategory: [], expenses: [] }).filter(row => row[0] === 'Kayıt yok')).toHaveLength(3);
  });
});
