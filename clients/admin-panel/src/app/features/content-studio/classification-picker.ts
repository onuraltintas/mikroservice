import { Component, DestroyRef, OnInit, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { BLOOM_LABELS, Classification, ContentStudioService, ExamOption, LessonOption, LessonTree, PURPOSE_LABELS, emptyClassification } from './content-studio.service';

/**
 * ADR-002 F1 (decision 07.12.2026): the place of a question in the curriculum, chosen before it is written — exams, grade,
 * lesson, unit, topic (sub-topics in their parent's place), one primary outcome and up to nine secondary ones — and its
 * details (difficulty, Bloom level, purpose; source and year for a past exam question).
 */
@Component({
  selector: 'app-classification-picker', standalone: true, imports: [FormsModule],
  template: `@let c = value();
  <div class="cp">
    @if (error()) { <p role="alert">{{ error() }}</p> }
    <fieldset class="grid"><legend>Müfredattaki yer</legend>
      <div class="exams" role="group" aria-label="Sınavlar">
        <span class="caption">Sınavlar</span>
        @for (e of exams(); track e.code) {
          <label class="check"><input type="checkbox" [checked]="c.examCodes.includes(e.code)" (change)="toggleExam(e.code)">{{ e.name }}</label>
        }
      </div>
      <label>Sınıf<select [ngModel]="c.grade" (ngModelChange)="patch({ grade: $event }); loadLessons()"><option [ngValue]="null">Hepsi</option>
        @for (g of grades; track g) { <option [ngValue]="g">{{ g }}. sınıf</option> }</select></label>
      <label>Ders<select [ngModel]="c.lessonId" (ngModelChange)="chooseLesson($event)" required><option [ngValue]="null">Ders seçin</option>
        @for (l of lessons(); track l.id) { <option [ngValue]="l.id">{{ l.name }}{{ l.examCode ? ' · ' + l.examCode : '' }}{{ l.grade ? ' · ' + l.grade + '. sınıf' : '' }}</option> }</select></label>
      <label>Ünite<select [ngModel]="c.unitId" (ngModelChange)="patch({ unitId: $event, topicId: null })" [disabled]="!tree()"><option [ngValue]="null">Ünite seçin</option>
        @for (u of tree()?.units ?? []; track u.id) { <option [ngValue]="u.id">{{ u.name }}</option> }</select></label>
      <label>Konu<select [ngModel]="c.topicId" (ngModelChange)="patch({ topicId: $event })" [disabled]="!c.unitId"><option [ngValue]="null">Konu seçin</option>
        @for (t of topics(); track t.id) { <option [ngValue]="t.id">{{ t.depth ? '— ' : '' }}{{ t.name }}</option> }</select></label>
    </fieldset>
    @if (tree()) {
      <fieldset><legend>Kazanımlar (bir birincil, en çok dokuz ikincil)</legend>
        <label>Ara<input type="search" [(ngModel)]="search" placeholder="Kod ya da sözcük"></label>
        <label class="check"><input type="checkbox" [(ngModel)]="onlyTopic">Yalnız seçili konuya bağlı kazanımlar</label>
        <div class="outcomes">
          @for (o of outcomes(); track o.id) {
            <div class="outcome">
              <label class="check"><input type="radio" name="primary" [checked]="role(o.id) === 'Primary'" (change)="setOutcome(o.id, 'Primary')">Birincil</label>
              <label class="check"><input type="checkbox" [checked]="role(o.id) === 'Secondary'" (change)="setOutcome(o.id, role(o.id) === 'Secondary' ? null : 'Secondary')" [disabled]="role(o.id) === 'Primary'">İkincil</label>
              <span><strong>{{ o.code }}</strong> {{ o.name }}</span>
            </div>
          } @empty { <p class="hint">Bu süzgece uyan kazanım yok.</p> }
        </div>
      </fieldset>
    }
    <fieldset class="grid"><legend>Soru bilgileri</legend>
      <label>Zorluk<select [ngModel]="c.difficulty" (ngModelChange)="patch({ difficulty: $event })"><option [ngValue]="null">Seçin</option>
        @for (d of [1,2,3,4,5]; track d) { <option [ngValue]="d">{{ d }}</option> }</select></label>
      <label>Bilişsel düzey<select [ngModel]="c.bloom" (ngModelChange)="patch({ bloom: $event })"><option [ngValue]="null">Seçin</option>
        @for (b of blooms; track b[0]) { <option [ngValue]="b[0]">{{ b[1] }}</option> }</select></label>
      <label>Amaç<select [ngModel]="c.purpose" (ngModelChange)="patch({ purpose: $event })"><option [ngValue]="null">Seçin</option>
        @for (p of purposes; track p[0]) { <option [ngValue]="p[0]">{{ p[1] }}</option> }</select></label>
      @if (c.purpose === 'PastExam') {
        <label>Sınav adı<input maxlength="60" [ngModel]="c.sourceExam ?? ''" (ngModelChange)="patch({ sourceExam: $event || null })"></label>
        <label>Yıl<input type="number" min="1950" max="2100" [ngModel]="c.sourceYear" (ngModelChange)="patch({ sourceYear: $event })"></label>
      }
      <label>Tahmini çözüm süresi (sn)<input type="number" min="5" max="3600" [ngModel]="c.estimatedSeconds" (ngModelChange)="patch({ estimatedSeconds: $event })"></label>
      <label class="wide">Anahtar sözcükler (virgülle)<input [ngModel]="c.keywords.join(', ')" (ngModelChange)="setKeywords($event)"></label>
    </fieldset>
  </div>`,
  styles: [`.cp{display:grid;gap:.75rem}fieldset{border:1px solid var(--ui-brand-soft);border-radius:.5rem;padding:.75rem;display:grid;gap:.5rem}
    .grid{grid-template-columns:repeat(auto-fit,minmax(12rem,1fr))}.exams{grid-column:1/-1;display:flex;flex-wrap:wrap;gap:.25rem 1rem;align-items:center}
    .caption{font-weight:600}.wide{grid-column:1/-1}label{display:grid;gap:.25rem}.check{display:flex;align-items:center;gap:.35rem;min-height:40px}
    input,select{font:inherit;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.45rem;min-height:40px;box-sizing:border-box}
    .outcomes{max-height:18rem;overflow:auto;display:grid;gap:.25rem}.outcome{display:grid;grid-template-columns:auto auto 1fr;gap:.5rem;align-items:center;border-bottom:1px solid var(--ui-brand-soft)}
    .hint{color:var(--ui-text-muted)}[role=alert]{color:var(--ui-danger)}`]
})
export class ClassificationPickerComponent implements OnInit {
  private readonly studio = inject(ContentStudioService);
  private readonly destroy = inject(DestroyRef);
  readonly value = input<Classification>(emptyClassification());
  readonly changed = output<Classification>();
  readonly exams = signal<ExamOption[]>([]);
  readonly lessons = signal<LessonOption[]>([]);
  readonly tree = signal<LessonTree | null>(null);
  readonly error = signal('');
  readonly grades = Array.from({ length: 12 }, (_, i) => i + 1);
  readonly blooms = Object.entries(BLOOM_LABELS);
  readonly purposes = Object.entries(PURPOSE_LABELS);
  search = ''; onlyTopic = true;
  private loadedLesson: string | null = null;

  readonly topics = computed(() => {
    const tree = this.tree(); const unit = this.value().unitId;
    if (!tree || !unit) return [];
    const inUnit = tree.topics.filter(t => t.unitId === unit);
    const ordered: { id: string; name: string; depth: number }[] = [];
    const walk = (parent: string | null, depth: number) => {
      for (const t of inUnit.filter(x => x.parentId === parent)) { ordered.push({ id: t.id, name: t.name, depth }); walk(t.id, depth + 1); }
    };
    walk(null, 0);
    return ordered;
  });

  constructor() {
    effect(() => {
      const lesson = this.value().lessonId;
      untracked(() => { if (lesson && lesson !== this.loadedLesson) this.loadTree(lesson); });
    });
  }

  ngOnInit() {
    this.studio.exams().pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: x => this.exams.set(x), error: () => this.fail() });
    this.loadLessons();
  }

  outcomes() {
    const tree = this.tree(); if (!tree) return [];
    const topic = this.value().topicId; const text = this.search.trim().toLocaleLowerCase('tr');
    return tree.outcomes.filter(o => (!this.onlyTopic || !topic || o.topicIds.includes(topic) || this.role(o.id))
      && (!text || o.code.toLocaleLowerCase('tr').includes(text) || o.name.toLocaleLowerCase('tr').includes(text))).slice(0, 200);
  }

  role(id: string) { return this.value().outcomes.find(x => x.nodeId === id)?.role ?? null; }

  setOutcome(id: string, role: 'Primary' | 'Secondary' | null) {
    let list = this.value().outcomes.filter(x => x.nodeId !== id);
    if (role === 'Primary') list = [{ nodeId: id, role }, ...list.map(x => x.role === 'Primary' ? { ...x, role: 'Secondary' as const } : x)];
    else if (role === 'Secondary' && list.filter(x => x.role === 'Secondary').length < 9) list = [...list, { nodeId: id, role }];
    this.patch({ outcomes: list });
  }

  toggleExam(code: string) {
    const list = this.value().examCodes;
    this.patch({ examCodes: list.includes(code) ? list.filter(x => x !== code) : [...list, code] });
    this.loadLessons();
  }

  setKeywords(text: string) { this.patch({ keywords: text.split(',').map(x => x.trim()).filter(Boolean).slice(0, 15) }); }

  chooseLesson(id: string | null) {
    this.patch({ lessonId: id, unitId: null, topicId: null, outcomes: [] });
    this.tree.set(null); this.loadedLesson = null;
    if (id) this.loadTree(id);
  }

  patch(change: Partial<Classification>) { this.changed.emit({ ...this.value(), ...change }); }

  loadLessons() {
    const c = this.value();
    this.studio.lessons(c.examCodes.length === 1 ? c.examCodes[0] : null, c.grade).pipe(takeUntilDestroyed(this.destroy))
      .subscribe({ next: x => this.lessons.set(x), error: () => this.fail() });
  }

  private loadTree(lesson: string) {
    this.loadedLesson = lesson;
    this.studio.tree(lesson).pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: x => this.tree.set(x), error: () => this.fail() });
  }

  private fail() { this.error.set('Müfredat okunamadı. Müfredat servisine şu an ulaşılamıyor olabilir; biraz sonra yeniden deneyin.'); }
}
