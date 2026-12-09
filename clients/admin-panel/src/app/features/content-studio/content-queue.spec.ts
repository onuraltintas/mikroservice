import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { ContentQueuePage } from './content-queue.page';

// ADR-004 L4.3: the editors close a student's report with a note.
describe('ContentQueuePage', () => {
  const reportsUrl = '/api/learning/v1/editor/reports';
  const suggestionsUrl = '/api/content/v1/suggestions';
  const report = { id: 'r1', contentId: 'c1', versionNo: 2, reason: 'Hatalı bilgi', note: 'Örnek yanlış.', status: 'Open', createdAt: '2026-12-09T09:00:00Z', closedAt: null, resolution: null };
  const suggestion = { id: 'c9', title: 'Öğretmen özeti', type: 'Lesson', publishedVersionNo: 1, ownerType: 'Teacher', libraryName: 'Öğretmen kütüphanesi', suggestedAt: '2026-12-09T10:00:00Z' };
  const paged = <T>(items: T[], total = items.length, page = 1) => ({ items, total, page, pageSize: 20 });

  function open() {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(ContentQueuePage);
    fixture.detectChanges();
    const get = (url: string, match: Record<string, string | null> = {}) => http.expectOne(request => request.method === 'GET' && request.url === url
      && Object.entries(match).every(([key, value]) => request.params.get(key) === value));
    return { http, fixture, c: fixture.componentInstance, get, root: fixture.nativeElement as HTMLElement };
  }

  it('lists reports and suggestions a page at a time and closes a report', () => {
    const { http, fixture, c, get, root } = open();
    get(reportsUrl, { page: '1', pageSize: '20', closed: null }).flush(paged([report], 41));
    get(suggestionsUrl, { page: '1' }).flush(paged([suggestion]));
    fixture.detectChanges();
    expect(root.textContent).toContain('Örnek yanlış.');
    expect(root.textContent).toContain('Öğretmen özeti');
    expect(root.textContent).toContain('Ders sayfası');
    expect(root.textContent).toContain('1–20 / 41 kayıt, sayfa 1 / 3');
    expect(root.textContent).toContain('1–1 / 1 kayıt');
    c.notes['r1'] = 'Düzeltildi.';
    (root.querySelector('tbody button') as HTMLButtonElement).click();
    const close = http.expectOne(`${reportsUrl}/r1/close`);
    expect(close.request.body).toEqual({ resolution: 'Düzeltildi.' });
    close.flush({});
    get(reportsUrl, { page: '1' }).flush(paged([]));
    fixture.detectChanges();
    expect(root.textContent).toContain('Açık bildirim yok.');
    http.verify();
  });

  it('narrows both lists and shows closed reports with what was done', async () => {
    const { http, fixture, c, get, root } = open();
    get(reportsUrl).flush(paged([report], 41));
    get(suggestionsUrl).flush(paged([suggestion], 25));
    c.loadReports(3); get(reportsUrl, { page: '3' }).flush(paged([report], 41, 3));
    c.reason.set('Hatalı bilgi'); c.reportSearch.set(' örnek '); c.later(c.reports1);
    http.expectNone(reportsUrl);
    await new Promise(resolve => setTimeout(resolve, 350));
    get(reportsUrl, { page: '1', reason: 'Hatalı bilgi', search: 'örnek' }).flush(paged([]));
    fixture.detectChanges();
    expect(root.textContent).toContain('Bu süzgeçlere uyan bildirim yok.');
    c.clearReports(); get(reportsUrl, { reason: null, search: null }).flush(paged([report]));

    c.closed.set(true); c.loadReports(1);
    get(reportsUrl, { closed: 'true' }).flush(paged([{ ...report, status: 'Closed', closedAt: '2026-12-09T12:00:00Z', resolution: 'Örnek düzeltildi.' }]));
    fixture.detectChanges();
    expect(root.textContent).toContain('Örnek düzeltildi.');
    expect(root.querySelector('tbody input')).toBeNull();

    c.owner.set('Institution'); c.type.set('Question'); c.suggestionSearch.set('kesir'); c.loadSuggestions(1);
    get(suggestionsUrl, { page: '1', ownerType: 'Institution', type: 'Question', search: 'kesir' }).flush(paged([]));
    fixture.detectChanges();
    expect(root.textContent).toContain('Bu süzgeçlere uyan öneri yok.');
    c.clearSuggestions(); get(suggestionsUrl, { ownerType: null, type: null, search: null }).flush(paged([suggestion], 25));
    http.verify();
  });
});
