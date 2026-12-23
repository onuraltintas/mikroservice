import type { TeacherPayMonth } from './course-management.service';
import { buildTeacherPayReport, expenseNote, teacherPayLineText } from './course-management-reports';

describe('teacher pay report', () => {
  const plain = (text: string | null) => text?.replace(/\u00a0/g, ' ');
  const line = (kind: string, rate: number, quantity: number) => plain(teacherPayLineText({ kind, rate, quantity, amount: 0 }, '2026-12'));

  it('says how each kind of pay was worked out', () => {
    expect(line('PerLesson', 400, 12)).toMatch(/^12 ders × .*400,00/);
    expect(line('PerHour', 500, 1.5)).toMatch(/^1,5 saat × .*500,00/);
    expect(line('Percent', 40, 750)).toMatch(/750,00.* tahsilatın %40 payı$/);
    expect(line('Monthly', 31000, 31)).not.toContain('gün');
    expect(line('Monthly', 31000, 10)).toContain('10 gün');
  });

  it('lists the teachers with a total', () => {
    const teacher = { teacherUserId: 't1', teacherName: 'TEST Ayşe', isActive: true, rules: [], lessons: [], payments: [],
      lines: [{ kind: 'PerLesson', rate: 400, quantity: 2, amount: 800 }], earned: 800, paid: 300.1, remaining: 499.9 };
    const report: TeacherPayMonth = { month: '2026-12', teachersSeePay: false, unassigned: 0,
      teachers: [teacher, { ...teacher, teacherUserId: 't2', teacherName: null, lines: [], earned: 0, paid: 0.2, remaining: -0.2 }] };
    const rows = buildTeacherPayReport(report).rows;
    expect(rows).toHaveLength(3);
    expect(rows[1][0]).toBe('Adı girilmemiş');
    expect(rows[2]).toEqual(['Toplam', null, '800,00', '300,30', '499,70']);
  });

  it('names the teacher and month on the expense', () => {
    const expense = { id: 'e1', category: 'Salary', amount: 5, spentOn: '2026-12-05', description: 'Elden', isMonthly: false };
    expect(expenseNote({ ...expense, teacherName: 'TEST Ayşe', payMonth: '2026-11-01' })).toBe('Hakediş: TEST Ayşe, Kasım 2026. Elden');
    expect(expenseNote({ ...expense, description: null })).toBeNull();
  });
});
