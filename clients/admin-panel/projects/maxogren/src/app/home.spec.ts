import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { HomePage } from './pages/home.page';
import { dueText, lessonTone } from './learning-api';

const tick = () => new Promise(resolve => setTimeout(resolve, 10));
const root = '/api/learning/v1';
const report = (recent: { topicId: string; lessonId: string; lastActivityAt: string }[] = []) => ({
  topicsCompleted: 1, topicsStarted: 2, studyMinutes: 95, tests: 2, averagePercent: 74, correct: 6, wrong: 2, empty: 0,
  lessons: [{ lessonId: 'l1', lessonName: 'Matematik', topicsCompleted: 1, topicsStarted: 2, tests: 2, averagePercent: 74, studyMinutes: 95 }],
  recentTests: [], recentTopics: recent });
const catalog = { hasAccess: true, exams: ['LGS'], grades: [], lessons: [{ id: 'l1', name: 'Matematik', examCode: 'LGS', grade: null, topicCount: 4 }] };

// 11.12.2026 design: the next step first, then the summary, assignments, gaps and lessons.
describe('maxöğren ana sayfa', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('offers the open assignment first, with its steps', async () => {
    const fixture = TestBed.createComponent(HomePage);
    http.expectOne(`${root}/catalog`).flush(catalog);
    http.expectOne(`${root}/reports`).flush(report());
    const due = new Date(Date.now() + 3 * 86_400_000).toISOString();
    http.expectOne(`${root}/assignments`).flush([{ id: 'a1', title: 'Kesirler', className: '8-A', availableFrom: null, dueAt: due, allowLate: false,
      status: 'Assigned', submittedAt: null, late: false, percent: null, needsGrading: false, items: 2, itemsDone: 1, isOpen: true }]);
    http.expectOne(`${root}/mastery`).flush([{ outcomeId: 'o1', code: 'M.8.1', name: 'Kesir toplama', topicId: 't1', topicName: 'Kesirler', lessonName: 'Matematik',
      answered: 5, percent: 40, level: 'Gap', lastAnsweredAt: '2026-12-10T10:00:00Z' }]);
    http.expectOne(`${root}/goal`).flush({ stage: 'lgs' });
    await tick();
    http.expectOne(`${root}/assignments/a1`).flush({ assignment: { id: 'a1', title: 'Kesirler', className: '8-A', dueAt: due, itemsDone: 1, items: 2 },
      instructions: null, teacherNote: null, items: [
        { id: 'i1', packageItemId: 'p1', topicId: 't1', contentType: 'Video', title: 'Kesir videosu', role: 'Lecture', roleName: 'Konu anlatımı', isTest: false, done: true, sessionId: null, percent: null },
        { id: 'i2', packageItemId: 'p2', topicId: 't1', contentType: 'Question', title: 'Kesir testi', role: 'Practice', roleName: 'Alıştırma', isTest: true, done: false, sessionId: null, percent: null }] });
    fixture.detectChanges(); await tick(); fixture.detectChanges();
    const text = (fixture.nativeElement as HTMLElement).textContent!;
    expect(text).toContain('Kesir testi');
    expect(text).toContain('Ödeve devam et');
    expect(text).toContain('Kesir toplama');
    expect(text).toContain('1 / 4');
    const steps = [...(fixture.nativeElement as HTMLElement).querySelectorAll('.next-steps li')].map(li => li.getAttribute('data-state'));
    expect(steps).toEqual(['done', 'now']);
  });

  it('without an assignment, goes back to the topic last studied', async () => {
    const fixture = TestBed.createComponent(HomePage);
    http.expectOne(`${root}/catalog`).flush(catalog);
    http.expectOne(`${root}/reports`).flush(report([{ topicId: 't1', lessonId: 'l1', lastActivityAt: '2026-12-11T09:00:00Z' }]));
    http.expectOne(`${root}/assignments`).flush([]);
    http.expectOne(`${root}/mastery`).flush([]);
    http.expectOne(`${root}/goal`).flush({ stage: 'lgs' });
    await tick();
    http.expectOne(`${root}/topics/t1`).flush({ topicId: 't1', name: 'Veri Analizi', lessonId: 'l1', lessonName: 'Matematik', unitName: 'Ünite', sections: [
      { role: 'Lecture', name: 'Konu anlatımı', items: [{ id: 'v1', contentId: 'c1', contentType: 'Video', title: 'Grafik okuma', role: 'Lecture', roleName: 'Konu anlatımı', sortOrder: 1, requiredForCompletion: false, estimatedMinutes: 6 }] },
      { role: 'Activity', name: 'Etkinlik', items: [{ id: 'h1', contentId: 'c2', contentType: 'Html5Activity', title: 'Sütun grafiği', role: 'Activity', roleName: 'Etkinlik', sortOrder: 2, requiredForCompletion: false, estimatedMinutes: 8 }] }] });
    http.expectOne(`${root}/topics/t1/progress`).flush({ topicId: 't1', status: 'InProgress', completedAt: null, bestScorePercent: null, lastScorePercent: null,
      itemsCompleted: 1, itemsTotal: 2, items: [{ itemId: 'v1', positionSeconds: 360, secondsSpent: 360, completedAt: '2026-12-11T09:00:00Z' }] });
    fixture.detectChanges(); await tick(); fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('#next-title')?.textContent).toContain('Veri Analizi: Sütun grafiği');
    expect(el.querySelector('.next-go')?.getAttribute('href')).toBe('/icerik/h1');
    expect(el.textContent).toContain('Bekleyen ödevin yok');
  });

  it('asks what the student studies for, saves the sign-up choice and puts those lessons first', async () => {
    localStorage.setItem('maxogren.goal', 'yks');
    const fixture = TestBed.createComponent(HomePage);
    http.expectOne(`${root}/catalog`).flush({ ...catalog, lessons: [catalog.lessons[0], { id: 'l9', name: 'Matematik', examCode: 'TYT', grade: null, topicCount: 30 }] });
    http.expectOne(`${root}/reports`).flush(report());
    http.expectOne(`${root}/assignments`).flush([]);
    http.expectOne(`${root}/mastery`).flush([]);
    http.expectOne(`${root}/goal`).flush({ stage: null });
    await tick();
    const save = http.expectOne(`${root}/goal`);
    expect(save.request.method).toBe('PUT');
    expect(save.request.body).toEqual({ stage: 'yks' });
    save.flush(null);
    http.expectOne(`${root}/lessons/l1`).flush({ lesson: catalog.lessons[0], units: [] });
    fixture.detectChanges(); await tick();
    const page = fixture.componentInstance;
    expect(page.goal()).toBe('yks');
    expect(page.lessons().map(l => l.id)).toEqual(['l9', 'l1']);
    expect(localStorage.getItem('maxogren.goal')).toBeNull();
    expect((fixture.nativeElement as HTMLElement).querySelector('#goal-title')).toBeNull();
  });

  it('colours lessons and words due dates the Turkish way', () => {
    expect(lessonTone('Matematik (LGS)')).toBe('math');
    expect(lessonTone('Türk Dili ve Edebiyatı')).toBe('turkish');
    expect(lessonTone('Fen Bilimleri')).toBe('science');
    expect(lessonTone('T.C. İnkılap Tarihi')).toBe('history');
    const now = new Date('2026-12-11T10:00:00').getTime();
    expect(dueText('2026-12-11T20:00:00', now)).toEqual({ text: 'Bugün son gün', urgent: true });
    expect(dueText('2026-12-12T20:00:00', now)).toEqual({ text: 'Yarın son gün', urgent: true });
    expect(dueText('2026-12-15T20:00:00', now)).toEqual({ text: '4 gün', urgent: false });
    expect(dueText('2026-12-10T20:00:00', now).text).toBe('Süresi geçti');
  });
});
