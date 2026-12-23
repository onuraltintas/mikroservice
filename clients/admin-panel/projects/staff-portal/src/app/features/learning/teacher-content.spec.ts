import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TeacherContentComponent, essayBody, lessonBody, questionBody, readBody } from './teacher-content.component';

// ADR-004 L4.2: İçeriklerim.
describe('İçeriklerim', () => {
  const base = '/api/content/v1/teacher';
  /** The answers section under the form asks for its own lists once it is rendered. */
  const answersChild = (http: HttpTestingController) => http.match(request => request.url.startsWith('/api/learning/v1/teacher/'))
    .forEach(request => request.flush(request.request.url.endsWith('/item-answers') ? { items: [], total: 0, page: 1, pageSize: 20 } : []));
  const listRequest = (request: { method: string; url: string }) => request.method === 'GET' && request.url === `${base}/items`;

  it('builds a single-answer question in the studio format', () => {
    const body = questionBody('1/2 + 1/4 = ?', ['3/4', '2/6'], 0, { assetId: 'a1', alt: 'Pasta' });
    expect(body.parts[0].interaction).toEqual(expect.objectContaining({ type: 'single', correct: 'c0' }));
    expect(body.stem.content).toContainEqual({ type: 'image', attrs: { assetId: 'a1', alt: 'Pasta', width: 100 } });
  });

  it('reads back what it writes: a question, an open-ended question and a lesson page', () => {
    const picture = { assetId: 'a1', alt: 'Pasta' };
    expect(readBody('Question', questionBody('Soru\n\nİkinci paragraf', ['3/4', '2/6', '1'], 2, picture)))
      .toEqual(expect.objectContaining({ kind: 'choice', text: 'Soru\n\nİkinci paragraf', choices: ['3/4', '2/6', '1'], correct: 2, picture }));
    expect(readBody('Question', essayBody('Açıkla.', 80))).toEqual(expect.objectContaining({ kind: 'essay', text: 'Açıkla.', maxWords: 80, picture: null }));
    const sections = [{ text: 'Paydalar eşitse paylar toplanır.', picture }, { text: '', picture: { assetId: 'a2', alt: 'Sayı doğrusu' } }, { text: 'Örnek: 1/4 + 2/4 = 3/4', picture: null }];
    const page = lessonBody('Toplarsın.', sections);
    expect(page.blocks.map(block => block.id)).toEqual(['b1', 'b2', 'b3']);
    expect(readBody('Lesson', page)).toEqual(expect.objectContaining({ kind: 'lesson', objectives: 'Toplarsın.', sections }));
    expect(lessonBody('', sections)).not.toHaveProperty('objectives');
    // More than one right choice: written as a "multiple" interaction and read back with every right choice.
    const many = questionBody('Hangileri asal?', ['2', '4', '5'], [2, 0]);
    expect(many.parts[0].interaction).toEqual(expect.objectContaining({ type: 'multiple', correct: ['c0', 'c2'], scoring: 'allOrNothing' }));
    expect(readBody('Question', many)).toEqual(expect.objectContaining({ kind: 'choice', multiple: true, corrects: [0, 2], choices: ['2', '4', '5'] }));
    // Bodies written in the studio with more than this form knows are not edited here.
    expect(readBody('Question', { stem: {}, parts: [{ interaction: { type: 'match' } }] })).toBeNull();
    expect(readBody('Lesson', { blocks: [{ type: 'content' }] })).toBeNull();
  });

  it('writes a lesson page of several parts, reorders them and needs no outcome', () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting()] });
    const c = TestBed.createComponent(TeacherContentComponent).componentInstance;
    c.form.kind = 'lesson'; c.title = 'Kesir özeti'; c.topicId.set('t1');
    expect(c.ready()).toBe(false);
    c.form.sections[0].text = 'İkinci';
    c.form.sections.push({ text: 'Birinci', picture: null }, { text: '', picture: { assetId: 'a1', alt: '' } });
    expect(c.ready()).toBe(false);
    c.form.sections[2].picture!.alt = 'Pasta dilimleri';
    expect(c.ready()).toBe(true);
    c.moveSection(1, -1); c.moveSection(0, -1);
    // A question with several right choices needs at least one marked.
    c.form = { ...c.form, kind: 'choice', text: 'Hangileri asal?', choices: ['2', '4'], multiple: true, corrects: [] }; c.outcomeId = 'o1';
    expect(c.ready()).toBe(false);
    c.toggleCorrect(1); c.toggleCorrect(0); c.toggleCorrect(1);
    expect([c.form.corrects, c.ready()]).toEqual([[0], true]);
    expect(c.form.sections.map(part => part.text)).toEqual(['Birinci', 'İkinci', '']);
  });

  it('searches the list by title, type and status a page at a time', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(TeacherContentComponent);
    const c = fixture.componentInstance;
    const row = (id: string) => ({ id, title: 'Kesir ' + id, type: 'Question', latestStatus: 'Draft', isRetired: false, publishedVersionNo: null, revision: 1 });
    http.expectOne(`${base}/library`).flush({ library: { id: 'l1', closedAt: null }, items: 45, maxItems: 500, bytes: 0, maxBytes: 314572800 });
    const first = http.expectOne(listRequest);
    expect([first.request.params.get('page'), first.request.params.get('pageSize'), first.request.params.has('search')]).toEqual(['1', '20', false]);
    first.flush({ items: [row('1')], total: 45, page: 1, pageSize: 20 });
    http.expectOne(`${base}/curriculum/lessons`).flush([]);
    fixture.detectChanges();
    answersChild(http);
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('1–20 / 45 kayıt, sayfa 1 / 3');

    c.loadItems(3);
    http.expectOne(request => listRequest(request) && request.params.get('page') === '3').flush({ items: [row('41')], total: 45, page: 3, pageSize: 20 });
    c.listType.set('Lesson'); c.listStatus.set('Published'); c.setListSearch(' ışık ');
    http.expectNone(listRequest);
    await new Promise(resolve => setTimeout(resolve, 350));
    const narrowed = http.expectOne(listRequest);
    expect(['page', 'search', 'type', 'status'].map(key => narrowed.request.params.get(key))).toEqual(['1', 'ışık', 'Lesson', 'Published']);
    narrowed.flush({ items: [], total: 0, page: 1, pageSize: 20 });
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Bu süzgeçlere uyan içerik yok.');
    c.clearList();
    const all = http.expectOne(listRequest);
    expect(all.request.params.keys().sort()).toEqual(['page', 'pageSize']);
    all.flush({ items: [row('1')], total: 45, page: 1, pageSize: 20 });
    http.verify();
  });

  it('edits a published question: a new draft, the body, the title and the place, then publishes', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(TeacherContentComponent);
    const row = { id: 'i1', title: 'Kesir 1', type: 'Question', latestStatus: 'Published', isRetired: false, publishedVersionNo: 1, revision: 4 };
    http.expectOne(`${base}/library`).flush({ library: { id: 'l1', closedAt: null }, items: 1, maxItems: 500, bytes: 0, maxBytes: 314572800 });
    http.expectOne(listRequest).flush({ items: [row], total: 1, page: 1, pageSize: 20 });
    http.expectOne(`${base}/curriculum/lessons`).flush([{ id: 'les', name: 'Matematik', grade: 8, examCode: 'LGS' }]);
    const c = fixture.componentInstance;
    const detail = (revision: number, status: string, title = 'Kesir 1') => ({ id: 'i1', type: 'Question', title, revision, publishedVersionNo: 1, isRetired: false,
      sourceKind: 'Original', sourceUrl: null, license: 'eduivme', working: { version: { status }, body: questionBody('1/2 + 1/4 = ?', ['3/4', '2/6'], 0) },
      classification: { classification: { lessonId: 'les', topicId: 't1', difficulty: 2, outcomes: [{ nodeId: 'o1', role: 'Primary' }] } } });
    const tick = () => new Promise(resolve => setTimeout(resolve));
    const opening = c.edit(row);
    http.expectOne(`${base}/items/i1`).flush(detail(4, 'Published'));
    await tick();
    http.expectOne(`${base}/curriculum/lessons/les/tree`).flush({ lesson: { id: 'les', name: 'Matematik', grade: 8, examCode: 'LGS' },
      units: [{ id: 'u1', name: 'Kesirler' }], topics: [{ id: 't1', unitId: 'u1', name: 'Toplama' }], outcomes: [{ id: 'o1', code: 'M.8.1', name: 'Toplar.', topicIds: ['t1'] }] });
    await opening;
    expect([c.title, c.form.text, c.form.choices, c.topicId(), c.outcomeId, c.difficulty]).toEqual(['Kesir 1', '1/2 + 1/4 = ?', ['3/4', '2/6'], 't1', 'o1', 2]);

    c.title = 'Kesir 1 (düzeltildi)'; c.form.choices = ['3/4', '2/6', '1/8'];
    const saving = c.save(true);
    http.expectOne(`${base}/items/i1/actions/new-draft`).flush(detail(5, 'Draft')); await tick();
    const draft = http.expectOne(`${base}/items/i1/draft`);
    expect(draft.request.body.revision).toBe(5);
    expect(draft.request.body.body.parts[0].interaction.choices.length).toBe(3);
    draft.flush(detail(6, 'Draft')); await tick();
    const details = http.expectOne(`${base}/items/i1/details`);
    expect(details.request.body).toEqual({ revision: 6, title: 'Kesir 1 (düzeltildi)', sourceKind: 'Original', sourceUrl: null, license: 'eduivme' });
    details.flush(detail(7, 'Draft', 'Kesir 1 (düzeltildi)')); await tick();
    http.expectOne(`${base}/items/i1/classification`).flush(detail(8, 'Draft', 'Kesir 1 (düzeltildi)')); await tick();
    const publish = http.expectOne(`${base}/items/i1/actions/publish`);
    expect(publish.request.body).toEqual({ revision: 8 });
    publish.flush(detail(11, 'Published')); await saving;
    http.expectOne(`${base}/library`).flush({ library: { id: 'l1', closedAt: null }, items: 1, maxItems: 500, bytes: 0, maxBytes: 314572800 });
    http.expectOne(listRequest).flush({ items: [row], total: 1, page: 1, pageSize: 20 });
    expect(c.editing()).toBeNull();
    expect(c.message()).toContain('Yayımlandı');
    answersChild(http);
    http.verify();
  });

  it('writes a question on a topic and outcome and publishes it', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(TeacherContentComponent);
    http.expectOne(`${base}/library`).flush({ library: { id: 'l1', closedAt: null }, items: 0, maxItems: 500, bytes: 0, maxBytes: 314572800 });
    http.expectOne(listRequest).flush({ items: [], total: 0, page: 1, pageSize: 20 });
    http.expectOne(`${base}/curriculum/lessons`).flush([{ id: 'les', name: 'Matematik', grade: 8, examCode: 'LGS' }]);
    const c = fixture.componentInstance;
    const opened = c.openLesson('les');
    http.expectOne(`${base}/curriculum/lessons/les/tree`).flush({ lesson: { id: 'les', name: 'Matematik', grade: 8, examCode: 'LGS' },
      units: [{ id: 'u1', name: 'Kesirler' }], topics: [{ id: 't1', unitId: 'u1', name: 'Toplama' }],
      outcomes: [{ id: 'o1', code: 'M.8.1', name: 'Toplar.', topicIds: ['t1'] }, { id: 'o2', code: 'M.8.2', name: 'Başka.', topicIds: ['t9'] }] });
    await opened;
    c.topicId.set('t1');
    expect(c.outcomes().map(o => o.id)).toEqual(['o1']);
    c.outcomeId = 'o1'; c.title = 'Kesir 1'; c.form.text = '1/2 + 1/4 = ?'; c.form.choices = ['3/4', '2/6']; c.form.correct = 0;
    expect(c.ready()).toBe(true);
    const saving = c.save(true);
    const created = http.expectOne(`${base}/items`);
    expect(created.request.body.classification).toEqual(expect.objectContaining({ lessonId: 'les', unitId: 'u1', topicId: 't1', examCodes: ['LGS'],
      outcomes: [{ nodeId: 'o1', role: 'Primary' }] }));
    created.flush({ id: 'i1', revision: 1, title: 'Kesir 1', type: 'Question', working: { version: { status: 'Draft' }, body: {} } });
    await new Promise(resolve => setTimeout(resolve));
    http.expectOne(`${base}/items/i1/actions/publish`).flush({});
    await saving;
    http.expectOne(`${base}/library`).flush({ library: { id: 'l1', closedAt: null }, items: 1, maxItems: 500, bytes: 0, maxBytes: 314572800 });
    http.expectOne(listRequest).flush({ items: [{ id: 'i1', title: 'Kesir 1', type: 'Question', latestStatus: 'Published', isRetired: false, publishedVersionNo: 1, revision: 4 }], total: 1, page: 1, pageSize: 20 });
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Yayında');
    expect(c.message()).toContain('Yayımlandı');
    answersChild(http);
    http.verify();
  });
});
