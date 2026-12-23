import { Component, DestroyRef, OnInit, computed, inject, input, output, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AssessmentTemplate, ContentItemRow, ContentStudioService, JsonDoc, LessonOption } from './content-studio.service';
import { AssetResolver, RichTextComponent } from './rich-text';
import { problemText } from './studio-ui';

export type FormItem = { contentId: string; versionNo: number; points?: number };
export type FormSection = { id: string; title: string; lessonId?: string | null; timeLimitMinutes?: number | null; items: FormItem[] };
export type FormBody = {
  kind: 'test' | 'mockExam'; templateId?: string | null; instructions?: JsonDoc; timeLimitMinutes?: number | null;
  settings?: { wrongPenalty?: number; shuffleItems?: boolean; shuffleChoices?: boolean; showResults?: string }; sections: FormSection[];
};

/** A new, empty test (assessment/1). */
export function newFormBody(kind: 'test' | 'mockExam' = 'test'): FormBody {
  return { kind, settings: { wrongPenalty: 0.25, shuffleItems: false, shuffleChoices: false, showResults: 'afterClose' }, sections: [{ id: 's1', title: 'Bölüm 1', items: [] }] };
}

/**
 * ADR-002 F2: the test and mock-exam editor. Sections come from a template or by hand; questions are published question
 * versions, added one by one from a search or picked at random from the pool (by count and difficulty), never twice.
 */
