import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { renderDoc } from './rich-text';
import { InteractionEditorComponent, newInteraction } from './interaction-editor';
import { ContentEditorPage } from './content-editor.page';
import { ContentItemsPage } from './content-items.page';
import { ContentNewPage, newQuestionBody } from './content-new.page';
import { ContentItem, ContentStudioService, emptyClassification } from './content-studio.service';

const doc = (text: string) => ({ type: 'doc', content: [{ type: 'paragraph', content: [{ type: 'text', text }] }] });
const me = (over: Partial<{ canAuthor: boolean; canReview: boolean; canPublish: boolean }> = {}) =>
  ({ canAuthor: true, canReview: false, canPublish: false, canManageLibraries: false, ...over });

function version(status = 'Draft', over: Record<string, unknown> = {}) {
  return { versionNo: 1, schemaVersion: 1, status, contentHash: 'h', createdBy: 'u', createdAt: '2026-12-09T10:00:00Z', updatedAt: null, publishedAt: null,
    publishedBy: null, lastEditedBy: null, submittedBy: null, submittedAt: null, reviewedBy: null, reviewedAt: null, reviewNote: null, ...over };
}
function item(status = 'Draft', body: Record<string, unknown> = newQuestionBody('single'), over: Partial<ContentItem> = {}): ContentItem {
  const v = version(status) as ContentItem['versions'][number];
  return { id: 'i1', libraryId: 'lib', type: 'Question', title: 'Kesirler 1', sourceKind: 'Original', sourceUrl: null, license: 'eduivme', createdBy: 'u',
    createdAt: v.createdAt, updatedAt: null, revision: 3, publishedVersionNo: null, isRetired: false, versions: [v],
    working: { contentItemId: 'i1', version: v, body }, reviewIssues: [{ level: 'Completeness', path: '$.stem', code: 'Question.StemEmpty', message: 'Soru kökü boş.' }],
    classification: { classification: emptyClassification(), lesson: null, unit: null, topic: null, outcomes: [], curriculumUnavailable: false }, ...over };
}

