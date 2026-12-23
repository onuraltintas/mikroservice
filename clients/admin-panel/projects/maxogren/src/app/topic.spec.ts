import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { TopicPageComponent } from './pages/topic.page';

const tick = () => new Promise(resolve => setTimeout(resolve, 10));
const root = '/api/learning/v1';
const item = (id: string, title: string, role: string, contentType: string, minutes: number | null) =>
  ({ id, contentId: 'c' + id, contentType, title, role, roleName: role, sortOrder: 1, requiredForCompletion: true, estimatedMinutes: minutes });

// 11.12.2026 design: the topic as steps; the first step with something left is "şimdi".
describe('maxöğren konu sayfası', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('ticks finished steps, marks the next one and shows the outcomes and notes of this topic', async () => {
    const fixture = TestBed.createComponent(TopicPageComponent);
    fixture.componentRef.setInput('id', 't1');
    fixture.detectChanges();
    http.expectOne(`${root}/topics/t1`).flush({ topicId: 't1', name: 'Veri Analizi', lessonId: 'l1', lessonName: 'Matematik', unitName: 'Ünite 5', sections: [
      { role: 'Lecture', name: 'Konu anlatımı', items: [item('v1', 'Grafik okuma', 'Lecture', 'Video', 6)] },
      { role: 'Activity', name: 'Etkinlik', items: [item('h1', 'Sütun grafiği kur', 'Activity', 'Html5Activity', 8)] },
      { role: 'TopicTest', name: 'Konu testi', items: [item('q1', 'Veri Analizi testi', 'TopicTest', 'Question', 15)] }] });
    http.expectOne(`${root}/topics/t1/progress`).flush({ topicId: 't1', status: 'InProgress', completedAt: null, bestScorePercent: null, lastScorePercent: null,
      itemsCompleted: 1, itemsTotal: 3, items: [{ itemId: 'v1', positionSeconds: 360, secondsSpent: 360, completedAt: '2026-12-11T09:00:00Z' }] });
    http.expectOne(r => r.url === `${root}/tests`).flush([]);
    http.expectOne(`${root}/favorites`).flush([]);
    http.expectOne(`${root}/topics/t1/teacher-items`).flush([]);
    http.expectOne(r => r.url === `${root}/notes`).flush([{ id: 'n1', itemId: 'v1', topicId: 't1', text: 'Eksenleri unutma', atSeconds: 134, createdAt: '2026-12-11T09:00:00Z', updatedAt: null }]);
    http.expectOne(`${root}/mastery`).flush([
      { outcomeId: 'o1', code: 'M.8.4.1', name: 'Sütun grafiği çizer', topicId: 't1', topicName: 'Veri Analizi', lessonName: 'Matematik', answered: 4, percent: 50, level: 'Gap', lastAnsweredAt: '2026-12-11T09:00:00Z' },
      { outcomeId: 'o2', code: 'M.8.1.1', name: 'Başka konu', topicId: 't9', topicName: 'Kesirler', lessonName: 'Matematik', answered: 4, percent: 90, level: 'Mastered', lastAnsweredAt: '2026-12-11T09:00:00Z' }]);
    await tick(); fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const states = [...el.querySelectorAll('.step')].map(s => s.getAttribute('data-state'));
    expect(states).toEqual(['done', 'now', 'next']);
    expect(el.querySelector('.step[data-state="now"] .chip.go')?.textContent).toContain('Başla');
    expect(el.querySelector('[role=progressbar]')?.getAttribute('aria-valuenow')).toBe('33');
    expect(el.textContent).toContain('3 adım · yaklaşık 29 dk · 1 adım bitti');
    expect(el.textContent).toContain('Sütun grafiği çizer');
    expect(el.textContent).not.toContain('Başka konu');
    expect(el.querySelector('.note .at')?.textContent).toBe('2:14');
    expect(el.textContent).toContain('1 not');
  });
});
