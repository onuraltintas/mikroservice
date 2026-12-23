import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import {
  Favorite, LearningApi, Note, OutcomeMastery, TEST_ROLES, TeacherItem, TestHistoryRow, TopicItem, TopicPage, TopicProgress, TopicSection,
  lessonTone, minutesText, percentText
} from '../learning-api';
import { problem } from '../session';
import { TutorApi } from '../tutor-api';

type StepState = 'done' | 'now' | 'next';
interface Step { section: TopicSection; state: StepState; done: number; minutes: number }

/**
 * Konu sayfası (11.12.2026 design): the topic as steps in the order of its package (anlatım → etkinlik → alıştırma →
 * konu testi). The first step with something left is "şimdi" and opens its next item; finished steps are ticked.
 * Beside it: the topic's outcomes the student has practised, the study helper, the student's notes, the teacher's
 * items and the tests taken here.
 */
@Component({
  selector: 'mo-topic', standalone: true, imports: [RouterLink],
  template: `@if (page(); as p) {
      <nav class="crumbs" aria-label="Konum"><a routerLink="/derslerim">Derslerim</a><span aria-hidden="true">›</span>
        <a [routerLink]="['/ders', p.lessonId]">{{ p.lessonName }}</a><span aria-hidden="true">›</span><span>{{ p.unitName }}</span></nav>

      <header class="card topic-head reveal">
        <div class="head-text">
          <span class="tag" [attr.data-tone]="tone()">{{ p.lessonName }}</span>
          <h1>{{ p.name }}</h1>
          <p class="muted">{{ steps().length }} adım{{ totalMinutes() ? ' · yaklaşık ' + minutes(totalMinutes()) : '' }} · {{ doneSteps() }} adım bitti</p>
        </div>
        <div class="head-side">
          <span class="progress-label">Konu ilerlemesi <strong>{{ percent(progressPercent()) }}</strong></span>
          <span class="bar-track" role="progressbar" aria-label="Konu ilerlemesi" aria-valuemin="0" aria-valuemax="100" [attr.aria-valuenow]="progressPercent()">
            <span class="bar-fill" [style.width.%]="progressPercent()"></span></span>
          <div class="head-actions">
            <button type="button" (click)="adaptive()" [disabled]="busy()">Bana göre soru çöz</button>
            <button type="button" (click)="toggleFavorite()" [attr.aria-pressed]="!!favorite()">{{ favorite() ? 'Takipten çıkar' : 'Takibe al' }}</button>
          </div>
        </div>
      </header>
      @if (completed()) {
        <p class="ok" role="status">Bu konuyu tamamladın{{ $safeNavigationMigration(progress()?.bestScorePercent) !== null && $safeNavigationMigration(progress()?.bestScorePercent) !== undefined ? '; en iyi testin ' + percent(progress()!.bestScorePercent) : '' }}. İstediğin adımı yeniden açabilirsin.</p>
      }
      @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }

      <div class="topic-grid">
        <ol class="steps" aria-label="Konunun adımları">
          @for (s of steps(); track s.section.role; let i = $index) {
            <li class="step card reveal" [attr.data-state]="s.state" [attr.aria-current]="s.state === 'now' ? 'step' : null" [style.animation-delay.ms]="Math.min(i * 60, 300)">
              <span class="dot" aria-hidden="true">
                @if (s.state === 'done') { <svg viewBox="0 0 24 24"><path d="M5 12.5l4.5 4.5L19 7.5"/></svg> } @else { {{ i + 1 }} }
              </span>
              <div class="step-body">
                <p class="step-kicker">{{ i + 1 }}. {{ s.section.name }} · {{ stateText(s) }}</p>
                <ul class="items">
                  @for (item of s.section.items; track item.id) {
                    <li>
                      @if (isTest(item)) {
                        <button type="button" class="item" (click)="startTest(item)" [disabled]="busy()">
                          <span class="name">{{ item.title }}</span>
                          @if (done(item.id)) { <span class="chip done">Çözdün</span> }
                          <span class="chip go">{{ done(item.id) ? 'Yeniden çöz' : 'Teste başla' }}</span></button>
                      } @else {
                        <a class="item" [routerLink]="['/icerik', item.id]">
                          <span class="name">{{ item.title }}</span>
                          <span class="muted">{{ typeName(item.contentType) }}{{ item.estimatedMinutes ? ', ' + minutes(item.estimatedMinutes) : '' }}{{ noteCount(item.id) ? ', ' + noteCount(item.id) + ' not' : '' }}</span>
                          @if (done(item.id)) { <span class="chip done">Bitti</span> }
                          @else if (item.id === nextItem()?.id) { <span class="chip go">Başla</span> }
                        </a>
                      }
                    </li>
                  }
                </ul>
              </div>
            </li>
          }
        </ol>

        <aside class="side-col" aria-label="Konuyla ilgili">
          @if (outcomes().length) {
            <section class="card reveal" aria-labelledby="outcomes-title">
              <h2 id="outcomes-title">Bu konunun kazanımları</h2>
              <ul class="plain">@for (o of outcomes(); track o.outcomeId) {
                <li class="outcome" [attr.data-level]="o.level"><span class="o-name">{{ o.name }}</span><span class="o-level">{{ levelText(o) }}</span></li> }</ul>
            </section>
          }
          @if (tutor.enabled()) {
            <section class="card help reveal" aria-labelledby="help-title">
              <h2 id="help-title">Takıldın mı?</h2>
              <p>Çalışma yardımcısı bu konunun anlatımından cevap verir.</p>
              <a class="button primary" [routerLink]="['/yardimci', p.topicId]">Çalışma yardımcısına sor</a>
            </section>
          }
          @if (notes().length) {
            <section class="card reveal" aria-labelledby="notes-title">
              <h2 id="notes-title">Notların</h2>
              <ul class="plain">@for (n of notes(); track n.id) {
                <li><a class="note" [routerLink]="['/icerik', n.itemId]">@if (n.atSeconds !== null) { <span class="at">{{ clock(n.atSeconds) }}</span> }<span>{{ n.text }}</span></a></li> }</ul>
            </section>
          }
          @if (teacherItems().length) {
            <section class="card reveal" aria-labelledby="from-teacher">
              <h2 id="from-teacher">Öğretmeninden</h2>
              <ul class="items">@for (t of teacherItems(); track t.contentId) {
                <li><a class="item" [routerLink]="['/icerik', t.contentId]" [queryParams]="{ ogretmen: p.topicId }">
                  <span class="name">{{ t.title }}</span><span class="muted">{{ typeName(t.type) }}, {{ t.className }}</span></a></li> }</ul>
            </section>
          }
          @if (history().length) {
            <section class="card reveal" aria-labelledby="hist">
              <h2 id="hist">Bu konudaki testlerin</h2>
              <ul class="items">@for (h of history(); track h.id) {
                <li><a class="item" [routerLink]="['/test', h.id, 'sonuc']"><span class="name">{{ date(h.submittedAt) }}</span>
                  <span class="muted">{{ h.correct }} doğru, {{ h.wrong }} yanlış, {{ h.empty }} boş</span><span class="chip">{{ percent(h.percent) }}</span></a></li> }</ul>
            </section>
          }
        </aside>
      </div>
    } @else if (error()) { <p class="alert" role="alert">{{ error() }}</p> } @else { <p class="muted" role="status">Konu yükleniyor…</p> }`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`
    .topic-head{display:grid;grid-template-columns:minmax(0,1.4fr) minmax(0,1fr);gap:20px;align-items:center;margin-bottom:16px}
    .topic-head h1{margin:8px 0 4px}.head-text p{margin:0}
    .head-side{display:grid;gap:10px}.progress-label{display:flex;justify-content:space-between;font-size:15px}
    .head-actions{display:flex;flex-wrap:wrap;gap:8px}
    .tag{display:inline-block;padding:3px 10px;border-radius:6px;font-size:14px;font-weight:700}
    .tag[data-tone='math']{background:var(--ds-math-bg);color:var(--ds-math-fg)}.tag[data-tone='turkish']{background:var(--ds-turkish-bg);color:var(--ds-turkish-fg)}
    .tag[data-tone='science']{background:var(--ds-science-bg);color:var(--ds-science-fg)}.tag[data-tone='history']{background:var(--ds-history-bg);color:var(--ds-history-fg)}
    .tag[data-tone='violet']{background:var(--mo-violet-bg);color:var(--mo-violet-fg)}
    .topic-grid{display:grid;grid-template-columns:minmax(0,1fr) 340px;gap:20px;align-items:start}
    .steps{list-style:none;margin:0;padding:0;display:grid;gap:12px;position:relative}
    .step{display:grid;grid-template-columns:44px minmax(0,1fr);gap:14px;padding:16px 18px;border:2px solid transparent}
    .step[data-state='now']{border-color:var(--ds-primary)}
    .dot{display:grid;place-items:center;width:40px;height:40px;border-radius:50%;font-weight:700;background:var(--ds-soft);color:var(--ds-primary)}
    .step[data-state='now'] .dot{background:var(--ds-primary);color:var(--ds-on-primary)}
    .step[data-state='done'] .dot{background:var(--ds-success-soft);color:var(--ds-success)}
    .dot svg{width:22px;height:22px;fill:none;stroke:currentColor;stroke-width:2.6;stroke-linecap:round;stroke-linejoin:round}
    .step-kicker{margin:8px 0 6px;font-size:14px;font-weight:600;color:var(--ds-muted)}
    .step[data-state='now'] .step-kicker{color:var(--ds-primary)}
    .items{list-style:none;margin:0;padding:0;display:grid;gap:6px}
    .item{display:flex;flex-wrap:wrap;gap:6px 12px;align-items:center;width:100%;text-align:left;padding:12px 14px;border-radius:var(--ds-radius-control);
      color:var(--ds-text);text-decoration:none;min-height:44px;background:var(--ds-bg);border:1px solid transparent}
    .item:hover{border-color:var(--ds-primary)}.item .name{flex:1;min-width:12rem;font-weight:600}
    .chip.go{background:var(--ds-primary);color:var(--ds-on-primary)}
    .side-col{display:grid;gap:16px}.side-col h2{font-size:17px;margin:0 0 10px}
    .plain{list-style:none;margin:0;padding:0;display:grid;gap:8px}
    .outcome{display:grid;gap:2px;padding:10px 12px;border-radius:var(--ds-radius-control);background:var(--ds-bg)}
    .outcome[data-level='Gap']{background:var(--ds-warning-soft);color:var(--ds-warning)}
    .outcome[data-level='Mastered']{background:var(--ds-success-soft);color:var(--ds-success)}
    .o-name{font-weight:600;color:inherit}.o-level{font-size:14px}
    .help{background:var(--mo-hero);color:var(--mo-on-hero);border-color:transparent}.help p{color:var(--mo-hero-muted);margin:0 0 12px}
    .help .button.primary{background:var(--ds-accent);border-color:var(--ds-accent);color:var(--ds-on-accent)}
    .note{display:flex;gap:8px;padding:8px 10px;border-radius:var(--ds-radius-control);background:var(--ds-bg);color:var(--ds-text);text-decoration:none;min-height:44px;align-items:center}
    .at{font-weight:700;color:var(--ds-primary);font-variant-numeric:tabular-nums}
    @media (max-width:960px){.topic-grid,.topic-head{grid-template-columns:1fr}}
    @media (max-width:520px){.step{grid-template-columns:1fr}.dot{width:34px;height:34px}}`]
})
export class TopicPageComponent {
  private readonly api = inject(LearningApi);
  private readonly router = inject(Router);
  readonly tutor = inject(TutorApi);
  readonly id = input.required<string>();
  readonly page = signal<TopicPage | null>(null);
  readonly progress = signal<TopicProgress | null>(null);
  readonly history = signal<TestHistoryRow[]>([]);
  readonly favorite = signal<Favorite | null>(null);
  readonly teacherItems = signal<TeacherItem[]>([]);
  readonly notes = signal<Note[]>([]);
  readonly outcomes = signal<OutcomeMastery[]>([]);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly percent = percentText;
  readonly minutes = minutesText;
  readonly Math = Math;

