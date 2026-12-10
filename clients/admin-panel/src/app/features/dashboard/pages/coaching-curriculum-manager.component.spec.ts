import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController, TestRequest } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { CoachingCurriculumManagerComponent } from './coaching-curriculum-manager.component';
import { KM7A_REAL, KM7A_STUBS } from './coaching-km7a-embeds.testing';

/** ADR-003 A4b: "Müfredat Yönetimi" reads and writes only the curriculum service (api/curriculum/v1/management). */
describe('Coaching curriculum manager', () => {
  /** A4: an opened record asks Koçluk how many students use it (not what these tests look at). */
  const flushUsage = (http: HttpTestingController) => http.match(r => r.url.endsWith('/coaching-admin/curriculum-usage')).forEach(r => r.flush({ success: true, data: [] }));
  const root = '/curriculum/v1/management';
  const empty = { items: [], total: 0, page: 1, pageSize: 25 };
  const topic = { kind: 'topics', id: 'topic', name: 'Çarpanlar', path: 'Sayısal / Matematik / Sayılar / Çarpanlar', parentId: 'unit', parentKind: 'units', isActive: true,
    fingerprint: 'current', estimatedMinutes: 60, yieldWeight: 3, mappings: [] };
  const at = (path: string) => (r: { url: string }) => r.url.endsWith(root + path);
  const children = (kind?: string) => (r: { url: string; params: { get(name: string): string | null } }) =>
    r.url.endsWith(`${root}/children`) && (!kind || r.params.get('kind') === kind);
  function setup() {
    TestBed.configureTestingModule({ imports: [CoachingCurriculumManagerComponent], providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    TestBed.overrideComponent(CoachingCurriculumManagerComponent, { remove: { imports: KM7A_REAL }, add: { imports: KM7A_STUBS } });
    const fixture = TestBed.createComponent(CoachingCurriculumManagerComponent); fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    // The exam list and the filter bar's exams both come from the tree; the header shows the pending link count.
    http.match(children('exams')).forEach(r => r.flush(empty));
    http.expectOne(at('/links')).flush({ items: [], totalCount: 0 });
    return { fixture, http, c: fixture.componentInstance };
  }
  /** A topic opens with its node and the number of outcomes linked to it. */
  function openTopic(http: HttpTestingController, node: object = topic, id = 'topic') {
    http.expectOne(at(`/topics/${id}`)).flush(node);
    http.expectOne(r => children('outcomes')(r) && r.params.get('parentId') === id).flush({ ...empty, total: 2 });
  }
  const flushAll = (requests: TestRequest[], body: object) => requests.forEach(r => r.flush(body));

  it('shows separate catalog tabs with a direct exam create action and no lesson groups', () => {
    const { fixture, http } = setup(); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Dersler, konular ve kazanımlar');
    expect(fixture.nativeElement.textContent).toContain('Henüz kayıt yok');
    expect(fixture.nativeElement.querySelector('[role="tablist"]')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('[aria-label="Müfredat hiyerarşisi"]')).not.toBeNull();
    expect(fixture.nativeElement.querySelectorAll('[role="tab"]').length).toBeGreaterThanOrEqual(7);
    expect(fixture.nativeElement.querySelector('button[aria-label="Sınav türü ekle"]')).not.toBeNull();
    expect(fixture.nativeElement.textContent).not.toContain('Ders grupları'); flushUsage(http); http.verify();
  });
  it('never offers permanent deletion: records are deactivated and links rejected', () => {
    const { fixture, http, c } = setup(); c.select({ ...topic } as never); openTopic(http); fixture.detectChanges();
    const buttons = Array.from(fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>).map(x => x.textContent?.trim());
    expect(buttons).not.toContain('Kalıcı sil');
    expect(fixture.nativeElement.textContent).toContain('Müfredat kayıtları silinmez');
    expect(c.selected()?.topicOutcomeCount).toBe(2);
    http.expectNone(r => r.method === 'DELETE'); flushUsage(http); http.verify();
  });
  it('saves a new exam, then its sittings as calendar dates', async () => {
    const { fixture, http, c } = setup(); c.create('exams'); fixture.detectChanges(); await fixture.whenStable();
    expect(fixture.nativeElement.querySelector('app-exam-sessions-editor')).not.toBeNull();
    c.form.sessions = [{ id: null, date: '2027-03-28', label: '2027/1', applicationStart: '2027-02-03', applicationEnd: '2027-02-11' },
      { id: null, date: '2027-11-21', label: '2027/2', applicationStart: '', applicationEnd: '' }];
    c.form.name = 'Yabancı Dil Bilgisi Seviye Tespit Sınavı'; c.form.code = 'YDS'; c.form.reason = 'YDS oturumları'; c.save();
    const created = http.expectOne(r => r.method === 'POST' && r.url.endsWith(`${root}/exams`));
    expect(created.request.body.sessions).toBeUndefined();
    created.flush({ ...topic, kind: 'exams', id: 'yds', name: 'YDS', code: 'YDS', parentId: null, parentKind: null });
    const sessions = http.expectOne(r => r.method === 'PUT' && r.url.endsWith(`${root}/exams/yds/sessions`));
    expect(sessions.request.body).toEqual({ reason: 'YDS oturumları', sessions: [
      { id: null, date: '2027-03-28', label: '2027/1', applicationStart: '2027-02-03', applicationEnd: '2027-02-11' },
      { id: null, date: '2027-11-21', label: '2027/2', applicationStart: null, applicationEnd: null }] });
    sessions.flush({ message: 'Örnek çakışma' }, { status: 409, statusText: 'Conflict' });
    expect(c.error()).toBe('Örnek çakışma'); flushUsage(http); http.verify();
  });
  it('does not save an exam while the sessions editor reports invalid dates', () => {
    const { http, c } = setup(); c.create('exams'); c.sessionsValid.set(false);
    c.form.name = 'YDS'; c.form.code = 'YDS'; c.form.reason = 'YDS oturumları'; c.save(); http.expectNone(r => r.method === 'POST' && !r.url.endsWith('/curriculum-usage')); flushUsage(http); http.verify();
  });
  it('loads the sittings of an exam, removes one and keeps the others with their ids', () => {
    const { fixture, http, c } = setup();
    const exam = { kind: 'exams', id: 'yds', name: 'YDS', code: 'YDS', path: 'YDS', isActive: false, fingerprint: 'v1', mappings: [], parentId: null, parentKind: null };
    c.select({ ...exam } as never);
    http.expectOne(at('/exams/yds')).flush(exam);
    http.expectOne(at('/exams/yds/sessions')).flush({ examId: 'yds', examCode: 'YDS', sessions: [
      { id: 's1', date: '2027-03-28', label: '2027/1', applicationStart: '2027-02-03', applicationEnd: '2027-02-11' },
      { id: 's2', date: '2027-11-21', label: '2027/2', applicationStart: null, applicationEnd: null }] });
    fixture.detectChanges();
    expect(c.form.sessions.map(x => x.label)).toEqual(['2027/1', '2027/2']);
    c.form.sessions = c.form.sessions.slice(1); c.form.reason = 'Bahar oturumu iptal'; c.save();
    const saved = http.expectOne(r => r.method === 'PUT' && r.url.endsWith(`${root}/exams/yds`));
    expect(saved.request.body.fingerprint).toBe('v1');
    saved.flush(exam);
    const sessions = http.expectOne(r => r.method === 'PUT' && r.url.endsWith('/exams/yds/sessions'));
    expect(sessions.request.body.sessions).toEqual([{ id: 's2', date: '2027-11-21', label: '2027/2', applicationStart: null, applicationEnd: null }]);
    sessions.flush({ message: 'Çakışma' }, { status: 409, statusText: 'Conflict' }); flushUsage(http); http.verify();
  });
  it('saves a topic\'s minutes and exam weight with the topic itself (roadmap O7)', () => {
    const { fixture, http, c } = setup(); c.select({ ...topic } as never); openTopic(http, { ...topic, yieldWeight: 4 }); fixture.detectChanges();
    expect(c.form.yieldWeight).toBe(4);
    expect(fixture.nativeElement.querySelector('select[name="yieldWeight"]')).not.toBeNull();
    c.form.yieldWeight = 5; c.form.reason = 'Sınav ağırlığı'; c.save();
    const req = http.expectOne(r => r.method === 'PUT'); expect(req.request.url).toContain(`${root}/topics/topic`);
    expect(req.request.body.yieldWeight).toBe(5); expect(req.request.body.estimatedMinutes).toBe(60);
    req.flush({ message: 'Çakışma' }, { status: 409, statusText: 'Conflict' }); flushUsage(http); http.verify();
  });
  it('sends no study fields for a node that is not a topic', () => {
    const { http, c } = setup(); const unit = { ...topic, kind: 'units', id: 'unit', parentId: 'lesson', parentKind: 'lessons' };
    c.select({ ...unit } as never); http.expectOne(at('/units/unit')).flush(unit);
    c.form.name = 'Sayılar'; c.form.reason = 'Ad düzeltmesi'; c.save();
    const req = http.expectOne(r => r.method === 'PUT');
    expect(req.request.body.yieldWeight).toBeUndefined(); expect(req.request.body.estimatedMinutes).toBeUndefined();
    req.flush({ message: 'Çakışma' }, { status: 409, statusText: 'Conflict' }); flushUsage(http); http.verify();
  });
  it('retains entered values on conflict and shows the problem detail of the curriculum service', () => {
    const { fixture, http, c } = setup(); c.select({ ...topic } as never); openTopic(http);
    c.form.name = 'Yeni konu adı'; c.form.reason = 'Yazım düzeltmesi'; c.save();
    const req = http.expectOne(r => r.method === 'PUT'); expect(req.request.body.fingerprint).toBe('current');
    req.flush({ title: 'Conflict', detail: 'Kayıt değişmiş; yeniden açın.' }, { status: 409, statusText: 'Conflict' }); fixture.detectChanges();
    expect(c.form.name).toBe('Yeni konu adı'); expect(fixture.nativeElement.textContent).toContain('Kayıt değişmiş'); flushUsage(http); http.verify();
  });
  it('never submits a move without an explicit destination and review confirmation', () => {
    const { http, c } = setup(); c.select({ ...topic } as never); openTopic(http);
    c.move(); http.expectNone(r => r.method === 'POST' && !r.url.endsWith('/curriculum-usage'));
    c.destinationId = 'other-unit'; c.form.reason = 'Üniteyi düzelt'; c.move(); http.expectNone(r => r.method === 'POST' && !r.url.endsWith('/curriculum-usage')); flushUsage(http); http.verify();
  });
  it('moves with the fingerprint shown and the admin\'s copy choice', async () => {
    const { http, c } = setup(); c.select({ ...topic } as never); openTopic(http);
    c.destinations.set([{ ...topic, id: 'other-unit', kind: 'units', name: 'Sayılar 2' } as never]);
    c.destinationId = 'other-unit'; c.moveConfirmed = true; c.moveCopy = true; c.form.reason = 'Üniteyi düzelt';
    (c as unknown as { toaster: { confirm: () => Promise<boolean> } }).toaster.confirm = async () => true;
    await c.move();
    const req = http.expectOne(r => r.method === 'POST' && r.url.endsWith(`${root}/topics/topic/move`));
    expect(req.request.body).toEqual({ destinationId: 'other-unit', fingerprint: 'current', reason: 'Üniteyi düzelt', sourceTopicId: null, copy: true });
    req.flush({ message: 'Hedef pasif' }, { status: 400, statusText: 'Bad Request' }); flushUsage(http); http.verify();
  });
  it('prevents an in-flight detail response from replacing the next selected record', () => {
    const { http, c } = setup(); c.select({ ...topic } as never); const first = http.expectOne(at('/topics/topic'));
    c.select({ ...topic, id: 'other' } as never); openTopic(http, { ...topic, id: 'other', name: 'Üslü ifadeler' }, 'other');
    expect(first.cancelled).toBe(true); expect(http.match(r => r.params.get('parentId') === 'topic').every(r => r.cancelled)).toBe(true);
    expect(c.form.name).toBe('Üslü ifadeler'); flushUsage(http); http.verify();
  });
  it('creates a reviewed estimate, publishes the newest one and keeps the transaction busy until then', () => {
    const { http, c } = setup();
    const outcome = { ...topic, kind: 'outcomes', id: 'outcome', mappings: [{ topicId: 'topic', path: 'Matematik / Çarpanlar', status: 'approved', evidence: 'İncelendi' }] };
    c.select(outcome as never);
    http.expectOne(at('/outcomes/outcome')).flush(outcome); http.expectOne(at('/outcomes/outcome/estimates')).flush({ outcomeId: 'outcome', estimates: [] });
    http.match(at('/outcomes/outcome/topics')).forEach(r => r.flush([]));
    c.form.reason = 'Süreyi güncelle'; c.learningMinutes = 20; c.practiceMinutes = 30; c.checkMinutes = 10; c.durationEvidence = 'Öğretmen gözlemi'; c.publishDuration = true; c.saveDuration();
    const create = http.expectOne(r => r.method === 'POST' && r.url.endsWith('/outcomes/outcome/estimates'));
    expect(create.request.body).toEqual({ learningMinutes: 20, practiceMinutes: 30, checkMinutes: 10, confidence: 'Low', evidence: 'Öğretmen gözlemi', reason: 'Süreyi güncelle' });
    create.flush({ outcomeId: 'outcome', estimates: [{ id: 'old', number: 1 }, { id: 'new-estimate', number: 2 }] });
    const publication = http.expectOne(r => r.url.endsWith('/outcomes/outcome/estimates/new-estimate/publication'));
    expect(publication.request.body).toEqual({ isPublished: true, reason: 'Süreyi güncelle' });
    expect(c.busy()).toBe(true); publication.flush({ outcomeId: 'outcome', estimates: [] });
    http.expectOne(at('/outcomes/outcome')).flush(outcome);
    http.expectOne(at('/outcomes/outcome/estimates')).flush({ outcomeId: 'outcome', estimates: [{ id: 'new-estimate', number: 2, learningMinutes: 20, practiceMinutes: 30,
      checkMinutes: 10, method: 'ReviewedStudy', confidence: 'Low', evidence: 'Öğretmen gözlemi', isPublished: true, shares: [] }] });
    flushAll(http.match(children()), empty);
    expect(c.busy()).toBe(false); expect(c.selected()?.estimates[0].isPublished).toBe(true); flushUsage(http); http.verify();
  });
  it('withdraws a published estimate instead of deleting it', async () => {
    const { http, c } = setup(); const estimate = { id: 'e1', number: 1, learningMinutes: 20, practiceMinutes: 30, checkMinutes: 10, method: 'ReviewedStudy',
      confidence: 'High', evidence: 'Gözlem', isPublished: true, shares: [] };
    const outcome = { ...topic, kind: 'outcomes', id: 'outcome', mappings: [] };
    c.select(outcome as never);
    http.expectOne(at('/outcomes/outcome')).flush(outcome); http.expectOne(at('/outcomes/outcome/estimates')).flush({ outcomeId: 'outcome', estimates: [estimate] });
    c.form.reason = 'Yanlış süre'; c.estimateConfirmation = 'e1';
    const toaster = (c as unknown as { toaster: { confirm: (...args: unknown[]) => Promise<boolean> } }).toaster; toaster.confirm = async () => true;
    await c.withdrawEstimate(estimate as never);
    const req = http.expectOne(r => r.method === 'PUT' && r.url.endsWith('/outcomes/outcome/estimates/e1/publication'));
    expect(req.request.body).toEqual({ isPublished: false, reason: 'Yanlış süre' });
    req.flush({ message: 'Hata' }, { status: 400, statusText: 'Bad Request' }); flushUsage(http); http.verify();
  });
  it('asks before navigating away from an unsaved duration and preserves it when saving outcome text', () => {
    const { http, c } = setup(); const outcome = { ...topic, kind: 'outcomes', id: 'outcome', mappings: [] };
    c.select(outcome as never);
    http.expectOne(at('/outcomes/outcome')).flush(outcome); http.expectOne(at('/outcomes/outcome/estimates')).flush({ outcomeId: 'outcome', estimates: [] });
    c.learningMinutes = 15;
    c.select(topic as never); expect(c.pending()?.id).toBe('topic'); http.expectNone(at('/topics/topic')); c.pending.set(null);
    c.form.name = 'Yeni kazanım metni'; c.form.reason = 'Yazım düzeltmesi'; c.save();
    http.expectOne(r => r.method === 'PUT').flush({ ...outcome, name: 'Yeni kazanım metni' });
    http.expectOne(at('/outcomes/outcome')).flush({ ...outcome, name: 'Yeni kazanım metni' });
    http.expectOne(at('/outcomes/outcome/estimates')).flush({ outcomeId: 'outcome', estimates: [] });
    flushAll(http.match(children()), empty);
    expect(c.learningMinutes).toBe(15); expect(c.dirty()).toBe(true); flushUsage(http); http.verify();
  });
  it('filters the subtopic tab separately and requests a root topic as its parent', () => {
    const { http, c } = setup(); c.chooseTab('subtopics');
    http.expectOne(r => children()(r) && r.params.get('level') === 'sub').flush(empty);
    http.expectOne(r => children()(r) && r.params.get('level') === 'root').flush({ ...empty, items: [topic], total: 1 });
    expect(c.parentOptions()[0].id).toBe('topic'); expect(c.createLabel()).toBe('Alt konu'); flushUsage(http); http.verify();
  });
  it('keeps unsaved fields when changing tabs until the user explicitly discards them', () => {
    const { http, c } = setup(); c.select(topic as never); openTopic(http);
    c.form.name = 'Henüz kaydedilmedi'; c.chooseTab('units'); expect(c.pendingTab).toBe('units'); expect(c.tab).toBe('exams');
    expect(c.form.name).toBe('Henüz kaydedilmedi'); c.discardTab();
    flushAll(http.match(children()), empty);
    expect(c.tab).toBe('units'); expect(c.editing()).toBe(false); flushUsage(http); http.verify();
  });
  it('creates a lesson under an exam and makes creation plus activation one busy operation', () => {
    const { http, c } = setup(); const exam = { ...topic, kind: 'exams', id: 'exam', code: 'KPSS', name: 'KPSS' };
    c.create('lessons', exam as never);
    flushAll(http.match(children('exams')), { ...empty, items: [exam], total: 1 }); http.expectOne(at('/versions')).flush([]);
    c.form.name = 'Türkçe'; c.form.reason = 'KPSS için ders ekle'; c.save();
    const request = http.expectOne(r => r.method === 'POST'); expect(request.request.url).toContain(`${root}/lessons`);
    expect(request.request.body.examCode).toBe('KPSS'); expect(request.request.body.parentId).toBe('exam');
    const lesson = { ...topic, kind: 'lessons', id: 'new', name: 'Türkçe', examCode: 'KPSS', parentId: 'exam', parentKind: 'exams', isActive: false, fingerprint: 'created' };
    request.flush(lesson);
    expect(c.busy()).toBe(true);
    const activation = http.expectOne(r => r.url.endsWith('/lessons/new/status'));
    expect(activation.request.body).toEqual({ fingerprint: 'created', isActive: true, reason: 'KPSS için ders ekle' });
    activation.flush({ ...lesson, isActive: true });
    http.expectOne(at('/lessons/new')).flush({ ...lesson, isActive: true });
    flushAll(http.match(children('exams')), { ...empty, items: [exam], total: 1 }); http.match(at('/versions')).forEach(r => r.flush([]));
    flushAll(http.match(children()), empty);
    expect(c.busy()).toBe(false); expect(c.selected()?.isActive).toBe(true); flushUsage(http); http.verify();
  });
  it('opens a created passive lesson after activation fails so a retry cannot create a duplicate', () => {
    const { http, c } = setup(); c.create('lessons');
    flushAll(http.match(children('exams')), empty); http.expectOne(at('/versions')).flush([]);
    c.form.name = 'Türkçe'; c.form.reason = 'Ders ekle'; c.save();
    http.expectOne(r => r.method === 'POST').flush({ ...topic, kind: 'lessons', id: 'new', name: 'Türkçe', isActive: false });
    http.expectOne(r => r.url.endsWith('/lessons/new/status')).flush({ message: 'Üst kayıt pasif' }, { status: 400, statusText: 'Bad Request' });
    flushAll(http.match(children('exams')), empty); http.match(at('/versions')).forEach(r => r.flush([]));
    expect(c.creating()).toBe(false); expect(c.selected()?.id).toBe('new'); expect(c.error()).toContain('Kayıt oluşturuldu'); flushUsage(http); http.verify();
  });
});
