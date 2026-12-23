import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { ResultPage } from './pages/result.page';

const tick = () => new Promise(resolve => setTimeout(resolve, 20));

// 11.12.2026 live test: the result page showed only the images' alternative text.
describe('Test sonucu', () => {
  it('shows the question images with the links that come with the result', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([])] });
    const fixture = TestBed.createComponent(ResultPage);
    fixture.componentRef.setInput('id', 's1');
    fixture.detectChanges();
    const stem = { type: 'doc', content: [{ type: 'paragraph', content: [{ type: 'text', text: 'Renk?' }] },
      { type: 'image', attrs: { assetId: 'a1', alt: 'Mavi kutu' } }] };
    const solution = { schemaVersion: 1, stem, parts: [{ id: 'p1', interaction: { type: 'choice', choices: [{ id: 'A', content: { type: 'doc', content: [] } }], correct: 'A' } }] };
    TestBed.inject(HttpTestingController).expectOne('/api/learning/v1/tests/s1/result').flush({
      id: 's1', topicId: 't1', kind: 'Practice', startedAt: '', submittedAt: '', score: 1, max: 1, percent: 1, correct: 1, wrong: 0, empty: 0, net: 1,
      needsManual: false, questions: [{ index: 1, contentId: 'c1', versionNo: 1, outcome: 'Correct', score: 1, max: 1, response: { parts: { p1: 'A' } },
        solution, flagged: false, media: [{ assetId: 'a1', kind: 'file', url: 'https://sandbox.example.test/a1.png', mediaType: 'image/png', expiresAt: '' }] }]
    });
    fixture.detectChanges(); await tick(); fixture.detectChanges(); await tick(); fixture.detectChanges();
    const sources = [...(fixture.nativeElement as HTMLElement).querySelectorAll('img')].map(img => img.getAttribute('src'));
    expect(sources.length).toBeGreaterThan(0);
    expect(sources.every(src => src === 'https://sandbox.example.test/a1.png')).toBe(true);
  });
});
