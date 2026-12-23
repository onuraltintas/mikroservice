import { Component, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { LearningApi, LessonPage, LessonProgressRow, TopicStatus, lessonLabel, minutesText, percentText } from '../learning-api';
import { problem } from '../session';

/** Ders: units and their topics with the student's progress. */
@Component({
  selector: 'mo-lesson', standalone: true, imports: [RouterLink],
  template: `@if (page(); as p) {
      <nav class="crumbs" aria-label="Konum"><a routerLink="/derslerim">Derslerim</a><span aria-hidden="true">›</span><span>{{ p.lesson.name }}</span></nav>
      <h1>{{ p.lesson.name }}</h1>
      <p class="lead">{{ label(p.lesson) }} · {{ completed() }} / {{ total() }} konu tamamlandı</p>
      <div class="bar-track" role="progressbar" aria-label="Dersin ilerlemesi" [attr.aria-valuenow]="share()" aria-valuemin="0" aria-valuemax="100">
        <div class="bar-fill" [style.width.%]="share()"></div></div>
      <div class="stack units">
        @for (u of p.units; track u.id) {
          <section class="card reveal" [attr.aria-labelledby]="'u' + u.id">
            <h2 [id]="'u' + u.id">{{ u.name }}</h2>
            <ul class="topics">
              @for (t of u.topics; track t.id) {
                <li><a [routerLink]="['/konu', t.id]">
                  <span class="name">{{ t.name }}</span>
                  <span class="meta muted">{{ t.itemCount }} içerik{{ t.estimatedMinutes ? ' · ' + minutes(t.estimatedMinutes) : '' }}</span>
                  @switch (status(t.id)) {
                    @case ('Completed') { <span class="chip done">Tamamlandı{{ best(t.id) }}</span> }
                    @case ('InProgress') { <span class="chip warn">Devam ediyor</span> }
                    @default { <span class="chip">Başla</span> }
                  }
                </a></li>
              }
            </ul>
          </section>
        }
      </div>
    } @else if (error()) { <p class="alert" role="alert">{{ error() }}</p> } @else { <p class="muted" role="status">Ders yükleniyor…</p> }`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.units{margin-top:20px}.topics{list-style:none;margin:0;padding:0;display:grid;gap:6px}
    .topics a{display:flex;flex-wrap:wrap;gap:8px 12px;align-items:center;padding:12px 14px;border-radius:var(--ds-radius-control);color:var(--ds-text);text-decoration:none;min-height:44px}
    .topics a:hover{background:var(--ds-nav)}.topics .name{flex:1;min-width:12rem;font-weight:500}`]
})
export class LessonPageComponent {
  private readonly api = inject(LearningApi);
  readonly id = input.required<string>();
  readonly page = signal<LessonPage | null>(null);
  readonly progress = signal<Map<string, LessonProgressRow>>(new Map());
  readonly error = signal('');
  readonly label = lessonLabel;
  readonly minutes = minutesText;

  constructor() {
    effect(() => {
      const id = this.id();
      this.page.set(null); this.error.set('');
      forkJoin({ page: this.api.lesson(id), progress: this.api.lessonProgress(id) }).subscribe({
        next: ({ page, progress }) => { this.page.set(page); this.progress.set(new Map(progress.map(row => [row.topicId, row]))); },
        error: e => this.error.set(problem(e, 'Ders yüklenemedi.'))
      });
    });
  }

  status(topicId: string): TopicStatus { return this.progress().get(topicId)?.status ?? 'NotStarted'; }
  best(topicId: string): string { const best = this.progress().get(topicId)?.bestScorePercent; return best === null || best === undefined ? '' : ` · ${percentText(best)}`; }
  total(): number { return this.page()?.units.reduce((sum, u) => sum + u.topics.length, 0) ?? 0; }
  completed(): number { return [...this.progress().values()].filter(row => row.status === 'Completed').length; }
  share(): number { return this.total() ? Math.round(100 * this.completed() / this.total()) : 0; }
}
