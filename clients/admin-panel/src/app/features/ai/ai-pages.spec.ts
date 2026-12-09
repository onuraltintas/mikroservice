import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { AiJobsPage } from './ai-jobs.page';
import { AiModelsPage } from './ai-models.page';
import { AiUsagePage } from './ai-usage.page';
import { AiUsesPage } from './ai-uses.page';

const provider = { id: 'p1', name: 'Claude', kind: 'Anthropic', hosting: 'Cloud', baseUrl: 'https://api.anthropic.com', hasApiKey: true, isActive: true, updatedAt: '2026-12-09T10:00:00Z' };
const model = { id: 'm1', providerId: 'p1', providerName: 'Claude', hosting: 'Cloud', name: 'Claude Sonnet', modelId: 'claude-sonnet-5-5', json: 'Full', canDisableThinking: true,
  promptCache: true, vision: true, inputPricePerMillion: 120, outputPricePerMillion: 600, cachedInputPricePerMillion: 12, allowedDataClasses: ['D0', 'D1'], maxOutputTokens: 4000, isActive: true };
const use = { id: 'u1', key: 'content.question-draft', name: 'Soru taslağı', ownerService: 'content', dataClass: 'D0', defaultRoute: 'Auto', models: ['m1'], maxOutputTokens: 4000,
  temperature: 0.4, thinkingOff: false, jsonOutput: true, requiredPaths: ['questions', 'questions[].stem'], ownerPaths: ['questions'], isActive: true, publishedPromptVersion: 1,
  monthlyApiBudget: null, promptLocked: false };
const prompt = (version: number, status: string) => ({ id: `pr${version}`, version, status, systemText: 'Rol', userTemplate: `{count} soru yaz, sürüm ${version}`, variables: ['count'],
  note: null, createdAt: '2026-12-09T10:00:00Z', publishedAt: status === 'Draft' ? null : '2026-12-09T11:00:00Z' });

function setup<T>(component: Type<T>) {
  TestBed.configureTestingModule({ imports: [component], providers: [provideHttpClient(), provideHttpClientTesting()] });
  const fixture = TestBed.createComponent(component); fixture.detectChanges();
  return { fixture, http: TestBed.inject(HttpTestingController) };
}