@Component({
  selector: 'app-assessment-editor', standalone: true, imports: [FormsModule, RichTextComponent],
  template: `@let f = value();
  <div class="ae">
    <div class="card row">
      <label>Tür<select [ngModel]="f.kind" (ngModelChange)="patch({ kind: $event })"><option value="test">Test</option><option value="mockExam">Deneme sınavı</option></select></label>
      <label class="grow">Şablon<select [ngModel]="f.templateId ?? null" (ngModelChange)="applyTemplate($event)"><option [ngValue]="null">Şablonsuz</option>
        @for (t of templates(); track t.id) { <option [ngValue]="t.id">{{ t.name }} ({{ t.questionCount }} soru)</option> }</select></label>
      <label>Süre (dk)<input type="number" min="1" max="600" [ngModel]="f.timeLimitMinutes" (ngModelChange)="patch({ timeLimitMinutes: $event || null })"></label>
      <label>Yanlış cezası<select [ngModel]="penalty()" (ngModelChange)="setting({ wrongPenalty: $event })">
        <option [ngValue]="0">Yok</option><option [ngValue]="0.25">4 yanlış 1 doğru</option><option [ngValue]="third">3 yanlış 1 doğru</option></select></label>
      <label>Sonuç<select [ngModel]="f.settings?.showResults ?? 'afterClose'" (ngModelChange)="setting({ showResults: $event })">
        <option value="immediately">Hemen</option><option value="afterClose">Test kapanınca</option><option value="never">Gösterme</option></select></label>
      <label class="check"><input type="checkbox" [checked]="!!f.settings?.shuffleItems" (change)="setting({ shuffleItems: $any($event.target).checked })">Soruları karıştır</label>
      <label class="check"><input type="checkbox" [checked]="!!f.settings?.shuffleChoices" (change)="setting({ shuffleChoices: $any($event.target).checked })">Şıkları karıştır</label>
    </div>
    <div class="card"><h3>Yönerge <small>(isteğe bağlı)</small></h3>
      <app-rich-text label="Yönerge" [compact]="true" [value]="f.instructions" [resolve]="resolve()" (changed)="patch({ instructions: $event })" /></div>
    @if (error()) { <p role="alert">{{ error() }}</p> }
    @if (notes().length) { <ul class="notes" role="status">@for (n of notes(); track $index) { <li>{{ n }}</li> }</ul> }
    @if (template(); as t) { <div class="row"><span class="muted">Şablon: {{ total() }} / {{ t.questionCount }} soru</span><span class="spacer"></span>
      <button type="button" class="primary" (click)="fillAll()" [disabled]="busy() || total() >= t.questionCount">Eksikleri havuzdan doldur</button></div> }
    @for (s of f.sections; track s.id; let i = $index) {
      <section class="card sec" [attr.aria-label]="s.title">
        <div class="row">
          <label class="grow">Bölüm adı<input maxlength="80" [ngModel]="s.title" (ngModelChange)="setSection(i, { title: $event })"></label>
          <label>Ders<select [ngModel]="s.lessonId ?? null" (ngModelChange)="setSection(i, { lessonId: $event })"><option [ngValue]="null">Seçin</option>
            @for (l of lessons(); track l.id) { <option [ngValue]="l.id">{{ l.name }}{{ l.examCode ? ' · ' + l.examCode : '' }}{{ l.grade ? ' · ' + l.grade + '. sınıf' : '' }}</option> }</select></label>
          <label>Süre (dk)<input type="number" min="1" max="600" [ngModel]="s.timeLimitMinutes" (ngModelChange)="setSection(i, { timeLimitMinutes: $event || null })"></label>
          <button type="button" (click)="removeSection(i)" [disabled]="f.sections.length <= 1">Bölümü kaldır</button>
        </div>
        <ol class="items">
          @for (q of s.items; track q.contentId; let j = $index) {
            <li><span class="no">{{ number(i, j) }}</span><span class="title">{{ titles()[q.contentId] ?? q.contentId }} <small>sürüm {{ q.versionNo }}</small></span>
              <input type="number" min="0.5" max="100" step="0.5" aria-label="Puan" placeholder="Puan" [ngModel]="q.points" (ngModelChange)="setItem(i, j, { points: $event || undefined })">
              <span class="moves"><button type="button" class="ghost" (click)="moveItem(i, j, -1)" [disabled]="j === 0" aria-label="Yukarı">↑</button>
                <button type="button" class="ghost" (click)="moveItem(i, j, 1)" [disabled]="j === s.items.length - 1" aria-label="Aşağı">↓</button>
                <button type="button" class="ghost" (click)="removeItem(i, j)" aria-label="Sorudan çıkar">✕</button></span></li>
          } @empty { <li class="muted">Bu bölümde soru yok.</li> }
        </ol>
        <div class="row">
          <label>Havuzdan<input type="number" min="1" max="300" [(ngModel)]="pickCount[s.id]" aria-label="Kaç soru"></label>
          <label>Zorluk dağılımı (1–5)<input [(ngModel)]="pickDifficulty[s.id]" placeholder="ör. 2,4,6,4,2" spellcheck="false"></label>
          <button type="button" (click)="fill(i)" [disabled]="busy() || !s.lessonId">Havuzdan doldur</button>
          <span class="spacer"></span>
          <button type="button" (click)="openSearch(i)" [disabled]="!s.lessonId">Soru ara ve ekle</button>
        </div>
        @if (searchFor() === i) {
          <div class="search"><label>Yayımlanmış sorularda ara<input type="search" [(ngModel)]="query" (ngModelChange)="search(i)"></label>
            <ul>@for (r of results(); track r.id) {
              <li><button type="button" (click)="add(i, r)" [disabled]="used().has(r.id)">{{ r.title }} <small>{{ r.topicPath ?? '' }} · zorluk {{ r.difficulty ?? '—' }}</small></button></li>
            } @empty { <li class="muted">Sonuç yok.</li> }</ul></div>
        }
      </section>
    }
    <button type="button" (click)="addSection()" [disabled]="f.sections.length >= 20">Bölüm ekle</button>
  </div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.ae{display:grid;gap:.75rem}.card{padding:1rem;border:1px solid var(--ui-brand-soft);border-radius:.75rem}.row{display:flex;flex-wrap:wrap;gap:.5rem;align-items:end}
    .grow{flex:1;min-width:12rem}.spacer{flex:1}label{display:grid;gap:.25rem}.check{display:flex;align-items:center;gap:.35rem;min-height:40px}
    input,select,button{font:inherit;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.4rem .6rem;min-height:40px;box-sizing:border-box;background:transparent;color:inherit}
    button{cursor:pointer}button.primary{background:var(--ui-brand);color:var(--ui-on-brand,#fff)}button:disabled{opacity:.5}.ghost{border-color:transparent}
    .items{list-style:none;padding:0;display:grid;gap:.25rem}.items li{display:grid;grid-template-columns:2.5rem 1fr 6rem auto;gap:.5rem;align-items:center;border-bottom:1px solid var(--ui-brand-soft)}
    .no{font-variant-numeric:tabular-nums;font-weight:600}.moves{display:flex}.muted,small{color:var(--ui-text-muted)}
    .search ul{list-style:none;padding:0;max-height:16rem;overflow:auto;display:grid;gap:.2rem}.search button{width:100%;text-align:left}
    .notes{margin:0;color:var(--ui-text-muted)}[role=alert]{color:var(--ui-danger)}`]
})
export class AssessmentEditorComponent implements OnInit {
  private readonly studio = inject(ContentStudioService);
  private readonly destroy = inject(DestroyRef);
  readonly value = input.required<FormBody>();
  readonly libraryId = input<string | null>(null);
  readonly resolve = input<AssetResolver>(() => Promise.reject());
  /** Titles of the questions already in the saved form (from its booklet). */
  readonly knownTitles = input<Record<string, string>>({});
  readonly changed = output<FormBody>();
  readonly templates = signal<AssessmentTemplate[]>([]);
  readonly lessons = signal<LessonOption[]>([]);
  readonly results = signal<ContentItemRow[]>([]);
  readonly searchFor = signal<number | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly notes = signal<string[]>([]);
  private readonly added = signal<Record<string, string>>({});
  readonly titles = computed<Record<string, string | undefined>>(() => ({ ...this.knownTitles(), ...this.added() }));
  readonly third = 1 / 3;
  readonly template = computed(() => this.templates().find(t => t.id === this.value().templateId) ?? null);
  readonly total = computed(() => this.value().sections.reduce((sum, s) => sum + s.items.length, 0));
  readonly used = computed(() => new Set(this.value().sections.flatMap(s => s.items.map(i => i.contentId))));
  readonly penalty = computed(() => { const p = this.value().settings?.wrongPenalty ?? 0; return Math.abs(p - 1 / 3) < 0.001 ? this.third : p; });
  pickCount: Record<string, number> = {};
  pickDifficulty: Record<string, string> = {};
  query = '';

