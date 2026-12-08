import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController, TestRequest } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { ToasterService } from '../../../core/services/toaster.service';
import { CoachingCurriculumManagerComponent } from './coaching-curriculum-manager.component';
import { KM7A_REAL, KM7A_STUBS } from './coaching-km7a-embeds.testing';

// KM7 (01.11.2026): Müfredat Yönetimi is the single curriculum editor (filters, Turkish search, inline minutes/weight,
// bulk status, link approval, quality view, YKS scope and outcome source editors, topic shares, Turkish labels).
// ADR-003 A4b: every request goes to the curriculum service (api/curriculum/v1/management); nothing is deleted there.
describe('Müfredat Yönetimi (KM7)', () => {
  /** A4: an opened record asks Koçluk how many students use it (not what these tests look at). */
  const flushUsage = (http: HttpTestingController) => http.match(r => r.url.endsWith('/coaching-admin/curriculum-usage')).forEach(r => r.flush({ success: true, data: [] }));
  const root = '/curriculum/v1/management';
  const page = (items: unknown[], total = items.length) => ({ items, total, page: 1, pageSize: 25 });
  const exams = [{ id: 'e-ayt', code: 'AYT', name: 'Alan Yeterlilik Testleri', isActive: true }, { id: 'e-ags', code: 'AGS', name: 'Akademi Giriş Sınavı', isActive: true },
    { id: 'e-o1', code: 'OABT_TURKCE', name: 'ÖABT · Türkçe Öğretmenliği', isActive: false }, { id: 'e-o2', code: 'OABT_MAT', name: 'ÖABT · İlköğretim Matematik', isActive: false }];
  const row = (id: string, extra: object = {}) => ({ kind: 'topics', id, name: 'Türev ' + id, parentId: 'unit', parentKind: 'units', isActive: true, path: 'Matematik (AYT) / Türev / Türev ' + id,
    fingerprint: 'fp-' + id, mappings: [], estimatedMinutes: 60, yieldWeight: 3, outcomeCount: 2, pendingLinkCount: 1, ...extra });
  const examNodes = exams.map(e => ({ ...row(e.id), kind: 'exams', parentId: null, parentKind: null, ...e }));
  /** Answers every open request the way the curriculum service would, with {@link node} for a node read. */
  function drain(http: HttpTestingController, node: object = {}) {
    for (let round = 0; round < 6; round++) {
      const open = http.match(() => true); if (!open.length) return;
      open.forEach((r: TestRequest) => { const url = r.request.url;
        r.flush(url.endsWith('/links') ? { items: [], totalCount: 0 } : url.endsWith('/estimates') ? { outcomeId: 'o', estimates: [] }
          : url.endsWith('/topics') ? [] : url.endsWith('/children') ? page([]) : node); });
    }
  }
  /** A topic opens with its node and the number of outcomes linked to it. */
  function openTopic(http: HttpTestingController, node: { id: string }) {
    http.expectOne(r => r.url.endsWith(`${root}/topics/${node.id}`)).flush(node);
    http.expectOne(r => r.url.endsWith('/children') && r.params.get('kind') === 'outcomes' && r.params.get('parentId') === node.id).flush(page([], 2));
  }
  /** An outcome opens with its node and its duration estimates. */
  function openOutcome(http: HttpTestingController, node: { id: string }, estimates: unknown[] = []) {
    http.expectOne(r => r.url.endsWith(`${root}/outcomes/${node.id}`)).flush(node);
    http.expectOne(r => r.method === 'GET' && r.url.endsWith(`${root}/outcomes/${node.id}/estimates`)).flush({ outcomeId: node.id, estimates });
  }
  const confirm = vi.fn(async (_message: string, _options?: unknown) => true);
  function setup() {
    confirm.mockClear();
    TestBed.configureTestingModule({ imports: [CoachingCurriculumManagerComponent], providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
      { provide: ToasterService, useValue: { confirm, success: vi.fn(), error: vi.fn(), info: vi.fn() } }] });
    TestBed.overrideComponent(CoachingCurriculumManagerComponent, { remove: { imports: KM7A_REAL }, add: { imports: KM7A_STUBS } });
    const fixture = TestBed.createComponent(CoachingCurriculumManagerComponent); fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    // The exam list and the filter bar's exams are both read from the tree.
    http.match(r => r.url.endsWith(`${root}/children`) && r.params.get('kind') === 'exams').forEach(r => r.flush(page(examNodes)));
    const pending = http.expectOne(r => r.url.endsWith(`${root}/links`) && r.params.get('status') === 'pending');
    pending.flush({ items: [], totalCount: 206 });
    fixture.detectChanges();
    return { fixture, http, c: fixture.componentInstance, el: fixture.nativeElement as HTMLElement };
  }
  const text = (el: HTMLElement) => el.textContent!.replace(/\s+/g, ' ');
  async function topicsTab(env: ReturnType<typeof setup>, rows: unknown[]) {
    env.c.chooseTab('topics');
    env.http.expectOne(r => r.url.endsWith('/children') && r.params.get('level') === 'root').flush(page(rows));
    env.http.match(r => r.url.endsWith('/children')).forEach((r: TestRequest) => r.flush(page([])));
    env.fixture.detectChanges(); await env.fixture.whenStable(); env.fixture.detectChanges();
  }

  it('is not a nested main landmark and links to the approval queue with the pending count', () => {
    const { el } = setup();
    expect(el.querySelector('main')).toBeNull();
    const link = el.querySelector('a[href="/dashboard/coaching/outcome-approvals"]');
    expect(link?.textContent).toContain('Onay kuyruğu (206 bekleyen)');
  });

  it('filters by exam (ÖABT fields grouped), lesson and state and sends the search to the API unchanged', async () => {
    const env = setup(); const { c, http, el, fixture } = env;
    await topicsTab(env, []);
    const group = el.querySelector('#curriculum-exam-filter optgroup[label="ÖABT"]') as HTMLOptGroupElement;
    expect(group.label).toBe('ÖABT'); expect(group.querySelectorAll('option').length).toBe(2);
    expect(text(el)).not.toContain('OABT_TURKCE');
    c.filters.examCode = 'AYT'; c.examFilterChanged();
    http.expectOne(r => r.url.endsWith('/children') && r.params.get('kind') === 'lessons' && r.params.get('examCode') === 'AYT')
      .flush(page([{ ...row('l'), kind: 'lessons', id: 'lesson-mat', name: 'Matematik (AYT)', examCode: 'AYT' }]));
    http.match(r => r.url.endsWith('/children')).forEach(r => r.flush(page([])));
    c.filters.lessonId = 'lesson-mat'; c.filters.active = 'false'; c.rootSearch = 'türev'; c.loadRoot();
    const list = http.expectOne(r => r.url.endsWith('/children') && r.params.get('kind') === 'topics');
    expect(list.request.params.get('search')).toBe('türev'); expect(list.request.params.get('examCode')).toBe('AYT');
    expect(list.request.params.get('lessonId')).toBe('lesson-mat'); expect(list.request.params.get('active')).toBe('false');
    list.flush(page([row('a')])); fixture.detectChanges(); flushUsage(http); http.verify();
  });

  it('shows minutes, weight, state, outcome and pending counts on each row', async () => {
    const env = setup(); await topicsTab(env, [row('a', { estimatedMinutes: 140, yieldWeight: 5, isActive: false, outcomeCount: 4, pendingLinkCount: 2 })]);
    const r = env.el.querySelector('.record-row') as HTMLElement;
    expect((r.querySelector('input[name="rowMinutes"]') as HTMLInputElement).value).toBe('140');
    expect(text(r)).toContain('Pasif'); expect(text(r)).toContain('4 kazanım'); expect(text(r)).toContain('2 bekleyen bağlantı');
    expect(text(r)).toContain('Çok sık');
  });

  it('saves inline minutes and weight of several rows with one reason in one bulk request', async () => {
    const env = setup(); const { c, http } = env; await topicsTab(env, [row('a'), row('b'), row('c')]);
    const [a, b] = c.listing().rows;
    c.editMinutes(a, 140); c.editWeight(a, 5); c.editWeight(b, 4);
    expect(c.inlineCount()).toBe(2);
    c.inlineReason = 'ÖSYM 2026 AYT dağılımına göre güncellendi'; await c.saveInline();
    expect(confirm).toHaveBeenCalled();
    // The values each row showed travel with the edit: a topic changed meanwhile is skipped, not overwritten.
    const req = http.expectOne(r => r.method === 'POST' && r.url.endsWith(`${root}/topics/study`));
    expect(req.request.body).toEqual({ reason: 'ÖSYM 2026 AYT dağılımına göre güncellendi', items: [
      { id: 'a', expectedMinutes: 60, expectedYieldWeight: 3, estimatedMinutes: 140, yieldWeight: 5 },
      { id: 'b', expectedMinutes: 60, expectedYieldWeight: 3, estimatedMinutes: 60, yieldWeight: 4 }] });
    req.flush({ changed: 1, skipped: [{ id: 'b', otherId: null, reason: 'Konu bu arada değişti; yeniden açın.' }], changeSet: 7 });
    http.expectOne(r => r.url.endsWith('/children')).flush(page([row('a', { estimatedMinutes: 140 }), row('b')]));
    expect(c.message()).toContain('1 konu güncellendi'); expect(c.error()).toContain('1 konu başka bir işlemde değişmiş');
    flushUsage(http); http.verify();
  });

  it('activates the selected rows with their descendants after one confirmation and lists skipped rows in Turkish', async () => {
    const env = setup(); const { c, http, fixture, el } = env; await topicsTab(env, [row('a', { isActive: false }), row('b', { isActive: false })]);
    c.toggleRow(c.listing().rows[0]); c.toggleRow(c.listing().rows[1]); fixture.detectChanges();
    expect(text(el)).toContain('2 kayıt seçildi');
    c.includeDescendants = true; c.bulkReason = 'KM3 içeriği ekip tarafından incelendi'; await c.bulkSetActive(true);
    expect(confirm.mock.calls[0][0]).toContain('2 konu ve alt kayıtları etkinleştirilsin mi');
    const req = http.expectOne(r => r.url.endsWith(`${root}/bulk/status`));
    expect(req.request.body).toEqual({ kind: 'topics', ids: ['a', 'b'], active: true, includeDescendants: true, reason: 'KM3 içeriği ekip tarafından incelendi' });
    req.flush({ changed: 1, skipped: [{ id: 'b', otherId: null, reason: 'Önce üst kaydı etkinleştirin.' }], changeSet: 8 });
    http.expectOne(r => r.url.endsWith('/children')).flush(page([row('a'), row('b', { isActive: false })])); fixture.detectChanges();
    expect(text(el)).toContain('1 kayıt güncellendi'); expect(text(el)).toContain('Önce üst kaydı etkinleştirin.');
    expect(c.selectedIds().size).toBe(0); flushUsage(http); http.verify();
  });

  it('does not send a bulk action when the confirmation is declined or the reason is short', async () => {
    const env = setup(); const { c, http } = env; await topicsTab(env, [row('a')]);
    c.toggleRow(c.listing().rows[0]); c.bulkReason = 'kısa'; await c.bulkSetActive(false); expect(confirm).not.toHaveBeenCalled();
    confirm.mockResolvedValueOnce(false); c.bulkReason = 'Konu birleştirilecek'; await c.bulkSetActive(false);
    http.expectNone(r => r.url.endsWith('/bulk/status')); flushUsage(http); http.verify();
  });

  it('approves all links of a topic from the topic form', async () => {
    const { c, http, fixture } = setup(); c.select(row('a') as never); openTopic(http, row('a'));
    c.form.reason = 'AYT Tarih bağlantıları incelendi'; await c.approveTopicLinks();
    const outcomes = http.expectOne(r => r.url.endsWith('/children') && r.params.get('kind') === 'outcomes' && r.params.get('parentId') === 'a');
    outcomes.flush(page([{ kind: 'outcomes', id: 'o1' }, { kind: 'outcomes', id: 'o2' }]));
    const bulk = http.expectOne(r => r.url.endsWith(`${root}/links/review`));
    expect(bulk.request.body).toEqual({ items: [{ topicId: 'a', outcomeId: 'o1' }, { topicId: 'a', outcomeId: 'o2' }], decision: 'approve', reason: 'AYT Tarih bağlantıları incelendi' });
    bulk.flush({ changed: 2, skipped: [], changeSet: 9 });
    drain(http, row('a'));
    fixture.detectChanges(); expect(c.message()).toContain('2 bağlantı onaylandı');
  });

  it('approves, rejects and removes outcome links and shows their Turkish states', async () => {
    const { c, http, fixture, el } = setup();
    const outcome = { ...row('o'), kind: 'outcomes', id: 'o', code: 'PREP.TAR.91', sourceKind: 'ExamSkill', mappings: [
      { topicId: 't1', path: 'Tarih (TYT) › Osmanlı', status: 'pending', evidence: 'KM2' },
      { topicId: 't2', path: 'Tarih (AYT) › Osmanlı', status: 'pending', evidence: 'KM2' },
      { topicId: 't3', path: 'Tarih (AYT) › Eski', status: 'rejected', evidence: 'eski' }] };
    const estimates = [{ id: 'e1', number: 1, learningMinutes: 10, practiceMinutes: 5, checkMinutes: 5, confidence: 'Medium', evidence: 'x', isPublished: true, method: 'ReviewedStudy', shares: [] }];
    c.select(outcome as never); openOutcome(http, outcome, estimates); fixture.detectChanges();
    expect(text(el)).toContain('Reddedildi'); expect(text(el)).not.toContain('Medium'); expect(text(el)).not.toContain('ReviewedStudy');
    expect(text(el)).not.toContain('ExamSkill');
    c.form.reason = 'KM2 önerileri incelendi'; await c.reviewAllPending();
    const bulk = http.expectOne(r => r.url.endsWith(`${root}/links/review`));
    expect(bulk.request.body.items).toEqual([{ topicId: 't1', outcomeId: 'o' }, { topicId: 't2', outcomeId: 'o' }]); expect(bulk.request.body.decision).toBe('approve');
    bulk.flush({ changed: 2, skipped: [], changeSet: 10 });
    drain(http, outcome);
    c.form.reason = 'KM2 önerileri incelendi'; await c.reviewMapping(outcome.mappings[0] as never, 'reject');
    expect(confirm).toHaveBeenCalled();
    const reject = http.expectOne(r => r.url.endsWith(`${root}/links/review`)); expect(reject.request.body.decision).toBe('reject');
    reject.flush({ changed: 1, skipped: [], changeSet: 11 });
    drain(http, outcome); fixture.detectChanges();
    // Links are never deleted: there is no "remove" action, only reject.
    expect(text(el)).not.toContain('Bağlantıyı kaldır'); http.expectNone(r => r.method === 'DELETE');
  });

  it('asks for topic shares when the outcome has several approved topics and sends them with the new estimate', () => {
    const { c, http, fixture, el } = setup();
    const outcome = { ...row('o'), kind: 'outcomes', id: 'o', code: 'TAR.1', mappings: [
      { topicId: 't1', path: 'Tarih (TYT) › Osmanlı', status: 'approved', evidence: 'x' },
      { topicId: 't2', path: 'Tarih (AYT) › Osmanlı', status: 'approved', evidence: 'x' }] };
    c.select(outcome as never); openOutcome(http, outcome);
    http.expectOne(r => r.url.endsWith(`${root}/outcomes/o/topics`)).flush([{ topicId: 't1', topicPath: 'Tarih (TYT) › Osmanlı', status: 'approved', isActive: true },
      { topicId: 't2', topicPath: 'Tarih (AYT) › Osmanlı', status: 'approved', isActive: true }]);
    fixture.detectChanges();
    expect(text(el)).toContain('Konu payları'); expect(c.shares.length).toBe(2);
    c.learningMinutes = 21; c.practiceMinutes = 10; c.checkMinutes = 5; c.splitShares();
    expect(c.shares.map(s => s.learningMinutes)).toEqual([11, 10]); expect(c.sharesValid()).toBe(true);
    c.shares[0].learningMinutes = 1; expect(c.sharesValid()).toBe(false);
    c.form.reason = 'AYT payı girildi'; c.durationEvidence = 'Öğretmen gözlemi'; c.saveDuration();
    http.expectNone(r => r.method === 'POST' && r.url.endsWith('/estimates')); expect(c.error()).toContain('Konu payları');
    c.splitShares(); c.saveDuration();
    const req = http.expectOne(r => r.method === 'POST' && r.url.endsWith(`${root}/outcomes/o/estimates`));
    expect(req.request.body.topicShares).toEqual([
      { topicId: 't1', learningMinutes: 11, practiceMinutes: 5, checkMinutes: 3, scopeDescription: 'Tarih (TYT) › Osmanlı' },
      { topicId: 't2', learningMinutes: 10, practiceMinutes: 5, checkMinutes: 2, scopeDescription: 'Tarih (AYT) › Osmanlı' }]);
  });

  it('embeds the YKS scope editor on topics and the source editor on outcomes', () => {
    const { c, http, fixture, el } = setup();
    c.select(row('a') as never); openTopic(http, row('a')); fixture.detectChanges();
    expect(el.querySelector('app-yks-scope-editor')).not.toBeNull(); expect(el.querySelector('app-outcome-source-editor')).toBeNull();
    const outcome = { ...row('o'), kind: 'outcomes', id: 'o', code: 'X', mappings: [] };
    c.select(outcome as never); openOutcome(http, outcome); fixture.detectChanges();
    expect(el.querySelector('app-outcome-source-editor')).not.toBeNull();
  });

  it('shows the quality view by lesson and opens a listed topic', () => {
    const { c, http, fixture, el } = setup();
    c.chooseTab('quality');
    const req = http.expectOne(r => r.url.endsWith(`${root}/quality`));
    req.flush({ counts: { noMinutes: 3954, noOutcomes: 2878, noYksScope: 10, inactiveParent: 0, pendingLinks: 206 },
      lessons: [{ lessonId: 'l1', lessonName: 'Tarih (AYT)', examCode: 'AYT', counts: { noMinutes: 0, noOutcomes: 3, noYksScope: 0, inactiveParent: 0, pendingLinks: 206 } }],
      items: [{ topicId: 't9', topicPath: 'Tarih (AYT) › Osmanlı', issue: 'pendingLinks' }], totalCount: 1 });
    fixture.detectChanges();
    expect(text(el)).toContain('Süresi yok'); expect(text(el)).toContain('3.954'); expect(text(el)).toContain('Tarih (AYT)'); expect(text(el)).not.toContain('pendingLinks');
    c.filterQualityLesson('l1');
    expect(http.expectOne(r => r.url.endsWith('/quality')).request.params.get('lessonId')).toBe('l1');
    c.openQualityItem({ topicId: 't9', topicPath: 'Tarih (AYT) › Osmanlı', issue: 'pendingLinks' });
    openTopic(http, row('t9')); expect(c.selected()?.id).toBe('t9');
  });

  it('switches to the quality view when "eksikleri göster" is chosen in the filter bar', async () => {
    const env = setup(); await topicsTab(env, []);
    env.c.filters.issue = 'noMinutes'; env.c.issueFilterChanged();
    expect(env.c.tab).toBe('quality');
    expect(env.http.expectOne(r => r.url.endsWith('/quality')).request.params.get('issue')).toBe('noMinutes');
  });

  it('reports an in-place move and a copy-on-use move differently', async () => {
    const { c, http } = setup(); c.select(row('a') as never); openTopic(http, row('a'));
    c.destinationId = 'unit-2'; c.moveConfirmed = true; c.form.reason = 'Doğru üniteye taşındı'; await c.move();
    const inPlace = http.expectOne(r => r.url.endsWith(`${root}/topics/a/move`)); expect(inPlace.request.body.copy).toBe(false); inPlace.flush(row('a'));
    drain(http, row('a'));
    expect(c.message()).toContain('aynı kayıt yeni konuma taşındı');
    c.destinationId = 'unit-3'; c.moveConfirmed = true; c.moveCopy = true; c.form.reason = 'Doğru üniteye taşındı'; await c.move();
    const copy = http.expectOne(r => r.url.endsWith(`${root}/topics/a/move`)); expect(copy.request.body.copy).toBe(true); copy.flush(row('copy'));
    drain(http, row('copy'));
    expect(c.message()).toContain('kopyası oluşturuldu');
  });

  it('lists the outcomes of a topic on demand and rejects a link from the topic side', async () => {
    const { c, http } = setup(); c.select(row('a') as never); openTopic(http, row('a'));
    c.loadTopicOutcomes();
    http.expectOne(r => r.url.endsWith('/children') && r.params.get('kind') === 'outcomes' && r.params.get('parentId') === 'a')
      .flush(page([{ kind: 'outcomes', id: 'o1', name: 'Türev kuralları', code: 'MAT.12.3.1', isActive: true }]));
    expect(c.topicOutcomes().map(o => o.id)).toEqual(['o1']);
    c.form.reason = 'Yanlış bağlantı'; await c.rejectTopicLink(c.topicOutcomes()[0]);
    expect(confirm).toHaveBeenCalled();
    const reject = http.expectOne(r => r.url.endsWith(`${root}/links/review`));
    expect(reject.request.body).toEqual({ items: [{ topicId: 'a', outcomeId: 'o1' }], decision: 'reject', reason: 'Yanlış bağlantı' });
    reject.flush({ changed: 1, skipped: [], changeSet: 12 });
    drain(http, row('a'));
    expect(c.message()).toContain('Bağlantı reddedildi'); expect(c.topicOutcomes()).toEqual([]);
  });
  it('filters the exam list by state so passive exams can be selected together', () => {
    const { c, http, fixture } = setup();
    c.filters.active = 'false'; c.applyFilters();
    http.expectOne(r => r.url.endsWith('/children') && r.params.get('kind') === 'exams' && r.params.get('active') === 'false')
      .flush(page([{ ...row('x'), kind: 'exams', id: 'e1', isActive: false }, { ...row('y'), kind: 'exams', id: 'e2', isActive: true }]));
    fixture.detectChanges(); expect(c.listing().rows.map(r => r.id)).toEqual(['e1']);
    c.selectPage(); expect([...c.selectedIds()]).toEqual(['e1']);
  });
});
