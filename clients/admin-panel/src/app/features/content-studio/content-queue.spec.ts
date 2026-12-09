import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { ContentQueuePage } from './content-queue.page';

// ADR-004 L4.3: the editors close a student's report with a note.
describe('ContentQueuePage', () => {
  it('lists reports and suggestions and closes a report', () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(ContentQueuePage);
    fixture.detectChanges();
    http.expectOne('/api/learning/v1/editor/reports').flush([{ id: 'r1', contentId: 'c1', versionNo: 2, reason: 'Hatalı bilgi', note: 'Örnek yanlış.',
      status: 'Open', createdAt: '2026-12-09T09:00:00Z', closedAt: null, resolution: null }]);
    http.expectOne('/api/content/v1/suggestions').flush([{ id: 'c9', title: 'Öğretmen özeti', type: 'Lesson', publishedVersionNo: 1, ownerType: 'Teacher',
      libraryName: 'Öğretmen kütüphanesi', suggestedAt: '2026-12-09T10:00:00Z' }]);
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.textContent).toContain('Örnek yanlış.');
    expect(root.textContent).toContain('Öğretmen özeti');
    fixture.componentInstance.notes['r1'] = 'Düzeltildi.';
    (root.querySelector('tbody button') as HTMLButtonElement).click();
    const close = http.expectOne('/api/learning/v1/editor/reports/r1/close');
    expect(close.request.body).toEqual({ resolution: 'Düzeltildi.' });
    close.flush({});
    fixture.detectChanges();
    expect(root.textContent).toContain('Açık bildirim yok.');
    http.verify();
  });
});