  ngOnInit() {
    this.studio.templates().pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: x => this.templates.set(x), error: () => undefined });
    this.studio.lessons(null, null).pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: x => this.lessons.set(x), error: () => this.error.set('Müfredat okunamadı; ders adları gösterilemiyor.') });
  }

  number(section: number, item: number) { return this.value().sections.slice(0, section).reduce((n, s) => n + s.items.length, 0) + item + 1; }
  patch(change: Partial<FormBody>) { this.changed.emit({ ...this.value(), ...change }); }
  setting(change: Record<string, unknown>) { this.patch({ settings: { ...(this.value().settings ?? {}), ...change } }); }
  private sections(map: (list: FormSection[]) => FormSection[]) { this.patch({ sections: map(this.value().sections.map(s => ({ ...s, items: [...s.items] }))) }); }
  setSection(i: number, change: Partial<FormSection>) { this.sections(list => list.map((s, k) => k === i ? { ...s, ...change } : s)); }
  setItem(i: number, j: number, change: Partial<FormItem>) { this.sections(list => { list[i].items[j] = { ...list[i].items[j], ...change }; return list; }); }
  moveItem(i: number, j: number, by: number) { this.sections(list => { const [x] = list[i].items.splice(j, 1); list[i].items.splice(j + by, 0, x); return list; }); }
  removeItem(i: number, j: number) { this.sections(list => { list[i].items.splice(j, 1); return list; }); }
  removeSection(i: number) {
    if (this.value().sections[i].items.length && !window.confirm('Bölüm, içindeki sorularla birlikte kaldırılsın mı?')) return;
    this.sections(list => list.filter((_, k) => k !== i));
  }
  addSection() {
    const used = new Set(this.value().sections.map(s => s.id)); let n = this.value().sections.length + 1; while (used.has('s' + n)) n++;
    this.sections(list => [...list, { id: 's' + n, title: `Bölüm ${n}`, items: [] }]);
  }

  /** A template sets the sections (lesson and title), time and penalty; questions already chosen stay in a section of the same lesson. */
  applyTemplate(id: string | null) {
    const t = this.templates().find(x => x.id === id);
    if (!t) { this.patch({ templateId: null }); return; }
    const current = this.value().sections;
    if (current.some(s => s.items.length) && !window.confirm('Bölümler şablona göre yeniden kurulacak; aynı dersin soruları korunur. Devam edilsin mi?')) return;
    const sections = t.sections.map((s, k) => ({ id: 's' + (k + 1), title: s.title, lessonId: s.lessonId, timeLimitMinutes: s.timeLimitMinutes ?? null,
      items: current.filter(c => c.lessonId === s.lessonId).flatMap(c => c.items).slice(0, s.questionCount) }));
    this.patch({ templateId: t.id, kind: 'mockExam', timeLimitMinutes: t.timeLimitMinutes, sections,
      settings: { ...(this.value().settings ?? {}), wrongPenalty: t.wrongPenalty } });
    for (const s of sections) this.pickCount[s.id] = Math.max(0, (t.sections.find(x => x.lessonId === s.lessonId)?.questionCount ?? 0) - s.items.length);
  }

  /** Fills every section of the template up to its count from the pool. */
  fillAll() {
    const t = this.template(); if (!t) return;
    const wanted = this.value().sections.map((s, i) => ({ i, s, need: (t.sections[i]?.questionCount ?? 0) - s.items.length })).filter(x => x.need > 0 && x.s.lessonId);
    this.pick(wanted.map(x => ({ key: x.s.id, lessonId: x.s.lessonId!, count: x.need })));
  }

  fill(i: number) {
    const s = this.value().sections[i];
    const count = +(this.pickCount[s.id] ?? 0) || 0;
    if (!s.lessonId || count < 1) { this.error.set('Havuzdan kaç soru alınacağını yazın.'); return; }
    const parts = (this.pickDifficulty[s.id] ?? '').split(',').map(x => x.trim()).filter(Boolean).map(Number);
    if (parts.some(x => !Number.isInteger(x) || x < 0)) { this.error.set('Zorluk dağılımı virgülle ayrılmış sayılar olmalı (1. sayı zorluk 1 için).'); return; }
    this.pick([{ key: s.id, lessonId: s.lessonId, count, difficulties: parts.length ? parts : undefined }]);
  }

  private pick(sections: { key: string; lessonId: string; count: number; difficulties?: number[] }[]) {
    if (!sections.length) return;
    this.busy.set(true); this.error.set(''); this.notes.set([]);
    this.studio.pick({ sections, excludeIds: [...this.used()], libraryId: this.libraryId() }).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: result => {
        this.busy.set(false);
        const titles = { ...this.added() }; const notes: string[] = [];
        this.sections(list => {
          for (const picked of result.sections) {
            const target = list.find(s => s.id === picked.key); if (!target) continue;
            for (const item of picked.items) { target.items.push({ contentId: item.contentId, versionNo: item.versionNo }); titles[item.contentId] = item.title; }
            if (picked.shortage) notes.push(`${target.title}: havuzda yeterli yayımlanmış soru yok, ${picked.shortage} soru eksik.`);
            notes.push(...picked.notes.map(n => `${target.title}: ${n}`));
            if (picked.items.some(x => x.stimulusId)) notes.push(`${target.title}: ortak metne bağlı sorular geldi; aynı metnin sorularını yan yana koymayı unutmayın.`);
          }
          return list;
        });
        this.added.set(titles); this.notes.set(notes);
      },
      error: e => { this.busy.set(false); this.error.set(problemText(e)); }
    });
  }

  openSearch(i: number) { this.searchFor.set(this.searchFor() === i ? null : i); this.query = ''; this.search(i); }
  search(i: number) {
    const lesson = this.value().sections[i]?.lessonId; if (!lesson) return;
    this.studio.items({ type: 'Question', status: 'Published', lessonId: lesson, search: this.query.trim() || null, pageSize: 30 })
      .pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: p => this.results.set(p.items.filter(x => x.publishedVersionNo && !x.isRetired)), error: e => this.error.set(problemText(e)) });
  }
  add(i: number, row: ContentItemRow) {
    if (this.used().has(row.id) || !row.publishedVersionNo) return;
    this.added.set({ ...this.added(), [row.id]: row.title });
    this.sections(list => { list[i].items.push({ contentId: row.id, versionNo: row.publishedVersionNo! }); return list; });
  }
}
