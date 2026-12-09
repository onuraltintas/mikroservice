import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TeacherContentComponent, questionBody } from './teacher-content.component';

// ADR-004 L4.2: İçeriklerim.
describe('İçeriklerim', () => {
  const base = '/api/content/v1/teacher';

  it('builds a single-answer question in the studio format', () => {
    const body = questionBody('1/2 + 1/4 = ?', ['3/4', '2/6'], 0, { assetId: 'a1', alt: 'Pasta' });
    expect(body.parts[0].interaction).toEqual(expect.objectContaining({ type: 'single', correct: 'c0' }));
    expect(body.stem.content).toContainEqual({ type: 'image', attrs: { assetId: 'a1', alt: 'Pasta', width: 100 } });
  });

  it('writes a question on a topic and outcome and publishes it', () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(TeacherContentComponent);
    http.expectOne(`${base}/library`).flush({ library: { id: 'l1', closedAt: null }, items: 0, maxItems: 500, bytes: 0, maxBytes: 314572800 });
    http.expectOne(`${base}/items`).flush({ items: [], total: 0 });
    http.expectOne(`${base}/curriculum/lessons`).flush([{ id: 'les', name: 'Matematik', grade: 8, examCode: 'LGS' }]);
    const c = fixture.componentInstance;
    c.openLesson('les');
    http.expectOne(`${base}/curriculum/lessons/les/tree`).flush({ lesson: { id: 'les', name: 'Matematik', grade: 8, examCode: 'LGS' },
      units: [{ id: 'u1', name: 'Kesirler' }], topics: [{ id: 't1', unitId: 'u1', name: 'Toplama' }],
      outcomes: [{ id: 'o1', code: 'M.8.1', name: 'Toplar.', topicIds: ['t1'] }, { id: 'o2', code: 'M.8.2', name: 'Başka.', topicIds: ['t9'] }] });
    c.topicId.set('t1');
    expect(c.outcomes().map(o => o.id)).toEqual(['o1']);
    c.outcomeId = 'o1'; c.title = 'Kesir 1'; c.stem = '1/2 + 1/4 = ?'; c.choices = ['3/4', '2/6']; c.correct = 0;
    expect(c.ready()).toBe(true);
    c.create(true);
    const created = http.expectOne(`${base}/items`);
    expect(created.request.body.classification).toEqual(expect.objectContaining({ lessonId: 'les', unitId: 'u1', topicId: 't1', examCodes: ['LGS'],
      outcomes: [{ nodeId: 'o1', role: 'Primary' }] }));
    created.flush({ id: 'i1', revision: 1, title: 'Kesir 1', type: 'Question', latestStatus: 'Draft', isRetired: false, publishedVersionNo: null });
    http.expectOne(`${base}/items/i1/actions/publish`).flush({});
    http.expectOne(`${base}/library`).flush({ library: { id: 'l1', closedAt: null }, items: 1, maxItems: 500, bytes: 0, maxBytes: 314572800 });
    http.expectOne(`${base}/items`).flush({ items: [{ id: 'i1', title: 'Kesir 1', type: 'Question', latestStatus: 'Published', isRetired: false, publishedVersionNo: 1, revision: 4 }], total: 1 });
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Yayında');
    expect(c.message()).toContain('Yayımlandı');
    http.verify();
  });
});
