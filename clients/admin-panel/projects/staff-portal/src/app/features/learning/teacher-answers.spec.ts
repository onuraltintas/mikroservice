import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AnswerRow, TeacherAnswersComponent, byQuestion } from './teacher-answers.component';

describe('Öğrenci cevapları', () => {
  const root = '/api/learning/v1/teacher/item-answers';
  const row = (over: Partial<AnswerRow>): AnswerRow => ({ id: 'a1', contentId: 'q1', title: 'Kesir 1', studentId: 's1', studentName: 'Zeynep', needsManual: false,
    correct: true, firstCorrect: true, attempts: 1, answeredAt: '2026-12-09T10:00:00Z', text: null, gradePercent: null, gradeNote: null, gradedAt: null, ...over });

  it('groups answers by question and counts first-try and waiting ones', () => {
    const groups = byQuestion([row({}), row({ id: 'a2', studentId: 's2', studentName: 'Ali', correct: true, firstCorrect: false, attempts: 3 }),
      row({ id: 'a3', contentId: 'q2', title: 'Açıkla', needsManual: true, correct: false, firstCorrect: false, text: 'Kesir bir bütünün parçasıdır.' })]);
    expect(groups.map(g => [g.title, g.rows.map(r => r.studentName), g.firstCorrect, g.correct, g.waiting]))
      .toEqual([['Kesir 1', ['Ali', 'Zeynep'], 1, 2, 0], ['Açıkla', ['Zeynep'], 0, 0, 1]]);
  });

  it('shows open-ended answers waiting for a grade and saves the grade', () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(TeacherAnswersComponent);
    const essay = row({ id: 'a3', contentId: 'q2', title: 'Açıkla', needsManual: true, correct: false, firstCorrect: false, text: 'Kesir bir bütünün parçasıdır.' });
    http.expectOne(root).flush([row({}), essay]);
    http.expectOne('/api/learning/v1/teacher/classes').flush([{ id: 'k1', name: '8-A', archivedAt: null }, { id: 'k2', name: '8-B', archivedAt: null },
      { id: 'k3', name: 'Eski', archivedAt: '2026-01-01T00:00:00Z' }]);
    fixture.detectChanges();
    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('[data-testid="pending-a3"]')?.textContent).toContain('Kesir bir bütünün parçasıdır.');
    const c = fixture.componentInstance;
    expect(c.valid(essay)).toBe(false);
    c.draft(essay).percent = 80; c.draft(essay).note = ' İyi, bir örnek ekle. ';
    c.grade(essay);
    const request = http.expectOne(`${root}/a3/grade`);
    expect(request.request.body).toEqual({ percent: 80, note: 'İyi, bir örnek ekle.' });
    request.flush({ ...essay, gradePercent: 80, gradeNote: 'İyi, bir örnek ekle.', gradedAt: '2026-12-09T11:00:00Z' });
    fixture.detectChanges();
    expect(c.pending()).toEqual([]);
    expect(c.result(c.rows()[1])).toBe('Değerlendirildi: %80');
    expect(page.textContent).toContain('hepsi değerlendirildi');

    // A grade is corrected later: the form opens again with the grade it has.
    const graded = c.rows()[1];
    c.regrade(graded);
    expect([c.toGrade().map(r => r.id), c.draft(graded).percent, c.draft(graded).note]).toEqual([['a3'], 80, 'İyi, bir örnek ekle.']);
    c.draft(graded).percent = 90; c.grade(graded);
    http.expectOne(`${root}/a3/grade`).flush({ ...graded, gradePercent: 90 });
    expect([c.toGrade(), c.result(c.rows()[1])]).toEqual([[], 'Değerlendirildi: %90']);

    // Narrowing to one class asks the server again; archived classes are not offered.
    expect(c.classes().map(k => k.name)).toEqual(['8-A', '8-B']);
    c.pickClass('k2');
    const narrowed = http.expectOne(request => request.url === root && request.params.get('classId') === 'k2');
    narrowed.flush([]);
    fixture.detectChanges();
    expect(page.textContent).toContain('Bu sınıftan henüz cevap yok.');
    http.verify();
  });
});
