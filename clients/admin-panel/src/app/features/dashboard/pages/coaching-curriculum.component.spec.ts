import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { CoachingCurriculumComponent } from './coaching-curriculum.component';

// ADR-003 A4b: curriculum versions and their lessons are read and written in the curriculum service.
describe('Coaching curriculum administration', () => {
  const versions = '/api/curriculum/v1/management/versions';
  const lessons = (r: { url: string; params: { get(name: string): string | null } }) =>
    r.url === '/api/curriculum/v1/management/children' && r.params.get('kind') === 'lessons';
  const page = (items: unknown[], total = items.length) => ({ items, total, page: 1, pageSize: 25 });
  function setup() {
    TestBed.configureTestingModule({ imports: [CoachingCurriculumComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(CoachingCurriculumComponent); fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(versions).flush([]);
    http.expectOne(lessons).flush(page([], 60));
    return { fixture, http, c: fixture.componentInstance };
  }
  it('loads version metadata and creates a draft with selected lessons and a reason', () => {
    TestBed.configureTestingModule({ imports: [CoachingCurriculumComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(CoachingCurriculumComponent); fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(versions).flush([]);
    http.expectOne(lessons).flush(page([{ kind: 'lessons', id: 'lesson', name: 'Matematik', curriculumVersionId: null, mappings: [] }]));
    const c = fixture.componentInstance; c.code = 'test'; c.name = 'Test'; c.versionLabel = 'v1'; c.source = 'Örnek kaynak'; c.reason = 'Test programı oluştur'; c.selected = ['lesson'];
    c.create();
    const request = http.expectOne(versions);
    expect(request.request.method).toBe('POST'); expect(request.request.body.lessonIds).toEqual(['lesson']);
    request.flush({ id: 'version', fingerprint: 'f', isPublished: false });
    http.expectOne(versions).flush([]);
    http.expectOne(lessons).flush(page([]));
    http.verify();
  });
  it('preserves inputs and selections after a create failure', () => {
    const { c, http } = setup(); c.code = 'keep'; c.reason = 'Test gerekçesi'; c.selected = ['lesson'];
    c.create(); c.create();
    http.expectOne(versions).flush({ message: 'Program değişti' }, { status: 409, statusText: 'Conflict' });
    expect(c.code).toBe('keep'); expect(c.selected).toEqual(['lesson']); expect(c.error()).toBe('Program değişti'); expect(c.saving()).toBe(false); http.verify();
  });
  it('publishes the exact reviewed version with the fingerprint it showed and refreshes after success', () => {
    const { c, http } = setup(); c.reason = 'Yayın gerekçesi';
    c.publish({ id: 'version', fingerprint: 'shown', isPublished: false } as never);
    const request = http.expectOne(`${versions}/version/publication`);
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({ fingerprint: 'shown', isPublished: true, reason: 'Yayın gerekçesi' }); request.flush({});
    http.expectOne(versions).flush([]);
    http.expectOne(lessons).flush(page([])); http.verify();
  });
  it('loads paginated lesson choices while retaining choices from other pages', () => {
    const { c, http } = setup(); c.toggle('lesson'); c.search = 'Matematik'; c.loadLessons(2);
    const request = http.expectOne(lessons);
    expect(request.request.params.get('page')).toBe('2'); expect(request.request.params.get('search')).toBe('Matematik');
    request.flush(page([], 60)); expect(c.selected).toEqual(['lesson']); expect(c.page).toBe(2);
    c.toggle('lesson'); expect(c.selected).toEqual([]);
    c.loadLessons(3); http.expectOne(lessons).flush({}, { status: 503, statusText: 'Unavailable' });
    expect(c.error()).toContain('Ders seçenekleri'); http.verify();
  });
  it('does not write without a reason or selected lessons and exposes reload failure', () => {
    const { c, http } = setup(); c.create(); c.publish({ id: 'version' } as never); http.expectNone(versions);
    c.load(); http.expectOne(versions).flush({}, { status: 503, statusText: 'Unavailable' });
    const cancelled = http.match(lessons); expect(cancelled).toHaveLength(1);
    expect(c.ready()).toBe(false); expect(c.error()).toContain('yüklenemedi'); http.verify();
  });
});
