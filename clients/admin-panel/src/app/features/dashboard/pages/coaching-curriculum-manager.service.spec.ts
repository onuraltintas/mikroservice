import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { CoachingCurriculumManagerService, chunk } from './coaching-curriculum-manager.service';
import { examLabel, label, CONFIDENCE_LABELS, sourceLabel } from './coaching-curriculum-labels';

describe('CoachingCurriculumManagerService (KM7 contract)', () => {
  function setup() {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    return { api: TestBed.inject(CoachingCurriculumManagerService), http: TestBed.inject(HttpTestingController) };
  }
  // ADR-003 A4b: every call goes to the curriculum service; a link is rejected, never deleted.
  const root = '/curriculum/v1/management';
  it('posts bulk status, topic study edits and link decisions to the curriculum service', () => {
    const { api, http } = setup(); let conflicts: string[] = [];
    api.bulkStatus({ kind: 'lessons', ids: ['l1'], active: true, includeDescendants: true, reason: 'KM3 yayını' }).subscribe();
    expect(http.expectOne(r => r.method === 'POST' && r.url.endsWith(`${root}/bulk/status`)).request.body.includeDescendants).toBe(true);
    api.patchTopics([{ id: 't', expectedMinutes: null, expectedYieldWeight: 3, estimatedMinutes: 90, yieldWeight: 4 }], 'Süre düzeltmesi').subscribe(r => conflicts = r.conflicts.map(x => x.id));
    const patch = http.expectOne(r => r.method === 'POST' && r.url.endsWith(`${root}/topics/study`));
    expect(patch.request.body.items[0]).toEqual({ id: 't', expectedMinutes: null, expectedYieldWeight: 3, estimatedMinutes: 90, yieldWeight: 4 });
    patch.flush({ changed: 0, skipped: [{ id: 't', otherId: null, reason: 'Konu bu arada değişti; yeniden açın.' }], changeSet: null });
    expect(conflicts).toEqual(['t']);
    api.reviewMappings([{ topicId: 't', outcomeId: 'o' }], 'reject', 'Yanlış eşleşme').subscribe();
    expect(http.expectOne(r => r.url.endsWith(`${root}/links/review`)).request.body.decision).toBe('reject');
    api.deleteMapping({ topicId: 't', outcomeId: 'o' }, 'Yanlış eşleşme').subscribe();
    const removal = http.expectOne(r => r.url.endsWith(`${root}/links/review`));
    expect(removal.request.body).toEqual({ items: [{ topicId: 't', outcomeId: 'o' }], decision: 'reject', reason: 'Yanlış eşleşme' });
    http.expectNone(r => r.method === 'DELETE'); http.verify();
  });
  it('omits empty quality filters, maps the lessons and reads the pending count from totalCount', () => {
    const { api, http } = setup(); let count = 0; let lesson = '';
    api.quality({ examCode: 'AYT', lessonId: '', issue: 'noMinutes', page: 1, pageSize: 50 }).subscribe(r => lesson = r.byLesson[0].lessonName);
    const q = http.expectOne(r => r.url.endsWith(`${root}/quality`));
    expect(q.request.params.has('lessonId')).toBe(false); expect(q.request.params.get('issue')).toBe('noMinutes');
    q.flush({ counts: {}, lessons: [{ lessonId: 'l', lessonName: 'Tarih (AYT)', examCode: 'AYT', counts: {} }], items: [], totalCount: 0 });
    expect(lesson).toBe('Tarih (AYT)');
    api.pendingCount().subscribe(x => count = x);
    http.expectOne(r => r.url.endsWith(`${root}/links`) && r.params.get('status') === 'pending').flush({ items: [], totalCount: 206 });
    expect(count).toBe(206);
  });
  it('splits large selections into request-sized chunks', () => {
    expect(chunk(Array.from({ length: 1201 }, (_, i) => i), 500).map(x => x.length)).toEqual([500, 500, 201]);
  });
  it('maps codes to Turkish labels and never shows a raw code', () => {
    expect(label(CONFIDENCE_LABELS, 'Medium')).toBe('Orta');
    expect(sourceLabel('coaching-catalog-km3')).toContain('Koçluk kataloğu');
    expect(sourceLabel('some-new-import')).toBe('Diğer kaynak');
    expect(examLabel('OABT_TURKCE', [{ code: 'OABT_TURKCE', name: 'ÖABT · Türkçe Öğretmenliği' }])).toBe('ÖABT, Türkçe Öğretmenliği');
    expect(examLabel('YOKDIL')).toBe('YÖKDİL');
  });
});