describe('Yapay Zekâ pages (ADR-005)', () => {
  it('lists providers and models, never shows a key, and sends a new key only when one is typed', () => {
    const { fixture, http } = setup(AiModelsPage);
    http.expectOne(r => r.url.endsWith('/ai/v1/workers')).flush([{ name: 'Arama ve gömme', configured: true, ready: false, detail: 'Ulaşılamadı.' }]);
    http.expectOne(r => r.url.endsWith('/ai/v1/providers')).flush([provider]);
    http.expectOne(r => r.url.endsWith('/ai/v1/models')).flush([model]);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Yanıt vermiyor');
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Anahtar kayıtlı');
    expect(text).toContain('Bulut API');
    expect(text).toContain('Kişisel veri yok, Takma adlı veri');

    const page = fixture.componentInstance;
    page.editProvider(provider as never);
    page.provider.name = ' Claude (ana) ';
    page.saveProvider();
    const save = http.expectOne(r => r.method === 'PUT' && r.url.endsWith('/ai/v1/providers/p1'));
    expect(save.request.body.apiKey).toBeNull();
    expect(save.request.body.name).toBe('Claude (ana)');
    save.flush({ ...provider, name: 'Claude (ana)' });
    http.expectOne(r => r.url.endsWith('/ai/v1/workers')).flush([]);
    http.expectOne(r => r.url.endsWith('/ai/v1/providers')).flush([provider]);
    http.expectOne(r => r.url.endsWith('/ai/v1/models')).flush([model]);

    page.test(model as never);
    http.expectOne(r => r.method === 'POST' && r.url.endsWith('/ai/v1/models/m1/test')).flush({ ok: false, text: null, durationMs: null, error: 'Anahtar geçersiz.' });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('td [role=alert]').textContent).toContain('Yanıt vermedi: Anahtar geçersiz.');
  });

  it('lets an editor write a draft but leaves routing and publishing to the admin', () => {
    const { fixture, http } = setup(AiUsesPage);
    http.expectOne(r => r.url.endsWith('/ai/v1/me')).flush({ canManage: false, canEditPrompts: true, canPublishPrompts: false, canSeeUsage: false });
    http.expectOne(r => r.url.endsWith('/ai/v1/uses')).flush([use]);
    http.expectNone(r => r.url.endsWith('/ai/v1/models'));
    fixture.detectChanges();
    const page = fixture.componentInstance;
    page.open(use as never);
    http.expectOne(r => r.url.endsWith('/ai/v1/uses/u1/eval-cases')).flush([]);
    http.expectOne(r => r.url.endsWith('/ai/v1/uses/u1/models')).flush([{ id: 'm1', name: 'Claude Sonnet', hosting: 'Cloud' }, { id: 'm2', name: 'Yerel model', hosting: 'SelfHosted' }]);
    http.expectOne(r => r.url.endsWith('/ai/v1/uses/u1/prompts')).flush([prompt(2, 'Draft'), prompt(1, 'Published')]);
    fixture.detectChanges();
    const text = fixture.nativeElement.textContent as string;
    expect(text).not.toContain('Nerede ve nasıl çalışır');
    expect(text).not.toContain('Yayımla');
    expect(text).toContain('Eski sürüme yalnız yönetici döner.');
    expect(text).toContain('{count}');
    expect(page.draft.userTemplate).toBe('{count} soru yaz, sürüm 2');

    // A variant starts from the main text, for the first model that has none; an unfinished one is not sent.
    page.addVariant();
    expect(page.variants[0].modelId).toBe('m1');
    page.variants[0].userTemplate = ' ';
    page.saveDraft(use as never);
    http.expectNone(r => r.url.endsWith('/ai/v1/uses/u1/prompts/draft'));
    page.variants[0].userTemplate = 'Kısa: {count}';
    page.draft.userTemplate = '{count} soru yaz'; page.draft.note = ' daha kısa ';
    page.saveDraft(use as never);
    const save = http.expectOne(r => r.method === 'PUT' && r.url.endsWith('/ai/v1/uses/u1/prompts/draft'));
    expect(save.request.body).toEqual({ systemText: 'Rol', userTemplate: '{count} soru yaz', note: 'daha kısa', variants: [{ modelId: 'm1', systemText: 'Rol', userTemplate: 'Kısa: {count}' }] });
    save.flush({ title: 'Bad Request', detail: 'Bu istem sahibi servisin beklediği değişkeni kullanmıyor.', code: 'Ai.PromptVariables' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role=alert]').textContent).toContain('Bu istem sahibi servisin beklediği değişkeni kullanmıyor.');
  });

  it('lets the admin choose where a job runs, the model order, and publish a version', () => {
    const { fixture, http } = setup(AiUsesPage);
    http.expectOne(r => r.url.endsWith('/ai/v1/me')).flush({ canManage: true, canEditPrompts: true, canPublishPrompts: true, canSeeUsage: true });
    http.expectOne(r => r.url.endsWith('/ai/v1/uses')).flush([use]);
    http.expectOne(r => r.url.endsWith('/ai/v1/models')).flush([model, { ...model, id: 'm2', name: 'Yerel model', hosting: 'SelfHosted' }]);
    const page = fixture.componentInstance;
    page.open(use as never);
    http.expectOne(r => r.url.endsWith('/ai/v1/uses/u1/eval-cases')).flush([{ id: 'c1', name: 'Fizik', variables: { count: '1' }, mustContain: ['basınç'], mustNotContain: [], isActive: true }]);
    http.expectOne(r => r.url.endsWith('/ai/v1/uses/u1/models')).flush([{ id: 'm1', name: 'Claude Sonnet', hosting: 'Cloud' }, { id: 'm2', name: 'Yerel model', hosting: 'SelfHosted' }]);
    http.expectOne(r => r.url.endsWith('/ai/v1/uses/u1/prompts')).flush([prompt(2, 'Draft'), prompt(1, 'Published')]);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Nerede ve nasıl çalışır');

    // A2: measuring a draft shows which examples failed; a new example is sent as name=value lines.
    page.evaluate(use as never, prompt(2, 'Draft') as never);
    http.expectOne(r => r.method === 'POST' && r.url.endsWith('/ai/v1/uses/u1/prompts/2/evaluate')).flush({ id: 'r1', promptVersion: 2, at: '2026-12-09T12:00:00Z', total: 1, passed: 0,
      allPassed: false, currentText: true, model: 'Yerel model', cases: [{ name: 'Fizik', passed: false, problems: ['"basınç" geçmiyor'] }] });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Sürüm 2: 0 / 1 örnek geçti');
    expect(fixture.nativeElement.textContent).toContain('kaldı ("basınç" geçmiyor)');
    page.caseForm = { name: ' Kimya ', variables: 'count=2\nplace=Ders: Kimya', mustContain: 'asit', mustNotContain: '' };
    page.saveCase(use as never);
    const newCase = http.expectOne(r => r.method === 'POST' && r.url.endsWith('/ai/v1/uses/u1/eval-cases'));
    expect(newCase.request.body).toEqual({ name: 'Kimya', variables: { count: '2', place: 'Ders: Kimya' }, mustContain: 'asit', mustNotContain: '', isActive: true });
    newCase.flush({ id: 'c2', name: 'Kimya', variables: {}, mustContain: ['asit'], mustNotContain: [], isActive: true });
    http.expectOne(r => r.url.endsWith('/ai/v1/uses/u1/eval-cases')).flush([]);

    page.toggleModel('m2'); page.settings.defaultRoute = 'Local';
    expect(page.order('m2')).toBe('2. ');
    page.saveSettings(use as never);
    const save = http.expectOne(r => r.method === 'PUT' && r.url.endsWith('/ai/v1/uses/u1'));
    expect(save.request.body.models).toEqual(['m1', 'm2']);
    expect(save.request.body.defaultRoute).toBe('Local');
    expect(save.request.body.requiredPaths).toEqual(['questions', 'questions[].stem']);
    save.flush({ ...use, defaultRoute: 'Local', models: ['m1', 'm2'] });

    page.publish(use as never, prompt(2, 'Draft') as never);
    http.expectOne(r => r.method === 'POST' && r.url.endsWith('/ai/v1/uses/u1/prompts/2/publish')).flush(prompt(2, 'Published'));
    http.expectOne(r => r.url.endsWith('/ai/v1/uses/u1/prompts')).flush([prompt(2, 'Published'), prompt(1, 'Retired')]);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Sürüm 2 yayında.');
    expect(fixture.nativeElement.textContent).toContain('Bu sürüme dön');
  });

  it('shows the month against the budget and the usage by job and model', () => {
    const { fixture, http } = setup(AiUsagePage);
    http.expectOne(r => r.url.endsWith('/ai/v1/usage')).flush({ from: '2026-12-01T00:00:00Z', to: '2026-12-09T12:00:00Z', calls: 12, failed: 1, refused: 2, inputTokens: 34000,
      outputTokens: 5600, cost: 2500.5, apiCost: 2500.5, rows: [{ useKey: 'content.question-draft', callerService: 'content', provider: 'Claude', model: 'claude-sonnet-5-5',
        hosting: 'Cloud', calls: 12, failed: 1, inputTokens: 34000, outputTokens: 5600, cost: 2500.5 }] });
    http.expectOne(r => r.url.endsWith('/ai/v1/settings')).flush({ monthStart: '2026-12-01T00:00:00Z', monthlyApiBudget: 10000, spent: 2500.5, localQueueLimit: 4, jobConcurrency: 2, localInFlight: 1 });
    fixture.detectChanges();
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('%25');
    expect(text).toContain('content.question-draft');
    expect(fixture.nativeElement.querySelector('.bar').getAttribute('aria-label')).toBe('Bütçenin %25 kadarı harcandı');

    const page = fixture.componentInstance;
    page.from = '2026-12-05'; page.to = '2026-12-01'; page.load();
    http.expectNone(r => r.url.endsWith('/ai/v1/usage'));
    page.to = '2026-12-06'; page.load();
    const ranged = http.expectOne(r => r.url.endsWith('/ai/v1/usage'));
    http.expectOne(r => r.url.endsWith('/ai/v1/settings')).flush(null);
    expect(ranged.request.params.get('from')).toBe('2026-12-04T21:00:00.000Z');
    expect(ranged.request.params.get('to')).toBe('2026-12-06T21:00:00.000Z');
  });

  it('saves the budget and queue settings, and lists jobs with a cancel button only for queued ones', () => {
    const usage = setup(AiUsagePage);
    usage.http.expectOne(r => r.url.endsWith('/ai/v1/usage')).flush({ from: '', to: '', calls: 0, failed: 0, refused: 0, inputTokens: 0, outputTokens: 0, cost: 0, apiCost: 0, rows: [] });
    usage.http.expectOne(r => r.url.endsWith('/ai/v1/settings')).flush({ monthStart: '', monthlyApiBudget: 10000, spent: 0, localQueueLimit: 4, jobConcurrency: 2, localInFlight: 0 });
    usage.fixture.componentInstance.form.monthlyApiBudget = 5000;
    usage.fixture.componentInstance.saveSettings();
    const save = usage.http.expectOne(r => r.method === 'PUT' && r.url.endsWith('/ai/v1/settings'));
    expect(save.request.body).toEqual({ monthlyApiBudget: 5000, localQueueLimit: 4, jobConcurrency: 2 });
    save.flush({ monthStart: '', monthlyApiBudget: 5000, spent: 0, localQueueLimit: 4, jobConcurrency: 2, localInFlight: 0 });
    usage.fixture.detectChanges();
    expect(usage.fixture.nativeElement.textContent).toContain('Ayarlar kaydedildi.');

    TestBed.resetTestingModule();
    const jobs = setup(AiJobsPage);
    const job = (id: string, status: string) => ({ id, useKey: 'content.question-draft', callerService: 'content', priority: 'Batch', status, correlationId: null,
      createdAt: '2026-12-09T10:00:00Z', startedAt: null, finishedAt: null, errorCode: null, errorMessage: null });
    jobs.http.expectOne(r => r.url.endsWith('/ai/v1/jobs')).flush({ items: [job('j1', 'Queued'), job('j2', 'Running')], queued: 1, running: 1 });
    jobs.fixture.detectChanges();
    const buttons = [...jobs.fixture.nativeElement.querySelectorAll('td button')] as HTMLButtonElement[];
    expect(buttons.length).toBe(1);
    buttons[0].click();
    jobs.http.expectOne(r => r.method === 'POST' && r.url.endsWith('/ai/v1/jobs/j1/cancel')).flush(job('j1', 'Cancelled'));
    jobs.http.expectOne(r => r.url.endsWith('/ai/v1/jobs')).flush({ items: [], queued: 0, running: 1 });
  });
});
