import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CoachingCurriculumImportComponent } from './coaching-curriculum-import';

describe('CoachingCurriculumImportComponent', () => {
  const count = (n: number, c: number, u: number) => ({ new: n, changed: c, unchanged: u });
  const preview = (issues: { path: string; message: string }[] = []) => ({
    fingerprint: 'abc', source: 'meb-2026', lessons: count(1, 0, 0), units: count(1, 0, 0), topics: count(2, 1, 0), issues,
    changes: [{ kind: 'topic', path: 'Matematik / Ü / K', action: 'Changed', before: 'K · 1', after: 'K2 · 1' }], totalChanges: 5, canApply: !issues.length
  });

  function setup() {
    TestBed.configureTestingModule({ imports: [CoachingCurriculumImportComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(CoachingCurriculumImportComponent); fixture.detectChanges();
    return { fixture, http: TestBed.inject(HttpTestingController) };
  }
  const file = (text: string) => ({ target: { files: [new File([text], 'paket.json', { type: 'application/json' })] } }) as unknown as Event;

  it('previews a file, then applies it with the preview fingerprint and a reason', async () => {
    const { fixture, http } = setup();
    const pkg = { format: 'curriculum-tree/v1', source: 'meb-2026', lessons: [] };
    await fixture.componentInstance.pick(file(JSON.stringify(pkg)));
    const previewRequest = http.expectOne(r => r.url.endsWith('/imports/preview'));
    expect(previewRequest.request.body).toEqual(pkg);
    previewRequest.flush(preview());
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Değişti');
    expect(fixture.nativeElement.textContent).toContain('5 değişikliği aktar');

    fixture.componentInstance.reason = 'MEB 2026 ders listesi';
    fixture.componentInstance.apply();
    const apply = http.expectOne(r => r.url.endsWith('/imports/apply'));
    expect(apply.request.body).toEqual({ package: pkg, fingerprint: 'abc', reason: 'MEB 2026 ders listesi' });
    apply.flush({ applied: preview(), changeSet: 41 });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('#41');
  });

  it('shows the problems and never offers to apply; a stale preview asks for a new one', async () => {
    const { fixture, http } = setup();
    await fixture.componentInstance.pick(file('{"format":"curriculum-tree/v1"}'));
    http.expectOne(r => r.url.endsWith('/imports/preview')).flush(preview([{ path: 'lessons[0].examCode', message: 'Sınav yok.' }]));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role=alert]').textContent).toContain('lessons[0].examCode');
    expect(fixture.nativeElement.querySelector('form')).toBeNull();

    await fixture.componentInstance.pick(file('{"format":"curriculum-tree/v1"}'));
    http.expectOne(r => r.url.endsWith('/imports/preview')).flush(preview());
    fixture.componentInstance.reason = 'Yeniden deneme';
    fixture.componentInstance.apply();
    http.expectOne(r => r.url.endsWith('/imports/apply')).flush({ detail: 'x' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('önizlemeden sonra değişti');
  });

  it('refuses a file that is not JSON without calling the service', async () => {
    const { fixture, http } = setup();
    await fixture.componentInstance.pick(file('not json'));
    http.expectNone(r => r.url.endsWith('/imports/preview'));
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('geçerli bir JSON değil');
  });
});
