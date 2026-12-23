import { Component, DestroyRef, OnInit, computed, effect, inject, input, output, signal, untracked, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { BLOOM_LABELS, Classification, ContentStudioService, ExamOption, LessonOption, LessonTree, PURPOSE_LABELS, emptyClassification } from './content-studio.service';
import { DIFFICULTY_LABELS, NO_EXAM, StageChoice, stageChoices, stageOf } from './curriculum-stages';

let pickers = 0;

/**
 * ADR-002 F1 (decision 07.12.2026): the place of a question in the curriculum, chosen before it is written, and its details.
 * 10.12.2026 (kullanıcı isteği): a wizard instead of a wall of exam check boxes. Stage (Ortaokul, Lise ve YKS, …) → exam →
 * grade (only when the exam's lessons have one) → lesson → unit → topic, each step offering only what the previous one allows;
 * then one primary outcome and up to nine secondary ones, and the question's details. The emitted Classification is unchanged.
 */
@Component({
  selector: 'app-classification-picker', standalone: true, imports: [FormsModule],
  template: `@let c = value();
  <div class="cp">
    @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }

    <section class="panel" [attr.aria-labelledby]="id + '-place'">
      <div class="head">
        <h3 [id]="id + '-place'">Müfredattaki yer</h3>
        <ol class="path" aria-label="Seçilen yer">
          @for (p of path(); track $index) { <li>{{ p }}</li> } @empty { <li class="muted">Kademeyle başlayın</li> }
        </ol>
      </div>

      <div class="step">
        <p class="step-title" [id]="id + '-stage'"><span class="n" [class.done]="!!stage()">1</span> Kademe</p>
        <div class="stages" role="radiogroup" [attr.aria-labelledby]="id + '-stage'">
          @for (s of choices(); track s.stage.key) {
            <label class="stage" [attr.data-tone]="s.stage.tone">
              <input type="radio" [name]="id + '-stage-r'" [checked]="stage() === s.stage.key" (change)="chooseStage(s)">
              <span class="dot" aria-hidden="true"></span>
              <span class="txt"><strong>{{ s.stage.label }}</strong>
                <small>{{ s.stage.hint }} · {{ s.exams.length ? s.exams.length + ' sınav' : s.lessons + ' ders' }}</small></span>
            </label>
          } @empty { <p class="muted" role="status">{{ loading() ? 'Müfredat yükleniyor…' : 'Müfredatta ders yok.' }}</p> }
        </div>
      </div>

      @if (current(); as s) {
        <div class="step">
          <p class="step-title"><span class="n" [class.done]="!!exam()">2</span> Sınav ve ders</p>
          <div class="fields">
            @if (s.exams.length > 1) {
              <label class="field">Sınav
                <select [ngModel]="exam()" (ngModelChange)="chooseExam($event)">
                  <option [ngValue]="null">Sınav seçin</option>
                  @for (e of s.exams; track e.code) { <option [ngValue]="e.code">{{ e.name }} ({{ e.lessons }} ders)</option> }
                </select></label>
            } @else if (s.exams.length === 1) {
              <div class="field"><span>Sınav</span><span class="locked">{{ s.exams[0].name }}</span></div>
            }
            @if (grades().length) {
              <label class="field">Sınıf
                <select [ngModel]="c.grade" (ngModelChange)="chooseGrade($event)">
                  <option [ngValue]="null">Hepsi</option>
                  @for (g of grades(); track g) { <option [ngValue]="g">{{ g }}. sınıf</option> }
                </select></label>
            }
            <label class="field">Ders
              <select [ngModel]="c.lessonId" (ngModelChange)="chooseLesson($event)" [disabled]="!lessonOptions().length" required>
                <option [ngValue]="null">{{ lessonOptions().length ? 'Ders seçin' : 'Önce sınavı seçin' }}</option>
                @for (l of lessonOptions(); track l.id) { <option [ngValue]="l.id">{{ lessonName(l) }}</option> }
              </select></label>
            <label class="field">Ünite
              <select [ngModel]="c.unitId" (ngModelChange)="patch({ unitId: $event, topicId: null })" [disabled]="!tree()">
                <option [ngValue]="null">{{ tree() ? 'Ünite seçin' : 'Önce dersi seçin' }}</option>
                @for (u of tree()?.units ?? []; track u.id) { <option [ngValue]="u.id">{{ u.name }}</option> }
              </select></label>
            <label class="field">Konu
              <select [ngModel]="c.topicId" (ngModelChange)="patch({ topicId: $event })" [disabled]="!c.unitId">
                <option [ngValue]="null">{{ c.unitId ? 'Konu seçin' : 'Önce üniteyi seçin' }}</option>
                @for (t of topics(); track t.id) { <option [ngValue]="t.id">{{ t.depth ? '— '.repeat(t.depth) : '' }}{{ t.name }}</option> }
              </select></label>
          </div>
          @if (exam() && extraExams().length) {
            <details class="extra" [open]="c.examCodes.length > 1">
              <summary>Bu içerik başka sınavlarda da kullanılır <small>(isteğe bağlı)</small></summary>
              <div class="chips" role="group" aria-label="Ek sınavlar">
                @for (e of extraExams(); track e.code) {
                  <button type="button" class="chip" [attr.aria-pressed]="c.examCodes.includes(e.code)" (click)="toggleExtra(e.code)">{{ e.name }}</button>
                }
              </div>
            </details>
          }
        </div>
      }

      @if (tree()) {
        <div class="step">
          <div class="step-head">
            <p class="step-title"><span class="n" [class.done]="primaryCount() > 0">3</span> Kazanımlar</p>
            <span class="counter" role="status">{{ primaryCount() }} birincil · {{ secondaryCount() }}/9 ikincil</span>
          </div>
          <p class="muted small">Bir birincil kazanım seçin; ilgili başka kazanımları ikincil olarak ekleyebilirsiniz (en çok dokuz).</p>
          <div class="tools">
            <label class="field search"><span class="sr-only">Kazanım ara</span>
              <input type="search" [(ngModel)]="search" placeholder="Kod ya da sözcükle ara"></label>
            <label class="switch"><input type="checkbox" [(ngModel)]="onlyTopic"> Yalnız seçili konu ya da üniteye bağlı olanlar</label>
          </div>
          <ul class="outcomes">
            @for (o of outcomes(); track o.id) {
              <li class="outcome" [class.is-primary]="role(o.id) === 'Primary'" [class.is-secondary]="role(o.id) === 'Secondary'">
                <span class="code">{{ o.code }}</span><span class="name">{{ o.name }}</span>
                <span class="roles">
                  <label class="pill"><input type="radio" [name]="id + '-primary'" [checked]="role(o.id) === 'Primary'" (change)="setOutcome(o.id, 'Primary')">Birincil</label>
                  <label class="pill"><input type="checkbox" [checked]="role(o.id) === 'Secondary'" [disabled]="role(o.id) === 'Primary'"
                    (change)="setOutcome(o.id, role(o.id) === 'Secondary' ? null : 'Secondary')">İkincil</label>
                </span>
              </li>
            } @empty { <li class="muted empty">Bu süzgece uyan kazanım yok. Aramayı temizleyin ya da "Yalnız seçili konu ya da üniteye bağlı olanlar"ı kapatın.</li> }
          </ul>
        </div>
      }
    </section>

    <section class="panel" [attr.aria-labelledby]="id + '-info'">
      <h3 [id]="id + '-info'">Soru bilgileri <small class="muted">(isteğe bağlı, sonra da tamamlanabilir)</small></h3>
      <div class="step">
        <p class="step-title" [id]="id + '-diff'">Zorluk</p>
        <div class="segmented" role="radiogroup" [attr.aria-labelledby]="id + '-diff'">
          @for (d of difficulties; track $index) {
            <label class="seg" [attr.data-level]="$index + 1">
              <input type="radio" [name]="id + '-difficulty'" [checked]="c.difficulty === $index + 1" (change)="patch({ difficulty: $index + 1 })">
              <span>{{ $index + 1 }} · {{ d }}</span></label>
          }
          @if (c.difficulty) { <button type="button" class="link" (click)="patch({ difficulty: null })">Temizle</button> }
        </div>
      </div>
      <div class="fields">
        <label class="field">Bilişsel düzey<select [ngModel]="c.bloom" (ngModelChange)="patch({ bloom: $event })"><option [ngValue]="null">Seçin</option>
          @for (b of blooms; track b[0]) { <option [ngValue]="b[0]">{{ b[1] }}</option> }</select></label>
        <label class="field">Amaç<select [ngModel]="c.purpose" (ngModelChange)="patch({ purpose: $event })"><option [ngValue]="null">Seçin</option>
          @for (p of purposes; track p[0]) { <option [ngValue]="p[0]">{{ p[1] }}</option> }</select></label>
        @if (c.purpose === 'PastExam') {
          <label class="field">Sınav adı<input maxlength="60" [ngModel]="c.sourceExam ?? ''" (ngModelChange)="patch({ sourceExam: $event || null })" placeholder="ör. 2024 LGS"></label>
          <label class="field">Yıl<input type="number" min="1950" max="2100" [ngModel]="c.sourceYear" (ngModelChange)="patch({ sourceYear: $event })"></label>
        }
        <label class="field">Tahmini çözüm süresi
          <span class="suffix"><input type="number" min="5" max="3600" [ngModel]="c.estimatedSeconds" (ngModelChange)="patch({ estimatedSeconds: $event })"><span aria-hidden="true">sn</span></span></label>
      </div>
      <div class="field wide">
        <label [for]="id + '-kw'">Anahtar sözcükler</label>
        <div class="tags">
          @for (k of c.keywords; track k) { <span class="tag">{{ k }}<button type="button" [attr.aria-label]="k + ' sözcüğünü kaldır'" (click)="removeKeyword(k)">×</button></span> }
          <input [id]="id + '-kw'" [(ngModel)]="keyword" (keydown.enter)="addKeyword($event)" (keydown.comma)="addKeyword($event)" (blur)="addKeyword()"
            [placeholder]="c.keywords.length ? '' : 'Yazıp Enter’a basın'" [disabled]="c.keywords.length >= 15">
        </div>
        <small class="muted">En çok 15 sözcük; aramada ve havuzdan seçerken kullanılır.</small>
      </div>
    </section>
  </div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`
    :host{display:block}
    .cp{display:grid;gap:1rem}
    .panel{background:var(--ds-surface,var(--ui-surface));border-radius:var(--ds-radius-card,16px);box-shadow:var(--ds-shadow-raised,var(--ui-shadow-sm));padding:1.25rem;display:grid;gap:1.1rem}
    h3{margin:0;font-size:1.05rem;font-weight:700;color:var(--ds-text,var(--ui-text))}
    .head{display:flex;flex-wrap:wrap;gap:.5rem 1rem;align-items:center;justify-content:space-between}
    .path{display:flex;flex-wrap:wrap;gap:.25rem;list-style:none;margin:0;padding:0;font-size:.875rem}
    .path li{background:var(--ds-soft,var(--ui-surface-muted));color:var(--ds-text,var(--ui-text));border-radius:999px;padding:.2rem .7rem}
    .path li+li::before{content:'›';margin-right:.4rem;color:var(--ds-muted,var(--ui-text-muted))}
    .muted{color:var(--ds-muted,var(--ui-text-muted))}.small{font-size:.875rem;margin:0}
    .step{display:grid;gap:.6rem}
    .step-head{display:flex;flex-wrap:wrap;justify-content:space-between;align-items:center;gap:.5rem}
    .step-title{margin:0;font-weight:600;display:flex;align-items:center;gap:.5rem;color:var(--ds-text,var(--ui-text))}
    .n{display:inline-grid;place-items:center;width:1.6rem;height:1.6rem;border-radius:999px;font-size:.8rem;font-weight:700;
      background:var(--ds-soft,var(--ui-surface-muted));color:var(--ds-text,var(--ui-text));transition:background-color .2s ease,color .2s ease}
    .n.done{background:var(--ds-primary,var(--ui-brand));color:var(--ds-on-primary,#fff)}
    .stages{display:grid;grid-template-columns:repeat(auto-fill,minmax(12.5rem,1fr));gap:.6rem}
    .stage{--tone:var(--ds-muted);--tone-soft:var(--ds-soft);position:relative;display:flex;gap:.65rem;align-items:center;cursor:pointer;min-height:56px;
      padding:.7rem .85rem;border-radius:12px;border:1.5px solid var(--ds-line,var(--ui-border));background:var(--ds-surface,var(--ui-surface));
      transition:border-color .15s ease,background-color .15s ease,transform .15s ease,box-shadow .15s ease}
    .stage[data-tone=info]{--tone:var(--ds-info);--tone-soft:var(--ds-info-soft)}
    .stage[data-tone=violet]{--tone:var(--ds-violet);--tone-soft:var(--ds-violet-soft)}
    .stage[data-tone=success]{--tone:var(--ds-success);--tone-soft:var(--ds-success-soft)}
    .stage[data-tone=orange]{--tone:var(--ds-orange);--tone-soft:var(--ds-orange-soft)}
    .stage[data-tone=honey]{--tone:var(--ds-warning);--tone-soft:var(--ds-warning-soft)}
    .stage:hover{border-color:var(--tone);transform:translateY(-2px);box-shadow:var(--ds-shadow,none)}
    .stage:has(input:checked){border-color:var(--tone);background:var(--tone-soft)}
    .stage:has(input:focus-visible){outline:2px solid var(--ds-focus,var(--ui-brand));outline-offset:2px}
    .stage input,.seg input,.pill input{position:absolute;opacity:0;width:1px;height:1px}
    .dot{width:.8rem;height:.8rem;border-radius:999px;background:var(--tone);flex:none;box-shadow:0 0 0 4px var(--tone-soft)}
    .txt{display:grid;gap:.1rem}.txt strong{color:var(--ds-text,var(--ui-text))}.txt small{color:var(--ds-muted,var(--ui-text-muted));font-size:.8rem}
    .fields{display:grid;grid-template-columns:repeat(auto-fit,minmax(13rem,1fr));gap:.75rem}
    .field{display:grid;gap:.3rem;font-size:.875rem;font-weight:600;color:var(--ds-text,var(--ui-text))}.field.wide{grid-column:1/-1}
    .locked{display:flex;align-items:center;min-height:44px;padding:0 .85rem;border-radius:10px;background:var(--ds-soft,var(--ui-surface-muted));font-weight:500}
    .chips{display:flex;flex-wrap:wrap;gap:.4rem;padding-top:.25rem}
    .chip{font:inherit;font-size:.875rem;min-height:40px;padding:.3rem .85rem;border-radius:999px;border:1px solid var(--ds-line);background:var(--ds-surface);color:var(--ds-text);cursor:pointer;transition:background-color .15s ease,border-color .15s ease}
    .chip:hover{border-color:var(--ds-field)}.chip[aria-pressed=true]{background:var(--ds-primary);border-color:var(--ds-primary);color:var(--ds-on-primary)}
    .chip:focus-visible,.link:focus-visible{outline:2px solid var(--ds-focus);outline-offset:2px}
    .counter{font-size:.8rem;font-weight:600;padding:.2rem .65rem;border-radius:999px;background:var(--ds-info-soft);color:var(--ds-info);font-variant-numeric:tabular-nums}
    .tools{display:flex;flex-wrap:wrap;gap:.5rem 1rem;align-items:center}.search{flex:1;min-width:14rem}
    .switch{display:flex;align-items:center;gap:.45rem;min-height:44px;font-size:.875rem;cursor:pointer}
    .switch input{accent-color:var(--ds-primary);width:1.1rem;height:1.1rem}
    .outcomes{list-style:none;margin:0;padding:0;display:grid;gap:.35rem;max-height:22rem;overflow:auto;scrollbar-gutter:stable}
    .outcome{display:grid;grid-template-columns:auto minmax(0,1fr) auto;gap:.65rem;align-items:center;padding:.5rem .65rem;border-radius:10px;
      border:1px solid var(--ds-line);background:var(--ds-surface);transition:background-color .15s ease,border-color .15s ease}
    .outcome.is-primary{border-color:var(--ds-success);background:var(--ds-success-soft)}.outcome.is-secondary{border-color:var(--ds-info);background:var(--ds-info-soft)}
    .code{font-family:var(--ui-font-mono,monospace);font-size:.78rem;font-weight:600;padding:.15rem .45rem;border-radius:6px;background:var(--ds-soft);color:var(--ds-text);white-space:nowrap}
    .name{font-size:.9rem;color:var(--ds-text)}
    .roles{display:flex;gap:.3rem}
    .pill{position:relative;display:inline-flex;align-items:center;min-height:36px;padding:0 .75rem;border-radius:999px;border:1px solid var(--ds-line);font-size:.8rem;font-weight:600;cursor:pointer;background:var(--ds-surface);color:var(--ds-text)}
    .pill:has(input:checked){background:var(--ds-primary);border-color:var(--ds-primary);color:var(--ds-on-primary)}
    .pill:has(input:disabled){opacity:.45;cursor:not-allowed}.pill:has(input:focus-visible){outline:2px solid var(--ds-focus);outline-offset:2px}
    .empty{padding:.75rem;border:1px dashed var(--ds-line);border-radius:10px}
    @media (max-width: 640px){.outcome{grid-template-columns:auto minmax(0,1fr)}.roles{grid-column:1/-1}}
    .segmented{display:flex;flex-wrap:wrap;gap:.4rem;align-items:center}
    .seg{position:relative;cursor:pointer}
    .seg span{display:inline-flex;align-items:center;min-height:40px;padding:0 .85rem;border-radius:999px;border:1px solid var(--ds-line);font-size:.85rem;background:var(--ds-surface);color:var(--ds-text);transition:background-color .15s ease,border-color .15s ease}
    .seg:hover span{border-color:var(--ds-field)}
    .seg[data-level='1'],.seg[data-level='2']{--tone:var(--ds-success);--tone-soft:var(--ds-success-soft)}
    .seg[data-level='3']{--tone:var(--ds-warning);--tone-soft:var(--ds-warning-soft)}
    .seg[data-level='4'],.seg[data-level='5']{--tone:var(--ds-danger);--tone-soft:var(--ds-danger-soft)}
    .seg:has(input:checked) span{border-color:var(--tone);background:var(--tone-soft);color:var(--tone);font-weight:700}
    .seg:has(input:focus-visible) span{outline:2px solid var(--ds-focus);outline-offset:2px}
    .link{font:inherit;font-size:.85rem;background:none;border:0;color:var(--ds-link,var(--ui-text));text-decoration:underline;cursor:pointer;min-height:40px}
    .suffix{position:relative;display:block}.suffix input{padding-right:2.6rem}
    .suffix span{position:absolute;right:.8rem;top:50%;transform:translateY(-50%);color:var(--ds-muted);font-weight:400}
    .tags{display:flex;flex-wrap:wrap;gap:.35rem;align-items:center;min-height:44px;padding:.3rem .4rem;border-radius:10px;border:1px solid var(--ds-line);background:var(--ds-surface)}
    .tags:focus-within{border-color:var(--ds-focus);box-shadow:0 0 0 3px color-mix(in srgb,var(--ds-accent,#F2B33D) 45%,transparent)}
    .tags input,.tags input:focus-visible{flex:1;min-width:8rem;border:0!important;outline:none!important;box-shadow:none!important;background:transparent!important;min-height:36px!important;padding:.2rem .4rem!important}
    .tag{display:inline-flex;align-items:center;gap:.2rem;padding:.15rem .25rem .15rem .6rem;border-radius:999px;background:var(--ds-violet-soft);color:var(--ds-violet);font-size:.85rem;font-weight:500}
    .tag button{font:inherit;border:0;background:none;color:inherit;cursor:pointer;width:28px;height:28px;border-radius:999px}.tag button:hover{background:color-mix(in srgb,currentColor 12%,transparent)}
    .alert{margin:0;padding:.75rem 1rem;border-radius:10px;background:var(--ds-danger-soft);color:var(--ds-danger)}
    @media (prefers-reduced-motion: reduce){*{transition:none!important}.stage:hover{transform:none}}
  `]
})
export class ClassificationPickerComponent implements OnInit {
  private readonly studio = inject(ContentStudioService);
  private readonly destroy = inject(DestroyRef);
  readonly value = input<Classification>(emptyClassification());
  readonly changed = output<Classification>();
  readonly id = `cp${++pickers}`;
  readonly exams = signal<ExamOption[]>([]);
  readonly lessons = signal<LessonOption[]>([]);
  readonly tree = signal<LessonTree | null>(null);
  readonly error = signal('');
  readonly loading = signal(true);
  readonly blooms = Object.entries(BLOOM_LABELS);
  readonly purposes = Object.entries(PURPOSE_LABELS);
  readonly difficulties = DIFFICULTY_LABELS;
  search = ''; onlyTopic = true; keyword = '';
  private loadedLesson: string | null = null;
  /** The stage the author picked; otherwise the stage of the chosen exam or lesson. */
  private readonly pickedStage = signal<string | null>(null);
  /** The exam the author picked when the classification names none (an older question with only a lesson). */
  private readonly pickedExam = signal<string | null>(null);

  readonly choices = computed(() => stageChoices(this.exams(), this.lessons()));

  /**
   * The exam the lessons are listed for: the first of the classification's exams, else the chosen lesson's. An older item
   * whose lesson belongs to none of its exams (e.g. LGS with AYT Matematik, 11.12.2026 live test) follows its lesson, so
   * the stage, exam and lesson boxes show what is saved instead of an empty lesson.
   */
  readonly exam = computed(() => {
    const c = this.value();
    const lesson = this.lessons().find(l => l.id === c.lessonId);
    if (lesson && !c.examCodes.includes(lesson.examCode ?? NO_EXAM)) return lesson.examCode ?? NO_EXAM;
    if (c.examCodes.length) return c.examCodes[0];
    return lesson ? (lesson.examCode ?? NO_EXAM) : this.pickedExam();
  });

  readonly stage = computed(() => this.pickedStage() ?? (this.exam() ? stageOf(this.exam()).key : null));
  readonly current = computed<StageChoice | null>(() => this.choices().find(s => s.stage.key === this.stage()) ?? null);

  readonly examLessons = computed(() => {
    const exam = this.exam(); const s = this.current();
    if (!s) return [];
    if (s.stage.key === 'okul') return this.lessons().filter(l => l.examCode === null);
    return exam ? this.lessons().filter(l => (l.examCode ?? NO_EXAM) === exam) : [];
  });
  readonly grades = computed(() => [...new Set(this.examLessons().map(l => l.grade).filter((g): g is number => g !== null))].sort((a, b) => a - b));
  readonly lessonOptions = computed(() => {
    const grade = this.value().grade;
    return this.examLessons().filter(l => grade === null || l.grade === null || l.grade === grade);
  });
  readonly extraExams = computed(() => (this.current()?.exams ?? []).filter(e => e.code !== this.exam()));

  readonly path = computed(() => {
    const c = this.value(); const s = this.current(); const t = this.tree();
    const parts: string[] = [];
    if (s) parts.push(s.stage.label);
    const exam = s?.exams.find(e => e.code === this.exam());
    if (exam && s && s.exams.length > 1) parts.push(exam.name);
    if (c.grade) parts.push(`${c.grade}. sınıf`);
    const lesson = this.lessons().find(l => l.id === c.lessonId);
    if (lesson) parts.push(lesson.name);
    const unit = t?.units.find(u => u.id === c.unitId); if (unit) parts.push(unit.name);
    const topic = t?.topics.find(x => x.id === c.topicId); if (topic) parts.push(topic.name);
    return parts;
  });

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

  readonly primaryCount = computed(() => this.value().outcomes.filter(o => o.role === 'Primary').length);
  readonly secondaryCount = computed(() => this.value().outcomes.filter(o => o.role === 'Secondary').length);

  constructor() {
    effect(() => {
      const lesson = this.value().lessonId;
      untracked(() => {
        if (lesson && lesson !== this.loadedLesson) this.loadTree(lesson);
        if (!lesson && this.loadedLesson) { this.loadedLesson = null; this.tree.set(null); }
      });
    });
  }

  ngOnInit() {
    this.studio.exams().pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: x => this.exams.set(x), error: () => this.fail() });
    // One read of every lesson: the wizard filters them by stage, exam and grade without asking again.
    this.studio.lessons(null, null).pipe(takeUntilDestroyed(this.destroy))
      .subscribe({ next: x => { this.lessons.set(x); this.loading.set(false); }, error: () => { this.loading.set(false); this.fail(); } });
  }

  lessonName(l: LessonOption) { return l.name + (l.grade && !this.value().grade ? ` · ${l.grade}. sınıf` : ''); }

  chooseStage(choice: StageChoice) {
    this.pickedStage.set(choice.stage.key);
    this.pickedExam.set(null);
    const only = choice.exams.length === 1 ? choice.exams[0].code : null;
    if (choice.stage.key === 'okul') this.pickedExam.set(NO_EXAM);
    this.patch({ examCodes: only ? [only] : [], grade: null, lessonId: only ? this.singleLesson(only) : null, unitId: null, topicId: null, outcomes: [] });
  }

  chooseExam(code: string | null) {
    this.pickedExam.set(code);
    this.patch({ examCodes: code ? [code] : [], grade: null, lessonId: code ? this.singleLesson(code) : null, unitId: null, topicId: null, outcomes: [] });
  }

  chooseGrade(grade: number | null) {
    const lesson = this.lessons().find(l => l.id === this.value().lessonId);
    const keep = !lesson || grade === null || lesson.grade === null || lesson.grade === grade;
    this.patch(keep ? { grade } : { grade, lessonId: null, unitId: null, topicId: null, outcomes: [] });
  }

  chooseLesson(id: string | null) {
    this.patch({ lessonId: id, unitId: null, topicId: null, outcomes: [] });
  }

  toggleExtra(code: string) {
    const [first, ...rest] = this.value().examCodes.length ? this.value().examCodes : [this.exam()!];
    const extras = rest.includes(code) ? rest.filter(x => x !== code) : [...rest, code];
    this.patch({ examCodes: [first, ...extras].filter(x => !!x && x !== NO_EXAM) });
  }

  outcomes() {
    const tree = this.tree(); if (!tree) return [];
    const { topicId: topic, unitId: unit } = this.value(); const text = this.search.trim().toLocaleLowerCase('tr');
    // 10.12.2026: with a unit but no topic yet, the unit's outcomes (not the whole lesson's) are offered.
    const unitTopics = unit && !topic ? new Set(tree.topics.filter(t => t.unitId === unit).map(t => t.id)) : null;
    const near = (o: { topicIds: string[] }) => topic ? o.topicIds.includes(topic) : !unitTopics || o.topicIds.some(t => unitTopics.has(t));
    return tree.outcomes.filter(o => (!this.onlyTopic || near(o) || this.role(o.id))
      && (!text || o.code.toLocaleLowerCase('tr').includes(text) || o.name.toLocaleLowerCase('tr').includes(text))).slice(0, 200);
  }

  role(id: string) { return this.value().outcomes.find(x => x.nodeId === id)?.role ?? null; }

  setOutcome(id: string, role: 'Primary' | 'Secondary' | null) {
    let list = this.value().outcomes.filter(x => x.nodeId !== id);
    if (role === 'Primary') list = [{ nodeId: id, role }, ...list.map(x => x.role === 'Primary' ? { ...x, role: 'Secondary' as const } : x)];
    else if (role === 'Secondary' && list.filter(x => x.role === 'Secondary').length < 9) list = [...list, { nodeId: id, role }];
    this.patch({ outcomes: list });
  }

  addKeyword(event?: Event) {
    event?.preventDefault();
    const words = this.keyword.split(',').map(x => x.trim()).filter(Boolean);
    this.keyword = '';
    if (!words.length) return;
    const list = [...this.value().keywords];
    for (const w of words) if (!list.some(x => x.toLocaleLowerCase('tr') === w.toLocaleLowerCase('tr'))) list.push(w);
    this.patch({ keywords: list.slice(0, 15) });
  }

  removeKeyword(word: string) { this.patch({ keywords: this.value().keywords.filter(x => x !== word) }); }

  /** Kept for callers that type keywords as one comma-separated line. */
  setKeywords(text: string) { this.patch({ keywords: text.split(',').map(x => x.trim()).filter(Boolean).slice(0, 15) }); }

  patch(change: Partial<Classification>) { this.changed.emit({ ...this.value(), ...change }); }

  /** An exam with a single lesson needs no lesson choice (every ÖABT branch, for example). */
  private singleLesson(exam: string): string | null {
    const lessons = this.lessons().filter(l => (l.examCode ?? NO_EXAM) === exam);
    return lessons.length === 1 ? lessons[0].id : null;
  }

  private loadTree(lesson: string) {
    this.loadedLesson = lesson;
    this.tree.set(null);
    this.studio.tree(lesson).pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: x => this.tree.set(x), error: () => this.fail() });
  }

  private fail() { this.error.set('Müfredat okunamadı. Müfredat servisine şu an ulaşılamıyor olabilir; biraz sonra yeniden deneyin.'); }
}
