import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AnswerRow, QuestionSummary, TeacherAnswersComponent } from './teacher-answers.component';

describe('Öğrenci cevapları', () => {
  const root = '/api/learning/v1/teacher/item-answers';
  const row = (over: Partial<AnswerRow>): AnswerRow => ({ id: 'a1', contentId: 'q1', title: 'Kesir 1', studentId: 's1', studentName: 'Zeynep', needsManual: false,
    correct: true, firstCorrect: true, attempts: 1, answeredAt: '2026-12-09T10:00:00Z', text: null, gradePercent: null, gradeNote: null, gradedAt: null, ...over });
  const essay = row({ id: 'a3', contentId: 'q2', title: 'Açıkla', needsManual: true, correct: false, firstCorrect: false, text: 'Kesir bir bütünün parçasıdır.' });
  const sum = (over: Partial<QuestionSummary>): QuestionSummary => ({ contentId: 'q1', title: 'Kesir 1', manual: false, answered: 2, firstCorrect: 1, correct: 2, waiting: 0,
    lastAnsweredAt: '2026-12-09T10:00:00Z', ...over });
  const page = (items: AnswerRow[], total = items.length, at = 1) => ({ items, total, page: at, pageSize: 20 });

  function open() {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(TeacherAnswersComponent);
    const list = (match: Record<string, string | null>) => http.expectOne(request => request.url === root
      && Object.entries(match).every(([key, value]) => request.params.get(key) === value));
    return { http, fixture, c: fixture.componentInstance, list, text: () => (fixture.nativeElement as HTMLElement).textContent ?? '' };
  }

  it('lists a page of answers, grades an open-ended one and corrects the grade later', () => {
    const { http, fixture, c, list, text } = open();
    list({ page: '1', pageSize: '20', status: null }).flush(page([row({}), essay], 45));
    http.expectOne(`${root}/summary`).flush([sum({}), sum({ contentId: 'q2', title: 'Açıkla', manual: true, answered: 1, firstCorrect: 0, correct: 0, waiting: 1 })]);
    http.expectOne('/api/learning/v1/teacher/classes').flush([{ id: 'k1', name: '8-A', archivedAt: null }, { id: 'k2', name: '8-B', archivedAt: null },
      { id: 'k3', name: 'Eski', archivedAt: '2026-01-01T00:00:00Z' }]);
    fixture.detectChanges();
    expect(text()).toContain('1 açık uçlu cevap değerlendirmenizi bekliyor.');
    expect(text()).toContain('1–20 / 45 kayıt, sayfa 1 / 3');
    expect(c.classes().map(k => k.name)).toEqual(['8-A', '8-B']);
    expect([c.outcome(c.summary()[0]), c.outcome(c.summary()[1])]).toEqual(['1 ilk denemede doğru, 2 son cevabı doğru', '1 cevap değerlendirmenizi bekliyor']);

    expect(c.valid(essay)).toBe(false);
    c.draft(essay).percent = 80; c.draft(essay).note = ' İyi, bir örnek ekle. ';
    c.grade(essay);
    const request = http.expectOne(`${root}/a3/grade`);
    expect(request.request.body).toEqual({ percent: 80, note: 'İyi, bir örnek ekle.' });
    const graded = { ...essay, gradePercent: 80, gradeNote: 'İyi, bir örnek ekle.', gradedAt: '2026-12-09T11:00:00Z' };
    request.flush(graded);
    http.expectOne(`${root}/summary`).flush([sum({})]);
    fixture.detectChanges();
    expect(c.result(c.rows()[1])).toBe('Değerlendirildi: %80');
    expect(text()).not.toContain('değerlendirmenizi bekliyor.');

    c.regrade(c.rows()[1]);
    expect([c.regrading(), c.draft(graded).percent, c.draft(graded).note]).toEqual(['a3', 80, 'İyi, bir örnek ekle.']);
    c.draft(graded).percent = 90; c.grade(graded);
    http.expectOne(`${root}/a3/grade`).flush({ ...graded, gradePercent: 90 });
    http.expectOne(`${root}/summary`).flush([sum({})]);
    expect([c.regrading(), c.result(c.rows()[1])]).toEqual([null, 'Değerlendirildi: %90']);

    c.goTo(3);
    list({ page: '3' }).flush(page([row({ id: 'a9' })], 45, 3));
    fixture.detectChanges();
    expect(text()).toContain('41–45 / 45 kayıt, sayfa 3 / 3');
    http.verify();
  });

  it('narrows by class, question, result and name, from the first page, and clears the filters', async () => {
    const { http, fixture, c, list, text } = open();
    list({ page: '1' }).flush(page([row({})], 30));
    http.expectOne(`${root}/summary`).flush([sum({})]);
    http.expectOne('/api/learning/v1/teacher/classes').flush([]);
    c.goTo(2); list({ page: '2' }).flush(page([row({})], 30, 2));

    c.setClass('k2');
    http.expectOne(request => request.url === `${root}/summary` && request.params.get('classId') === 'k2').flush([sum({})]);
    list({ page: '1', classId: 'k2' }).flush(page([row({})]));
    c.setQuestion('q1'); list({ page: '1', classId: 'k2', contentId: 'q1' }).flush(page([row({})]));
    c.setStatus('wrong'); list({ status: 'wrong', contentId: 'q1' }).flush(page([]));
    fixture.detectChanges();
    expect(text()).toContain('Bu süzgeçlere uyan cevap yok.');

    // Typing waits a moment before it asks the server, once for the last text.
    c.setSearch('ze'); c.setSearch(' zeynep ');
    http.expectNone(request => request.url === root);
    await new Promise(resolve => setTimeout(resolve, 350));
    list({ search: 'zeynep', status: 'wrong' }).flush(page([]));

    c.clear();
    http.expectOne(request => request.url === `${root}/summary` && !request.params.has('classId')).flush([sum({})]);
    list({ page: '1', classId: null, contentId: null, status: null, search: null }).flush(page([row({})]));
    expect(c.filtered()).toBe(false);
    http.verify();
  });

  it('steps back when the last waiting answer of the last page is graded', () => {
    const { http, c, list } = open();
    list({ page: '1' }).flush(page([essay], 21));
    http.expectOne(`${root}/summary`).flush([]);
    http.expectOne('/api/learning/v1/teacher/classes').flush([]);
    c.setStatus('pending'); list({ status: 'pending', page: '1' }).flush(page([essay], 21));
    c.goTo(2); list({ status: 'pending', page: '2' }).flush(page([essay], 21, 2));
    c.draft(essay).percent = 70; c.grade(essay);
    http.expectOne(`${root}/a3/grade`).flush({ ...essay, gradePercent: 70, gradedAt: '2026-12-09T11:00:00Z' });
    http.expectOne(`${root}/summary`).flush([]);
    list({ status: 'pending', page: '2' }).flush(page([], 20, 2));
    list({ status: 'pending', page: '1' }).flush(page([essay], 20));
    expect(c.page()).toBe(1);
    http.verify();
  });
});