describe('İçerik Stüdyosu', () => {
  afterEach(() => localStorage.clear());

  describe('rich text rendering', () => {
    it('escapes every text and renders formulas, marks and premise lists', () => {
      const html = renderDoc({ type: 'doc', content: [
        { type: 'paragraph', content: [{ type: 'text', text: '<b>x</b>', marks: [{ type: 'bold' }] }, { type: 'inlineMath', attrs: { latex: '\\frac{1}{2}' } }] },
        { type: 'premiseList', content: [{ type: 'listItem', content: [{ type: 'paragraph', content: [{ type: 'text', text: 'I' }] }] }] },
        { type: 'image', attrs: { assetId: 'a"1', alt: 'Bir "şekil"', width: 50 } }
      ] });
      expect(html).toContain('<strong>&lt;b&gt;x&lt;/b&gt;</strong>');
      expect(html).not.toContain('<b>x</b>');
      expect(html).toContain('class="katex"');
      expect(html).toContain('premise-list');
      expect(html).toContain('data-asset-id="a&quot;1"');
      expect(html).toContain('alt="Bir &quot;şekil&quot;"');
    });
  });

  describe('interaction editor', () => {
    function setup(value = newInteraction('single')) {
      TestBed.configureTestingModule({ imports: [InteractionEditorComponent] });
      const fixture = TestBed.createComponent(InteractionEditorComponent);
      fixture.componentRef.setInput('value', value);
      const emitted: Record<string, unknown>[] = [];
      fixture.componentInstance.changed.subscribe(x => emitted.push(x));
      fixture.detectChanges();
      return { fixture, emitted };
    }

    it('adds the next free letter and drops the correct answer of a removed choice', () => {
      const { fixture, emitted } = setup({ ...newInteraction('single'), correct: 'B' });
      fixture.componentInstance.addItem('choices');
      expect((emitted[0]['choices'] as { id: string }[]).map(c => c.id)).toEqual(['A', 'B', 'C', 'D', 'E']);
      fixture.componentInstance.removeItem('choices', 1);
      expect(emitted[1]['correct']).toBeNull();
      expect((emitted[1]['choices'] as { id: string }[]).map(c => c.id)).toEqual(['A', 'C', 'D']);
    });

    it('keeps the multiple-choice answers and the true/false table answers in step with their lists', () => {
      const multi = setup({ ...newInteraction('multiple'), correct: ['A', 'C'] });
      multi.fixture.componentInstance.toggleCorrect('A');
      expect(multi.emitted[0]['correct']).toEqual(['C']);
      TestBed.resetTestingModule();
      const table = setup({ ...newInteraction('trueFalseTable'), correct: { s1: true } });
      table.fixture.componentInstance.setTableAnswer('s2', false);
      expect(table.emitted[0]['correct']).toEqual({ s1: true, s2: false });
      table.fixture.componentInstance.removeItem('statements', 0);
      expect(table.emitted[1]['correct']).toEqual({});
    });

    it('takes the JSON of a type without a form only when it parses and keeps its type', () => {
      const { fixture, emitted } = setup(newInteraction('match'));
      fixture.componentInstance.setJson('{ "type": "order" }');
      expect(emitted.length).toBe(0);
      expect(fixture.componentInstance.jsonError()).toContain('"type": "match"');
      fixture.componentInstance.setJson('{ "type": "match", "left": [] }');
      expect(emitted[0]).toEqual({ type: 'match', left: [] });
    });
  });

  describe('list', () => {
    it('reads the filters from the address and lists questions', () => {
      TestBed.configureTestingModule({
        imports: [ContentItemsPage],
        providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
          { provide: ActivatedRoute, useValue: { queryParamMap: new BehaviorSubject(convertToParamMap({ q: 'kesir', status: 'InReview', page: '2' })) } }]
      });
      const fixture = TestBed.createComponent(ContentItemsPage); fixture.detectChanges();
      const http = TestBed.inject(HttpTestingController);
      http.expectOne(r => r.url.endsWith('/content/v1/me')).flush(me());
      http.expectOne(r => r.url.endsWith('/content/v1/libraries')).flush([]);
      const list = http.expectOne(r => r.url.endsWith('/content/v1/items'));
      expect(list.request.params.get('search')).toBe('kesir');
      expect(list.request.params.get('status')).toBe('InReview');
      expect(list.request.params.get('page')).toBe('2');
      expect(list.request.params.get('type')).toBe('Question');
      list.flush({ total: 51, page: 2, pageSize: 50, items: [{ id: 'i1', libraryId: 'lib', type: 'Question', title: 'Kesirler 1', revision: 1, latestVersionNo: 2,
        latestStatus: 'InReview', publishedVersionNo: 1, isRetired: false, createdAt: '2026-12-09T10:00:00Z', updatedAt: null, grade: 5, lessonId: 'l',
        topicId: null, primaryOutcomeId: null, difficulty: 3, lessonName: 'Matematik', topicPath: 'Kesirler', primaryOutcomeCode: 'M.5.1.2.1' }] });
      fixture.detectChanges();
      const text = fixture.nativeElement.textContent;
      expect(text).toContain('Kesirler 1');
      expect(text).toContain('İncelemede');
      expect(text).toContain('M.5.1.2.1');
      expect(text).toContain('Sayfa 2 / 2');
      expect(text).toContain('Yeni soru');
    });
  });

  describe('new shared text', () => {
    it('creates a stimulus body when opened for a shared text', () => {
      TestBed.configureTestingModule({ imports: [ContentNewPage], providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap({ tur: 'ortak-metin' }) } } }] });
      const fixture = TestBed.createComponent(ContentNewPage); fixture.detectChanges();
      const http = TestBed.inject(HttpTestingController);
      http.expectOne(r => r.url.endsWith('/content/v1/libraries')).flush([{ id: 'lib', code: 'ortak', name: 'Ortak', ownerType: 'Platform', isActive: true }]);
      http.match(r => r.url.includes('/curriculum/')).forEach(r => r.flush([]));
      expect(fixture.nativeElement.textContent).toContain('Yeni ortak metin');
      const page = fixture.componentInstance;
      page.title = 'Pasta metni'; page.classification.set({ ...emptyClassification(), lessonId: 'l1' });
      page.create();
      const create = http.expectOne(r => r.method === 'POST' && r.url.endsWith('/content/v1/items'));
      expect(create.request.body.type).toBe('Stimulus');
      expect(create.request.body.body).toEqual({ content: { type: 'doc', content: [] }, lineNumbers: false });
    });
  });

  describe('AI drafts', () => {
    it('drafts with the chosen place and saves a picked draft as an ordinary draft', () => {
      TestBed.configureTestingModule({ imports: [ContentNewPage], providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
      const fixture = TestBed.createComponent(ContentNewPage); fixture.detectChanges();
      const http = TestBed.inject(HttpTestingController);
      http.expectOne(r => r.url.endsWith('/ai/status')).flush({ enabled: true });
      http.expectOne(r => r.url.endsWith('/content/v1/libraries')).flush([{ id: 'lib', code: 'ortak', name: 'Ortak', ownerType: 'Platform', isActive: true }]);
      http.match(r => r.url.includes('/curriculum/')).forEach(r => r.flush([]));
      const page = fixture.componentInstance;
      page.classification.set({ ...emptyClassification(), lessonId: 'l1', outcomes: [{ nodeId: 'o1', role: 'Primary' }], difficulty: 3 });
      // ADR-005: the author sees where, how long and how much before asking, and may choose the place for this request.
      http.expectOne(r => r.url.endsWith('/ai/question-drafts/estimate') && !r.params.has('route')).flush({ queueAhead: 0, seconds: null, cost: null, model: 'Yerel', hosting: 'SelfHosted' });
      page.aiRoute = 'Api'; page.estimateAi();
      http.expectOne(r => r.url.endsWith('/ai/question-drafts/estimate') && r.params.get('route') === 'Api').flush({ queueAhead: 2, seconds: 16, cost: 1.5, model: 'Claude', hosting: 'Cloud' });
      page.draftWithAi();
      const ask = http.expectOne(r => r.url.endsWith('/ai/question-drafts'));
      expect(ask.request.body).toEqual(expect.objectContaining({ lessonId: 'l1', outcomeIds: ['o1'], type: 'single', count: 3, difficulty: 3, route: 'Api' }));
      ask.flush({ model: 'Claude', hosting: 'Cloud', drafts: [{ title: 'Kesir', body: newQuestionBody('single'), issues: ['Doğru şık seçilmemiş.'] }] });
      fixture.detectChanges();
      expect(fixture.nativeElement.textContent).toContain('Tahmini süre 16 sn');
      expect(fixture.nativeElement.textContent).toContain('Yazan: Claude (bulut API).');
      expect(fixture.nativeElement.textContent).toContain('Doğru şık seçilmemiş.');
      page.createFromDraft(page.aiDrafts()[0]);
      const create = http.expectOne(r => r.method === 'POST' && r.url.endsWith('/content/v1/items'));
      expect(create.request.body.title).toBe('YZ taslağı: Kesir');
    });
  });

  describe('new question', () => {
    it('creates the question with its classification and an empty body of the chosen type', () => {
      TestBed.configureTestingModule({ imports: [ContentNewPage], providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
      const fixture = TestBed.createComponent(ContentNewPage); fixture.detectChanges();
      const http = TestBed.inject(HttpTestingController);
      http.expectOne(r => r.url.endsWith('/content/v1/libraries')).flush([{ id: 'lib', code: 'ortak', name: 'Ortak', ownerType: 'Platform', isActive: true }]);
      http.match(r => r.url.includes('/curriculum/')).forEach(r => r.flush([]));
      const page = fixture.componentInstance;
      expect(page.libraryId).toBe('lib');
      page.title = 'Kesirler 1'; page.type = 'trueFalse';
      page.classification.set({ ...emptyClassification(), lessonId: 'l1' });
      page.create();
      const create = http.expectOne(r => r.method === 'POST' && r.url.endsWith('/content/v1/items'));
      expect(create.request.body.classification.lessonId).toBe('l1');
      expect(create.request.body.body.parts[0].interaction).toEqual({ type: 'trueFalse', correct: null });
    });
  });

  describe('editor', () => {
    function setup(who = me(), it = item()) {
      TestBed.configureTestingModule({
        imports: [ContentEditorPage],
        providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
          { provide: ActivatedRoute, useValue: { paramMap: new BehaviorSubject(convertToParamMap({ id: 'i1' })) } }]
      });
      const fixture = TestBed.createComponent(ContentEditorPage); fixture.detectChanges();
      const http = TestBed.inject(HttpTestingController);
      http.expectOne(r => r.url.endsWith('/content/v1/me')).flush(who);
      http.expectOne(r => r.url.endsWith('/content/v1/items/i1')).flush(it);
      fixture.detectChanges();
      return { fixture, http, page: fixture.componentInstance };
    }

    it('saves only with Kaydet, keeping unsaved changes in the browser until then', () => {
      const { fixture, http, page } = setup();
      page.patch({ stem: doc('3/4 kaç?') as never });
      expect(page.dirty()).toBe(true);
      expect(TestBed.inject(ContentStudioService).drafts.read('i1')?.body).toEqual(page.body());
      http.expectNone(r => r.url.includes('/draft'));
      page.save();
      const save = http.expectOne(r => r.method === 'PUT' && r.url.endsWith('/items/i1/draft'));
      expect(save.request.body.revision).toBe(3);
      expect(save.request.body.body.stem).toEqual(doc('3/4 kaç?'));
      save.flush(item('Draft', save.request.body.body, { revision: 4 }));
      fixture.detectChanges();
      expect(page.dirty()).toBe(false);
      expect(TestBed.inject(ContentStudioService).drafts.read('i1')).toBeNull();
      expect(fixture.nativeElement.textContent).toContain('Kaydedildi.');
    });

    it('offers back the changes a reload left behind', () => {
      localStorage.setItem('content-studio:draft:i1', JSON.stringify({ revision: 3, body: { ...newQuestionBody('single'), stem: doc('kalan') }, savedAt: '2026-12-09T09:00:00Z' }));
      const { fixture, page } = setup();
      expect(fixture.nativeElement.textContent).toContain('kaydedilmemiş değişiklikler var');
      page.restore();
      expect((page.body() as { stem: unknown }).stem).toEqual(doc('kalan'));
      expect(page.dirty()).toBe(true);
    });

    it('lists what is missing and offers the author only the actions of their role', () => {
      const { fixture, page } = setup();
      expect(fixture.nativeElement.textContent).toContain('Soru kökü boş.');
      expect(page.actions().map(a => a.action)).toEqual(['submit']);
    });

    it('lets a reviewer send back only with a note, and approve', () => {
      const { fixture, http, page } = setup(me({ canAuthor: false, canReview: true }), item('InReview'));
      expect(page.actions().map(a => a.action)).toEqual(['request-changes', 'approve']);
      expect(page.editable()).toBe(false);
      const back = Array.from(fixture.nativeElement.querySelectorAll('footer button') as NodeListOf<HTMLButtonElement>).find(b => b.textContent?.includes('Düzeltmeye'))!;
      expect(back.disabled).toBe(true);
      page.note = 'Şık C de doğru olabilir';
      page.act('request-changes');
      const call = http.expectOne(r => r.url.endsWith('/items/i1/actions/request-changes'));
      expect(call.request.body).toEqual({ revision: 3, note: 'Şık C de doğru olabilir' });
    });

    it('links a published shared text and computes a numeric answer from parameters', () => {
      const { http, page } = setup(me(), item('Draft', { ...newQuestionBody('numeric') }));
      page.findStimuli();
      const search = http.expectOne(r => r.url.endsWith('/content/v1/items') && r.params.get('type') === 'Stimulus');
      expect(search.request.params.get('status')).toBe('Published');
      search.flush({ total: 1, page: 1, pageSize: 20, items: [{ id: 's1', title: 'Pasta metni', publishedVersionNo: 2 }] });
      page.linkStimulus('s1', 'Pasta metni', 2);
      expect((page.body() as Record<string, unknown>)['stimulus']).toEqual({ contentId: 's1', versionNo: 2 });
      const preview = http.expectOne(r => r.url.endsWith('/items/s1/preview'));
      expect(preview.request.params.get('versionNo')).toBe('2');
      preview.flush({ contentItemId: 's1', versionNo: 2, type: 'Stimulus', title: 'Pasta metni', withAnswers: false, body: { content: doc('Pasta') }, assets: [] });
      expect(page.stimulusDoc()).toEqual(doc('Pasta'));
      page.addParameter(); page.addParameter();
      expect(page.parameterNames()).toEqual(['a', 'b']);
      page.removeParameter(0); page.removeParameter(0);
      expect((page.body() as Record<string, unknown>)['parameters']).toBeUndefined();
    });

    it('shows each rule the server turned down', () => {
      const { fixture, http, page } = setup();
      page.patch({ stem: doc('x') as never });
      page.save();
      http.expectOne(r => r.url.endsWith('/draft')).flush({ success: false, message: 'İçerik kurallara uymuyor.',
        issues: [{ level: 'Structure', path: '$.parts[0].interaction.choices[0].id', code: 'Question.ItemId', message: 'Kimlik geçersiz.' }] },
        { status: 400, statusText: 'Bad Request' });
      fixture.detectChanges();
      const alert = fixture.nativeElement.querySelector('[role=alert]').textContent;
      expect(alert).toContain('İçerik kurallara uymuyor.');
      expect(alert).toContain('$.parts[0].interaction.choices[0].id');
      expect(page.dirty()).toBe(true);
    });
  });
});