  readonly tone = computed(() => lessonTone(this.page()?.lessonName ?? ''));
  readonly completed = computed(() => this.progress()?.status === 'Completed');
  /** The first item not finished yet, in the package's order. */
  readonly nextItem = computed(() => this.page()?.sections.flatMap(s => s.items).find(item => !this.done(item.id)) ?? null);
  readonly steps = computed<Step[]>(() => {
    const sections = this.page()?.sections ?? [];
    let nowGiven = false;
    return sections.map(section => {
      const done = section.items.filter(item => this.done(item.id)).length;
      let state: StepState = 'next';
      if (done === section.items.length) state = 'done';
      else if (!nowGiven) { state = 'now'; nowGiven = true; }
      return { section, state, done, minutes: section.items.reduce((sum, item) => sum + (item.estimatedMinutes ?? 0), 0) };
    });
  });
  readonly doneSteps = computed(() => this.steps().filter(s => s.state === 'done').length);
  readonly totalMinutes = computed(() => this.steps().reduce((sum, s) => sum + s.minutes, 0));
  readonly progressPercent = computed(() => {
    const p = this.progress();
    if (p?.status === 'Completed') return 100;
    const total = this.page()?.sections.reduce((sum, s) => sum + s.items.length, 0) ?? 0;
    const done = this.page()?.sections.flatMap(s => s.items).filter(item => this.done(item.id)).length ?? 0;
    return total ? Math.round(done / total * 100) : 0;
  });

