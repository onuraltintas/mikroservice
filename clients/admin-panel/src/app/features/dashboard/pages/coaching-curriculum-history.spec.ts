import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CoachingCurriculumHistoryComponent } from './coaching-curriculum-history';

describe('CoachingCurriculumHistoryComponent', () => {
  const set = (sequence: number, upserts: Record<string, number>, deletes: Record<string, number> = {}) =>
    ({ sequence, publishedAt: '2026-12-09T10:00:00Z', publishedBy: null, summary: `Paket ${sequence}`, kind: 'changes', upserts, deletes });

  function setup() {
    TestBed.configureTestingModule({ imports: [CoachingCurriculumHistoryComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(CoachingCurriculumHistoryComponent); fixture.detectChanges();
    return { fixture, http: TestBed.inject(HttpTestingController) };
  }

  it('lists change sets newest first with Turkish counts and opens the rows of one', () => {
    const { fixture, http } = setup();
    const first = http.expectOne(r => r.url.endsWith('/curriculum/v1/management/change-sets'));
    expect(first.request.params.get('page')).toBe('1');
    first.flush({ items: [set(12, { topics: 3, lessons: 1 }, { topicOutcomes: 2 }), set(11, {})], total: 2, page: 1, pageSize: 25 });
    fixture.detectChanges();
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('#12');
    expect(text).toContain('3 konular, 1 dersler, 2 bağlantı kaldırıldı');

    (fixture.nativeElement.querySelector('button.set') as HTMLButtonElement).click();
    http.expectOne(r => r.url.endsWith('/change-sets/12')).flush({ summary: set(12, { topics: 3 }), truncated: false,
      rows: [{ list: 'topics', action: 'Upsert', key: 'a', name: 'EBOB ve EKOK', isActive: false }] });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('table').textContent).toContain('EBOB ve EKOK');
    expect(fixture.nativeElement.querySelector('table').textContent).toContain('Pasif');
  });

  it('filters by list and search and pages', () => {
    const { fixture, http } = setup();
    http.expectOne(r => r.url.endsWith('/change-sets')).flush({ items: [set(30, { units: 1 })], total: 60, page: 1, pageSize: 25 });
    fixture.detectChanges();
    const component = fixture.componentInstance;
    component.search = ' aktarım '; component.list = 'units'; component.load(2);
    const request = http.expectOne(r => r.url.endsWith('/change-sets'));
    expect([request.request.params.get('search'), request.request.params.get('list'), request.request.params.get('page')]).toEqual(['aktarım', 'units', '2']);
    request.flush({ items: [], total: 60, page: 2, pageSize: 25 });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('2 / 3');
    expect(fixture.nativeElement.textContent).toContain('Bu ölçütlere uyan değişiklik yok.');
  });
});
