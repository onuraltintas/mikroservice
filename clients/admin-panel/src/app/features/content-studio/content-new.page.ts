import { DecimalPipe } from '@angular/common';
import { Component, DestroyRef, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { BodyIssue, Classification, ContentLibrary, ContentStudioService, emptyClassification } from './content-studio.service';
import { ClassificationPickerComponent } from './classification-picker';
import { QuestionPreviewComponent } from './question-preview';
import { INTERACTIONS, newInteraction } from './interaction-editor';
import { newFormBody } from './assessment-editor';
import { newGameBody } from './game-editor';
import { STUDIO_STYLES, problemIssues, problemText } from './studio-ui';

/** A new, empty shared text (stimulus/1): read by several questions, with optional line numbers. */
export function newStimulusBody() { return { content: { type: 'doc', content: [] }, lineNumbers: false }; }

/** A new, empty question body of one answer type. */
export function newQuestionBody(type: string) {
  return { stem: { type: 'doc', content: [] }, parts: [{ id: 'p1', points: 1, interaction: newInteraction(type) }] };
}

/**
 * ADR-002 F1 (decision 07.12.2026): a new question starts with its place in the curriculum. The author chooses the library,
 * the answer type and the curriculum place; the question is then written in the editor.
 */
@Component({
  selector: 'app-content-new', standalone: true, imports: [DecimalPipe, FormsModule, RouterLink, ClassificationPickerComponent, QuestionPreviewComponent],
  template: `<section class="studio" aria-labelledby="new-title">
    <div class="row"><h2 id="new-title">{{ media ? mediaTitle[media] : form ? 'Yeni test ya da deneme' : stimulus ? 'Yeni ortak metin' : 'Yeni soru' }}</h2><span class="spacer"></span><a class="button" routerLink="/dashboard/icerik">Listeye dön</a></div>
    <p class="muted">@if (form) { Test ya da deneme, yayımlanmış sorulardan kurulur: bölümleri bir şablondan alabilir, soruları tek tek ya da havuzdan seçebilirsiniz. }
      @if (stimulus) { Ortak metin (bağlam), birden çok sorunun birlikte okuduğu metin, tablo ya da görseldir. Yayımlandıktan sonra sorulara bağlanır. }
      Önce müfredattaki yerini seçin; içeriği bir sonraki adımda yazacaksınız. Ders zorunludur, gerisini sonra da tamamlayabilirsiniz.</p>
    <form class="studio" (ngSubmit)="create()">
      <div class="card basics">
        <h3>Temel bilgiler</h3>
        <div class="row">
        <label>Kütüphane<select name="library" required [(ngModel)]="libraryId"><option [ngValue]="null">Seçin</option>
          @for (l of libraries(); track l.id) { <option [ngValue]="l.id">{{ l.name }}</option> }</select></label>
        <label class="grow">Başlık (yalnız listede görünür)<input name="title" required maxlength="200" [(ngModel)]="title"></label>
        @if (!stimulus && !form && !media) { <label>Yanıt türü<select name="type" [(ngModel)]="type">
          @for (g of groups; track g) { <optgroup [label]="g">@for (i of byGroup(g); track i.type) { <option [value]="i.type">{{ i.label }}</option> }</optgroup> }
        </select></label> }
        </div>
      </div>
      <app-classification-picker [value]="classification()" (changed)="classification.set($event)" />
      @if (error()) { <div role="alert"><p>{{ error() }}</p>
        @if (issues().length) { <ul class="issues">@for (i of issues(); track $index) { <li><code>{{ i.path }}</code> {{ i.message }}</li> }</ul> }</div> }
      @if (aiEnabled() && !stimulus && !form && !media) {
        <details class="card ai"><summary><strong>Yapay zekâyla taslak yaz</strong> <small>(seçtiğiniz yer ve kazanımla; taslak inceleme sürecinden geçer)</small></summary>
          @if (!aiTypes.includes(type)) { <p class="muted">Yapay zekâ şimdilik tek seçim, çoklu seçim, doğru-yanlış ve kısa yanıt yazıyor; yukarıdan bu türlerden birini seçin.</p> }
          @else {
            <div class="row"><label>Nerede yazılsın<select name="aiRoute" [(ngModel)]="aiRoute" (ngModelChange)="estimateAi()">
                <option value="">Panel ayarı (varsayılan)</option><option value="Local">Kendi sunucumuz</option><option value="Api">Bulut API</option><option value="Auto">Otomatik</option></select></label>
              <label>Kaç taslak<select name="aiCount" [(ngModel)]="aiCount">@for (n of [1,2,3,4,5]; track n) { <option [ngValue]="n">{{ n }}</option> }</select></label>
              <label class="grow">Notlarınız (isteğe bağlı)<input name="aiNotes" maxlength="1000" [(ngModel)]="aiNotes" placeholder="ör. günlük hayattan bağlam, grafik okuma"></label>
              <button type="button" (click)="draftWithAi()" [disabled]="aiBusy() || !classification().lessonId">{{ aiBusy() ? 'Yazılıyor…' : 'Taslak yaz' }}</button></div>
            @if (aiEstimate(); as e) {
              <p class="muted" role="status">{{ e.hosting === 'Cloud' ? 'Bulut API' : 'Kendi sunucumuz' }}@if (e.model) { , {{ e.model }} }.
                @if (e.seconds !== null) { Tahmini süre {{ e.seconds }} sn@if (e.cost) { , tahmini maliyet {{ e.cost | number: '1.2-2' }} TL }. } @else { Bu iş bu modelde henüz çalışmadı; süre tahmini yok. }
                @if (e.queueAhead) { Sırada {{ e.queueAhead }} iş var. }</p>
            }
            @if (aiEstimateError()) { <p class="muted" role="status">{{ aiEstimateError() }}</p> }
            @if (aiWrittenBy()) { <p class="muted" role="status">{{ aiWrittenBy() }}</p> }
            @for (d of aiDrafts(); track $index) {
              <div class="draft"><div class="row"><strong>{{ d.title }}</strong><span class="spacer"></span>
                <button type="button" class="primary" (click)="createFromDraft(d)" [disabled]="busy() || !libraryId">Bu taslakla oluştur</button></div>
                <app-question-preview [value]="d.body" [answers]="true" />
                @if (d.issues.length) { <ul class="issues">@for (i of d.issues; track $index) { <li>{{ i }}</li> }</ul> }</div>
            }
          }
        </details>
      }
      <div class="card actions" role="group" aria-label="Oluştur">
        <ul class="ready" aria-label="Gerekenler">
          <li [class.on]="!!libraryId">Kütüphane</li><li [class.on]="!!title.trim()">Başlık</li><li [class.on]="!!classification().lessonId">Ders</li>
        </ul>
        <span class="spacer"></span>
        <a class="button quiet" routerLink="/dashboard/icerik">Vazgeç</a>
        <button type="submit" class="primary" [disabled]="busy() || !libraryId || !title.trim() || !classification().lessonId">{{ busy() ? 'Oluşturuluyor…' : 'Oluştur ve yazmaya başla' }}</button></div>
    </form>
  </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [STUDIO_STYLES + `.basics{display:grid;gap:.75rem}.basics h3{margin:0}
    .actions{position:sticky;bottom:.75rem;z-index:2;display:flex;flex-wrap:wrap;gap:.6rem;align-items:center;box-shadow:var(--ds-shadow-hover,var(--ui-shadow-md))}
    .ready{display:flex;flex-wrap:wrap;gap:.4rem;list-style:none;margin:0;padding:0;font-size:.85rem}
    .ready li{display:inline-flex;align-items:center;gap:.35rem;padding:.25rem .7rem;border-radius:999px;background:var(--ds-soft);color:var(--ds-muted)}
    .ready li::before{content:'';width:.5rem;height:.5rem;border-radius:999px;border:1.5px solid currentColor}
    .ready li.on{background:var(--ds-success-soft);color:var(--ds-success);font-weight:600}.ready li.on::before{content:'✓';border:0;width:auto;height:auto;font-size:.8rem}
    .grow{flex:1;min-width:16rem}.ai summary{cursor:pointer;min-height:40px}.draft{border-top:1px dashed var(--ui-brand-soft);padding-top:.75rem;margin-top:.75rem}`]
})
export class ContentNewPage implements OnInit {
  private readonly studio = inject(ContentStudioService);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  readonly libraries = signal<ContentLibrary[]>([]);
  readonly classification = signal<Classification>(emptyClassification());
  readonly busy = signal(false);
  readonly error = signal('');
  readonly issues = signal<BodyIssue[]>([]);
  readonly groups = [...new Set(INTERACTIONS.map(x => x.group))];
  libraryId: string | null = null;
  title = '';
  type = 'single';
  private readonly kind = inject(ActivatedRoute).snapshot.queryParamMap.get('tur');
  readonly stimulus = this.kind === 'ortak-metin';
  readonly mediaTitle: Record<string, string> = { Video: 'Yeni video', Audio: 'Yeni ses / podcast', Document: 'Yeni PDF belge', Lesson: 'Yeni ders sayfası',
    Html5Activity: 'Yeni HTML5 etkinliği', H5P: 'Yeni H5P etkinliği', Game: 'Yeni oyun' };
  readonly form = this.kind === 'test';
  /** F3: media and lesson pages: tur=video, ses, belge, ders-sayfasi. */
  readonly media = ({ video: 'Video', ses: 'Audio', belge: 'Document', 'ders-sayfasi': 'Lesson', html5: 'Html5Activity', h5p: 'H5P', oyun: 'Game' } as Record<string, string>)[this.kind ?? ''] ?? null;

  readonly aiEnabled = signal(false);
  readonly aiBusy = signal(false);
  readonly aiDrafts = signal<{ title: string; body: Record<string, unknown>; issues: string[] }[]>([]);
  readonly aiTypes = ['single', 'multiple', 'trueFalse', 'shortText'];
  aiCount = 3; aiNotes = ''; aiRoute = '';
  readonly aiEstimate = signal<{ queueAhead: number; seconds: number | null; cost: number | null; model: string | null; hosting: string | null } | null>(null);
  readonly aiEstimateError = signal('');
  readonly aiWrittenBy = signal('');

  ngOnInit() {
    this.studio.aiStatus().pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: x => { this.aiEnabled.set(x.enabled); if (x.enabled) this.estimateAi(); }, error: () => undefined });
    this.studio.libraries().pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: list => { const active = list.filter(x => x.isActive); this.libraries.set(active); if (active.length === 1) this.libraryId = active[0].id; },
      error: e => this.error.set(problemText(e))
    });
  }

  /** ADR-005 decision 6: where the drafts would be written, how long it takes and what it costs, before asking. */
  estimateAi() {
    this.aiEstimate.set(null); this.aiEstimateError.set('');
    this.studio.aiEstimate(this.aiRoute || null).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: e => this.aiEstimate.set(e), error: e => this.aiEstimateError.set(problemText(e, 'Tahmin alınamadı.'))
    });
  }

  draftWithAi() {
    const c = this.classification(); if (!c.lessonId) return;
    this.aiBusy.set(true); this.error.set('');
    this.studio.aiDrafts({ lessonId: c.lessonId, topicId: c.topicId, outcomeIds: c.outcomes.map(o => o.nodeId), type: this.type, count: this.aiCount,
      difficulty: c.difficulty, grade: c.grade, notes: this.aiNotes, route: this.aiRoute || null }).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: r => {
        this.aiDrafts.set(r.drafts); this.aiBusy.set(false);
        this.aiWrittenBy.set(`Yazan: ${r.model} (${r.hosting === 'Cloud' ? 'bulut API' : 'kendi sunucumuz'}).`);
      },
      error: e => { this.error.set(problemText(e, 'Taslak yazılamadı.')); this.aiBusy.set(false); }
    });
  }

  /** A draft becomes an ordinary draft question (titled as an AI draft); it still needs a person's edit and review. */
  createFromDraft(draft: { title: string; body: Record<string, unknown> }) {
    if (!this.libraryId) return;
    this.busy.set(true); this.error.set(''); this.issues.set([]);
    this.studio.create({ libraryId: this.libraryId, type: 'Question', title: `YZ taslağı: ${draft.title}`.slice(0, 200), schemaVersion: 1, body: draft.body,
      classification: this.classification() }).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: item => this.router.navigate(['/dashboard/icerik', item.id]),
      error: e => { this.error.set(problemText(e)); this.issues.set(problemIssues(e)); this.busy.set(false); }
    });
  }

  byGroup(group: string) { return INTERACTIONS.filter(x => x.group === group); }

  create() {
    if (!this.libraryId || !this.title.trim()) return;
    this.busy.set(true); this.error.set(''); this.issues.set([]);
    this.studio.create({ libraryId: this.libraryId, type: this.media ?? (this.form ? 'AssessmentForm' : this.stimulus ? 'Stimulus' : 'Question'), title: this.title.trim(), schemaVersion: 1,
      body: this.media === 'Lesson' ? { blocks: [] } : this.media === 'Game' ? newGameBody() : this.media ? {} : this.form ? newFormBody() : this.stimulus ? newStimulusBody() : newQuestionBody(this.type),
      classification: this.classification() }).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: item => this.router.navigate(['/dashboard/icerik', item.id]),
      error: e => { this.error.set(problemText(e)); this.issues.set(problemIssues(e)); this.busy.set(false); }
    });
  }
}
