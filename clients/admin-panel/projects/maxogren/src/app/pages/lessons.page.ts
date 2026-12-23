import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { Catalog, LearningApi, Report, lessonLabel, lessonTone } from '../learning-api';
import { problem } from '../session';
import { byGoal } from '../goal';
import { catchError, of } from 'rxjs';

/** Derslerim (11.12.2026): every lesson the student's packages and teachers open, grouped by exam or grade, with progress. */
@Component({
  selector: 'mo-lessons', standalone: true, imports: [RouterLink],
  template: `<h1>Derslerim</h1>
    <p class="lead">Bir derse gir; üniteler ve konular sırayla açılır.</p>
    @if (error()) { <p class="alert" role="alert">{{ error() }} <button type="button" (click)="load()">Yeniden dene</button></p> }
    @if (catalog(); as c) {
      @if (!c.hasAccess) {
        <div class="card empty">Henüz bir paketin yok. Paket aldığında ya da öğretmenin sana açtığında dersler burada görünür.
          <p><a class="button primary" routerLink="/paketlerim">Paketleri gör</a></p></div>
      } @else {
        @for (g of groups(); track g.name) {
          <section class="group" [attr.aria-label]="g.name">
            <h2>{{ g.name }}</h2>
            <div class="grid">
              @for (l of g.lessons; track l.id; let i = $index) {
                <a class="card lesson reveal" [routerLink]="['/ders', l.id]" [style.animation-delay.ms]="Math.min(i * 50, 300)">
                  <span class="lesson-top"><span class="tag" [attr.data-tone]="l.tone">{{ l.name }}</span><span class="muted small">{{ l.done }} / {{ l.total }} konu</span></span>
                  <span class="bar-track" role="progressbar" [attr.aria-valuenow]="l.percent" aria-valuemin="0" aria-valuemax="100" [attr.aria-label]="l.name + ' ilerlemesi'">
                    <span class="bar-fill" [style.width.%]="l.percent"></span></span>
                </a>
              }
            </div>
          </section>
        } @empty { <div class="card empty">Paketindeki derslerin içerikleri hazırlanıyor. Yakında burada olacak.</div> }
      }
    } @else if (!error()) { <p class="muted" role="status">Dersler yükleniyor…</p> }`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.group{margin-bottom:24px}.group h2{font-size:18px;color:var(--ds-muted)}
    .lesson{display:grid;gap:12px}.lesson-top{display:flex;justify-content:space-between;align-items:flex-start;gap:8px}.lesson-top .small{white-space:nowrap;padding-top:3px}.small{font-size:14px}
    .tag{padding:3px 10px;border-radius:6px;font-size:15px;font-weight:700}
    .tag[data-tone='math']{background:var(--ds-math-bg);color:var(--ds-math-fg)}.tag[data-tone='turkish']{background:var(--ds-turkish-bg);color:var(--ds-turkish-fg)}
    .tag[data-tone='science']{background:var(--ds-science-bg);color:var(--ds-science-fg)}.tag[data-tone='history']{background:var(--ds-history-bg);color:var(--ds-history-fg)}
    .tag[data-tone='violet']{background:var(--mo-violet-bg);color:var(--mo-violet-fg)}`]
})
export class LessonsPage {
  private readonly api = inject(LearningApi);
  readonly catalog = signal<Catalog | null>(null);
  readonly report = signal<Report | null>(null);
  readonly error = signal('');
  readonly goal = signal<string | null>(null);
  readonly Math = Math;
  readonly groups = computed(() => {
    const c = this.catalog(); const r = this.report();
    const map = new Map<string, { id: string; name: string; tone: string; done: number; total: number; percent: number }[]>();
    for (const l of byGoal(this.goal(), c?.lessons ?? [])) {
      const group = lessonLabel(l) || 'Diğer dersler';
      const done = r?.lessons.find(x => x.lessonId === l.id)?.topicsCompleted ?? 0;
      const list = map.get(group) ?? [];
      list.push({ id: l.id, name: l.name, tone: lessonTone(l.name), done, total: l.topicCount, percent: l.topicCount ? Math.min(100, Math.round(done / l.topicCount * 100)) : 0 });
      map.set(group, list);
    }
    return [...map].map(([name, lessons]) => ({ name, lessons }));
  });

  constructor() { this.load(); }

  load(): void {
    this.error.set('');
    forkJoin({ catalog: this.api.catalog(), report: this.api.report(), goal: this.api.goal().pipe(catchError(() => of({ stage: null }))) }).subscribe({
      next: ({ catalog, report, goal }) => { this.goal.set(goal.stage); this.catalog.set(catalog); this.report.set(report); },
      error: e => this.error.set(problem(e, 'Derslerin yüklenemedi.'))
    });
  }
}
