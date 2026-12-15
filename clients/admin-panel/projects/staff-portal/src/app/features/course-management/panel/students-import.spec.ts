import { StudentCsvImportRow } from '../course-management.service';
import { problemText } from './panel-state';
import {
  STUDENT_TEMPLATE,
  formatImportGuardian,
  groupsForStudentPlacement,
  studentImportCommitSummary,
  studentImportPreviewColumns
} from './sections/students.component';

// 15.12.2026: student Excel template, preview columns, commit summary and teacher group placement.
describe('student bulk import helpers', () => {
  it('provides all 11 headers and matching example row in STUDENT_TEMPLATE', () => {
    expect(STUDENT_TEMPLATE[0]).toEqual([
      'ad', 'e-posta', 'telefon', 'grup', 'öğretmen', 'veli adı', 'veli e-posta', 'veli telefonu', 'yakınlık', 'doğum tarihi', 'deneme'
    ]);
    expect(STUDENT_TEMPLATE[1]).toEqual([
      'Ayşe Yılmaz', 'ayse@ornek.com', '0532 111 22 33', '8-A', '', 'Fatma Yılmaz', 'fatma@ornek.com', '0532 999 88 77', 'anne', '14.03.2015', 'hayır'
    ]);
  });

  it('shows optional preview columns only when at least one Ready row has a value', () => {
    const baseRow = (overrides: Partial<StudentCsvImportRow>): StudentCsvImportRow => ({
      rowNumber: 2,
      status: 'Ready',
      displayName: 'Ayşe Yılmaz',
      email: null,
      phoneNumber: null,
      error: null,
      ...overrides
    });

    expect(studentImportPreviewColumns([
      baseRow({}),
      baseRow({ rowNumber: 3, status: 'Invalid', groupName: '8-A', teacherName: 'Ali', guardianName: 'Fatma', birthDate: '2015-03-14', isTrial: true })
    ])).toEqual({ group: false, teacher: false, guardian: false, birthDate: false, trial: false });

    expect(studentImportPreviewColumns([
      baseRow({ groupName: '   ', teacherName: '', guardianName: null, birthDate: '  ', isTrial: false })
    ])).toEqual({ group: false, teacher: false, guardian: false, birthDate: false, trial: false });

    expect(studentImportPreviewColumns([
      baseRow({ groupName: '8-A' }),
      baseRow({ rowNumber: 3, guardianName: 'Fatma Yılmaz', relationship: 'Annesi' })
    ])).toEqual({ group: true, teacher: false, guardian: true, birthDate: false, trial: false });

    expect(studentImportPreviewColumns([
      baseRow({ teacherName: 'Ali Öğretmen' })
    ])).toEqual({ group: false, teacher: true, guardian: false, birthDate: false, trial: false });

    expect(studentImportPreviewColumns([
      baseRow({ birthDate: '2015-03-14' }),
      baseRow({ rowNumber: 3, isTrial: true })
    ])).toEqual({ group: false, teacher: false, guardian: false, birthDate: true, trial: true });
  });

  it('formats guardian cell as "guardianName (relationship)" when present', () => {
    expect(formatImportGuardian({ guardianName: 'Fatma Yılmaz', relationship: 'Annesi' })).toBe('Fatma Yılmaz (Annesi)');
    expect(formatImportGuardian({ guardianName: 'Fatma Yılmaz', relationship: null })).toBe('Fatma Yılmaz');
    expect(formatImportGuardian({ guardianName: '  ', relationship: 'Annesi' })).toBe('–');
    expect(formatImportGuardian({ guardianName: null, relationship: null })).toBe('–');
  });

  it('builds the Turkish commit summary with optional group and guardian counts', () => {
    expect(studentImportCommitSummary({ createdCount: 3 })).toBe('3 öğrenci eklendi.');
    expect(studentImportCommitSummary({ createdCount: 3, joinedGroupCount: 0, guardianLinkedCount: 0 })).toBe('3 öğrenci eklendi.');
    expect(studentImportCommitSummary({ createdCount: 3, joinedGroupCount: 2 })).toBe('3 öğrenci eklendi, 2 öğrenci gruba kondu.');
    expect(studentImportCommitSummary({ createdCount: 3, guardianLinkedCount: 1 })).toBe('3 öğrenci eklendi, 1 veli bağlandı.');
    expect(studentImportCommitSummary({ createdCount: 3, joinedGroupCount: 2, guardianLinkedCount: 1 }))
      .toBe('3 öğrenci eklendi, 2 öğrenci gruba kondu, 1 veli bağlandı.');
  });

  it('limits placement groups to the teacher\'s own groups while owners see all', () => {
    const groups = [
      { id: 'g1', name: '8-A', teacherUserId: 't1' },
      { id: 'g2', name: '8-B', teacherUserId: 't2' }
    ];
    expect(groupsForStudentPlacement(groups, true, 'owner').map(g => g.id)).toEqual(['g1', 'g2']);
    expect(groupsForStudentPlacement(groups, false, 't1').map(g => g.id)).toEqual(['g1']);
    expect(groupsForStudentPlacement(groups, false, '')).toEqual([]);
  });

  it('maps the new student and import problem codes to Turkish messages', () => {
    expect(problemText({ error: { code: 'Student.InvalidBirthDate' } })).toBe('Doğum tarihi 1900 ile bugün arasında olmalı.');
    expect(problemText({ error: { code: 'Student.InvalidGroup' } })).toBe('Bu gruba öğrenci ekleyemezsiniz; kendi gruplarınızdan birini seçin.');
    expect(problemText({ error: { code: 'Student.InvalidTeacher' } })).toBe('Seçilen birebir öğretmen bu kurumda değil.');
    expect(problemText({ error: { code: 'StudentImport.InvalidGroup' } })).toBe('Seçtiğiniz grup sizin değil; kendi gruplarınızdan birini seçin.');
  });
});