  constructor() {
    effect(() => {
      const id = this.id();
      this.page.set(null); this.error.set('');
      forkJoin({ page: this.api.topic(id), progress: this.api.topicProgress(id), history: this.api.history(id), favorites: this.api.favorites() }).subscribe({
        next: r => {
          this.page.set(r.page); this.progress.set(r.progress); this.history.set(r.history);
          this.favorite.set(r.favorites.find(f => f.kind === 'Topic' && f.targetId === id) ?? null);
        },
        error: e => this.error.set(problem(e, 'Konu yüklenemedi.'))
      });
      // The side column is a help, never a reason for the page to fail.
      this.teacherItems.set([]); this.notes.set([]); this.outcomes.set([]);
      this.api.teacherItems(id).subscribe({ next: list => this.teacherItems.set(list), error: () => undefined });
      this.api.notes({ topicId: id }).subscribe({ next: list => this.notes.set(list.slice(0, 6)), error: () => undefined });
      this.api.mastery().subscribe({ next: list => this.outcomes.set(list.filter(o => o.topicId === id)), error: () => undefined });
    });
  }

  isTest(item: TopicItem): boolean { return TEST_ROLES.includes(item.role); }
  done(itemId: string): boolean { return !!this.progress()?.items.find(row => row.itemId === itemId)?.completedAt; }
  noteCount(itemId: string): number { return this.notes().filter(n => n.itemId === itemId).length; }
  stateText(step: Step): string {
    if (step.state === 'done') return 'bitti';
    if (step.state === 'now') return step.done ? `şimdi, ${step.done} / ${step.section.items.length}` : 'şimdi';
    return step.minutes ? `yaklaşık ${minutesText(step.minutes)}` : 'sırada';
  }
  levelText(o: OutcomeMastery): string {
    const level = ({ Gap: 'Eksik', Developing: 'Gelişiyor', Mastered: 'Öğrenildi', TooFew: 'Az soru çözüldü' } as Record<string, string>)[o.level] ?? '';
    return `${level ? level + ', ' : ''}doğru oranı ${percentText(o.percent)}`;
  }
  clock(seconds: number): string { const s = Math.max(0, Math.floor(seconds)); return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`; }
  typeName(type: string): string {
    return ({ Video: 'Video', Audio: 'Sesli anlatım', Document: 'Belge', Lesson: 'Ders sayfası', Html5Activity: 'Etkinlik', H5P: 'Etkinlik', Game: 'Oyun' } as Record<string, string>)[type] ?? type;
  }
  date(value: string): string { return new Date(value).toLocaleString('tr-TR', { dateStyle: 'medium', timeStyle: 'short' }); }

  startTest(item: TopicItem): void {
    this.busy.set(true); this.error.set('');
    this.api.startTest(item.id).subscribe({
      next: session => { this.busy.set(false); void this.router.navigate(['/test', session.id]); },
      error: e => { this.busy.set(false); this.error.set(problem(e, 'Test başlatılamadı.')); }
    });
  }

  /** ADR-004 L5.2: up to ten questions of the topic at the student's level. */
  adaptive(): void {
    this.busy.set(true); this.error.set('');
    this.api.adaptiveTest(this.id()).subscribe({
      next: session => { this.busy.set(false); void this.router.navigate(['/test', session.id]); },
      error: e => { this.busy.set(false); this.error.set(problem(e, 'Sorular hazırlanamadı.')); }
    });
  }

  toggleFavorite(): void {
    const current = this.favorite();
    if (current) this.api.removeFavorite(current.id).subscribe({ next: () => this.favorite.set(null), error: e => this.error.set(problem(e)) });
    else this.api.addFavorite('Topic', this.id()).subscribe({ next: f => this.favorite.set(f), error: e => this.error.set(problem(e)) });
  }
}
