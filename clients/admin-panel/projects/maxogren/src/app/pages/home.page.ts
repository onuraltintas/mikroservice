import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { catchError, forkJoin, of } from 'rxjs';
import {
  Catalog, LearningApi, MyAssignmentRow, OutcomeMastery, Report, TEST_ROLES, dueText, lessonLabel, lessonTone, minutesText, percentText
} from '../learning-api';
import { LearningSession, problem } from '../session';
import { STAGES, Stage, byGoal, pendingGoal } from '../goal';

/** The one thing the home page offers first, and the steps of the topic or assignment it belongs to. */
export interface NextStep { kicker: string; title: string; detail: string; link: unknown[]; action: string; steps: { label: string; state: 'done' | 'now' | 'todo' }[] }

/** Lesson cards: the catalog's lessons with the student's progress from the report. */
export interface LessonCard { id: string; name: string; label: string; tone: string; done: number; total: number; percent: number }

/**
 * Ana sayfa (11.12.2026 design): the next step first (an open assignment, else the topic in progress, else the first topic of the
 * first lesson), then the summary, assignments, gaps and lessons. Nothing here needs searching.
 */
@Component({
  selector: 'mo-home', standalone: true, imports: [RouterLink],
  template: `<header class="hello">
      <h1>{{ greeting() }}</h1>
      <p class="lead">{{ subline() }}</p>
    </header>
    @if (error()) { <p class="alert" role="alert">{{ error() }} <button type="button" (click)="load()">Yeniden dene</button></p> }

    @if (next(); as n) {
      <section class="next reveal" aria-labelledby="next-title">
        <div class="next-copy">
          <span class="next-kicker">{{ n.kicker }}</span>
          <h2 id="next-title">{{ n.title }}</h2>
          <p>{{ n.detail }}</p>
        </div>
        @if (n.steps.length) {
          <ol class="next-steps" aria-label="Adımlar">
            @for (s of n.steps; track $index) {
              <li [attr.data-state]="s.state" [attr.aria-current]="s.state === 'now' ? 'step' : null"><span class="track"></span>{{ s.label }}</li>
            }
          </ol>
        }
        <a class="next-go" [routerLink]="n.link">{{ n.action }}</a>
      </section>
    } @else if (loaded() && catalog()?.hasAccess === false) {
      <section class="next reveal" aria-labelledby="next-title">
        <div class="next-copy"><span class="next-kicker">Başlamak için</span><h2 id="next-title">Bir paket seç ya da öğretmeninin sınıfına katıl</h2>
          <p>Paketini aldığında ya da öğretmenin sana ödev verdiğinde konular burada sıralanır.</p></div>
        <div class="next-actions"><a class="next-go" routerLink="/paketlerim">Paketleri gör</a><a class="next-alt" routerLink="/odevlerim">Sınıf koduyla katıl</a></div>
      </section>
    }

    @if (report(); as r) {
      @if (loaded() && !goal() && !savingGoal()) {
        <section class="card goal reveal" aria-labelledby="goal-title">
          <h2 id="goal-title">Ne için çalışıyorsun?</h2>
          <p class="muted">Seçtiğin derslerin konuları önde görünür. Sonra Profilim'den değiştirebilirsin.</p>
          <div class="goal-options">
            @for (s of stages; track s.id) {
              <button type="button" class="goal-option" (click)="chooseGoal(s.id)" [disabled]="savingGoal()">
                <span class="goal-mark" aria-hidden="true">{{ s.mark }}</span><span><strong>{{ s.name }}</strong><small>{{ s.hint }}</small></span></button>
            }
          </div>
        </section>
      }
      <section class="stats" aria-label="Özet">
        <div class="stat reveal" data-tone="math"><span>Çalışma süresi</span><strong>{{ minutes(r.studyMinutes) }}</strong></div>
        <div class="stat reveal" data-tone="science"><span>Biten konu</span><strong>{{ r.topicsCompleted }}</strong></div>
        <div class="stat reveal" data-tone="violet"><span>Test ortalaması</span><strong>{{ percent(r.averagePercent) }}</strong></div>
        <div class="stat reveal" data-tone="turkish"><span>Bekleyen ödev</span><strong>{{ pending().length }}</strong></div>
      </section>
    }

    @if (loaded()) {
      <div class="cards">
        <section class="card reveal" aria-labelledby="hw-title">
          <div class="card-head"><h2 id="hw-title">Ödevlerin</h2><a routerLink="/odevlerim">Tümü</a></div>
          @for (a of pending().slice(0, 3); track a.id) {
            <a class="hw" [routerLink]="['/odev', a.id]">
              <span class="hw-top"><strong>{{ a.title }}</strong><span class="chip" [class.warn]="due(a).urgent">{{ due(a).text }}</span></span>
              <span class="muted small">{{ a.className }} · {{ a.itemsDone }} / {{ a.items }} içerik</span>
              <span class="bar-track" role="progressbar" [attr.aria-valuenow]="a.itemsDone" aria-valuemin="0" [attr.aria-valuemax]="a.items" [attr.aria-label]="a.title + ' ilerlemesi'">
                <span class="bar-fill" [style.width.%]="a.items ? a.itemsDone / a.items * 100 : 0"></span></span>
            </a>
          } @empty { <p class="muted">Bekleyen ödevin yok. Öğretmenin ödev verince burada görünür.</p> }
        </section>

        <section class="card reveal" aria-labelledby="gap-title">
          <div class="card-head"><h2 id="gap-title">Eksik kazanımların</h2><a routerLink="/raporlarim">Raporlarım</a></div>
          @for (g of gaps().slice(0, 3); track g.outcomeId) {
            <div class="gap">
              <strong>{{ g.name }}</strong>
              <span class="small">{{ g.lessonName }} · {{ g.topicName }} · doğru oranı {{ percent(g.percent) }}</span>
              @if (g.topicId) { <a class="gap-go" [routerLink]="['/konu', g.topicId]">Konuya dön</a> }
            </div>
          } @empty { <p class="muted">Şu an eksik görünen bir kazanımın yok. Test çözdükçe burada sana göre öneriler çıkar.</p> }
        </section>
      </div>

      @if (lessons().length) {
        <section aria-labelledby="ls-title" class="lessons">
          <div class="card-head"><h2 id="ls-title">Derslerin</h2><a routerLink="/derslerim">Tüm dersler</a></div>
          <div class="grid">
            @for (l of lessons(); track l.id; let i = $index) {
              <a class="card lesson reveal" [routerLink]="['/ders', l.id]" [style.animation-delay.ms]="Math.min(i * 50, 300)">
                <span class="lesson-top"><span class="tag" [attr.data-tone]="l.tone">{{ l.name }}</span><span class="small muted">{{ l.done }} / {{ l.total }}</span></span>
                <span class="small muted">{{ l.label || 'Ders' }}</span>
                <span class="bar-track" role="progressbar" [attr.aria-valuenow]="l.percent" aria-valuemin="0" aria-valuemax="100" [attr.aria-label]="l.name + ' ilerlemesi'">
                  <span class="bar-fill" [style.width.%]="l.percent"></span></span>
              </a>
            }
          </div>
        </section>
      }
    } @else if (!error()) { <p class="muted" role="status">Yükleniyor…</p> }`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`
    .hello{margin-bottom:18px}.hello .lead{margin:4px 0 0}
    .next{display:flex;flex-wrap:wrap;align-items:center;gap:20px 28px;padding:24px;border-radius:20px;background:var(--mo-hero);color:var(--mo-on-hero);margin-bottom:20px}
    .next-copy{flex:1 1 280px;display:grid;gap:6px}.next-copy h2{margin:0;font-size:clamp(21px,2.6vw,27px);color:inherit}.next-copy p{margin:0;color:var(--mo-hero-muted)}
    .next-kicker{font-size:14px;font-weight:600;color:var(--mo-hero-muted)}
    .next-steps{flex:1 1 260px;display:flex;gap:8px;margin:0;padding:0;list-style:none}
    .next-steps li{flex:1;display:grid;gap:8px;font-size:14px;color:var(--mo-hero-muted);min-width:0}
    .next-steps .track{height:6px;border-radius:3px;background:var(--mo-hero-track)}
    .next-steps [data-state='done']{color:var(--mo-on-hero)}.next-steps [data-state='done'] .track{background:var(--mo-on-hero)}
    .next-steps [data-state='now']{color:var(--mo-on-hero);font-weight:700}.next-steps [data-state='now'] .track{background:var(--ds-accent)}
    .next-actions{display:flex;flex-wrap:wrap;gap:10px}
    .next-go{display:inline-flex;align-items:center;min-height:48px;padding:0 24px;border-radius:12px;background:var(--ds-accent);color:var(--ds-on-accent);font-weight:700;font-size:17px;text-decoration:none}
    .next-go:hover{filter:brightness(1.05)}
    .next-alt{display:inline-flex;align-items:center;min-height:48px;padding:0 18px;border-radius:12px;border:1px solid var(--mo-hero-muted);color:var(--mo-on-hero);text-decoration:none;font-weight:600}
    .stats{display:grid;grid-template-columns:repeat(4,1fr);gap:12px;margin-bottom:20px}
    .goal{margin-bottom:20px}.goal h2{margin:0 0 4px}.goal p{margin:0 0 14px}
    .goal-options{display:grid;grid-template-columns:repeat(auto-fit,minmax(220px,1fr));gap:10px}
    .goal-option{display:flex;gap:12px;align-items:center;text-align:left;padding:14px;border-radius:14px;min-height:64px;background:var(--ds-bg);border:1.5px solid transparent}
    .goal-option:hover:not(:disabled){border-color:var(--ds-primary)}.goal-option strong{display:block}.goal-option small{color:var(--ds-muted);font-size:14px}
    .goal-mark{display:grid;place-items:center;flex:none;width:40px;height:40px;border-radius:12px;background:var(--ds-primary);color:var(--ds-on-primary);font-weight:700}
    .stat{display:grid;gap:2px;padding:14px 16px;border-radius:14px}.stat span{font-size:14px;font-weight:600}.stat strong{font-size:26px}
    .stat[data-tone='math']{background:var(--ds-math-bg);color:var(--ds-math-fg)}.stat[data-tone='science']{background:var(--ds-success-soft);color:var(--ds-success)}
    .stat[data-tone='violet']{background:var(--mo-violet-bg);color:var(--mo-violet-fg)}.stat[data-tone='turkish']{background:var(--ds-turkish-bg);color:var(--ds-turkish-fg)}
    .cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(300px,1fr));gap:16px;margin-bottom:24px}
    .cards .card{display:grid;gap:12px;align-content:start}
    .card-head{display:flex;align-items:center;justify-content:space-between;gap:12px}.card-head h2{margin:0;font-size:19px}.card-head a{font-size:14px;font-weight:600}
    .lessons .card-head{margin-bottom:12px}
    .hw{display:grid;gap:8px;padding:14px;border-radius:12px;border:1px solid var(--ds-line);color:var(--ds-text);text-decoration:none;transition:transform .2s ease,border-color .2s ease}
    .hw:hover{transform:translateY(-2px);border-color:var(--ds-primary)}
    .hw-top{display:flex;justify-content:space-between;gap:8px;align-items:flex-start}
    .small{font-size:14px}
    .gap{display:grid;gap:4px;padding:12px;border-radius:12px;background:var(--ds-warning-soft);color:var(--ds-text)}.gap .small{color:var(--ds-warning)}
    .gap-go{justify-self:start;margin-top:4px;padding:6px 12px;border-radius:8px;background:var(--ds-surface);font-weight:600;font-size:14px;text-decoration:none;color:var(--ds-warning)}
    .lesson{display:grid;gap:10px}.lesson-top{display:flex;justify-content:space-between;align-items:flex-start;gap:8px}.lesson-top .small{white-space:nowrap;padding-top:3px}
    @media (max-width:720px){.stats{grid-template-columns:repeat(2,1fr)}}
    .tag{padding:3px 10px;border-radius:6px;font-size:14px;font-weight:700}
    .tag[data-tone='math']{background:var(--ds-math-bg);color:var(--ds-math-fg)}.tag[data-tone='turkish']{background:var(--ds-turkish-bg);color:var(--ds-turkish-fg)}
    .tag[data-tone='science']{background:var(--ds-science-bg);color:var(--ds-science-fg)}.tag[data-tone='history']{background:var(--ds-history-bg);color:var(--ds-history-fg)}
    .tag[data-tone='violet']{background:var(--mo-violet-bg);color:var(--mo-violet-fg)}
  `]
})
export class HomePage {
  readonly session = inject(LearningSession);
  private readonly api = inject(LearningApi);
  readonly catalog = signal<Catalog | null>(null);
  readonly report = signal<Report | null>(null);
  readonly assignments = signal<MyAssignmentRow[]>([]);
  readonly mastery = signal<OutcomeMastery[]>([]);
  readonly next = signal<NextStep | null>(null);
  readonly loaded = signal(false);
  readonly error = signal('');
  readonly Math = Math;
  readonly percent = percentText;
  readonly minutes = minutesText;

  readonly greeting = computed(() => {
    const hour = new Date().getHours();
    const hello = hour < 11 ? 'Günaydın' : hour < 18 ? 'Merhaba' : 'İyi akşamlar';
    const first = this.session.name().split(' ')[0];
    return first ? `${hello} ${first}` : hello;
  });
  readonly pending = computed(() => this.assignments().filter(a => a.isOpen && a.status === 'Assigned')
    .sort((a, b) => new Date(a.dueAt).getTime() - new Date(b.dueAt).getTime()));
  readonly gaps = computed(() => this.mastery().filter(m => m.level === 'Gap').sort((a, b) => a.percent - b.percent));
  readonly subline = computed(() => {
    const count = this.pending().length;
    return count ? `${count} ödevin bekliyor. Sıradaki adımın aşağıda.` : 'Sıradaki adımın aşağıda; bir dokunuşla devam et.';
  });
  readonly lessons = computed<LessonCard[]>(() => {
    const c = this.catalog(); const r = this.report();
    if (!c?.hasAccess) return [];
    return byGoal(this.goal(), c.lessons).map(l => {
      const done = r?.lessons.find(x => x.lessonId === l.id)?.topicsCompleted ?? 0;
      return { id: l.id, name: l.name, label: lessonLabel(l), tone: lessonTone(l.name), done, total: l.topicCount,
        percent: l.topicCount ? Math.min(100, Math.round(done / l.topicCount * 100)) : 0 };
    });
  });

  readonly stages = STAGES;
  readonly goal = signal<string | null>(null);
  readonly savingGoal = signal(false);

  constructor() { this.load(); }

  /** The goal chosen on the panel (the sign-up's choice is saved on the first visit, see load). */
  chooseGoal(stage: Stage): void {
    this.savingGoal.set(true);
    this.api.setGoal(stage).subscribe({
      next: () => { this.savingGoal.set(false); this.goal.set(stage); pendingGoal.clear(); },
      error: e => { this.savingGoal.set(false); this.error.set(problem(e, 'Seçimin kaydedilemedi. Yeniden dene.')); }
    });
  }

  due(a: MyAssignmentRow) { return dueText(a.dueAt); }

  load(): void {
    this.error.set('');
    forkJoin({
      catalog: this.api.catalog(), report: this.api.report(),
      assignments: this.api.assignments().pipe(catchError(() => of([] as MyAssignmentRow[]))),
      mastery: this.api.mastery().pipe(catchError(() => of([] as OutcomeMastery[]))),
      goal: this.api.goal().pipe(catchError(() => of({ stage: 'unknown' as string | null })))
    }).subscribe({
      next: ({ catalog, report, assignments, mastery, goal }) => {
        this.catalog.set(catalog); this.report.set(report); this.assignments.set(assignments); this.mastery.set(mastery);
        // "unknown": the goal could not be read; the card is not offered then.
        this.goal.set(goal.stage);
        const pending = pendingGoal.get();
        if (!goal.stage && pending) this.chooseGoal(pending);
        this.loaded.set(true);
        this.findNext();
      },
      error: e => this.error.set(problem(e, 'Ana sayfa yüklenemedi.'))
    });
  }

  /** An open assignment first; else the topic last studied; else the first topic of the first lesson. */
  private findNext(): void {
    const open = this.pending()[0];
    if (open) {
      this.api.assignment(open.id).subscribe({
        next: a => {
          const items = a.items;
          const now = items.findIndex(i => !i.done);
          const item = items[now] ?? items[items.length - 1];
          this.next.set({ kicker: `Ödev · ${a.assignment.className} · ${dueText(a.assignment.dueAt).text}`, title: item ? item.title : a.assignment.title,
            detail: `${a.assignment.title} ödevi, ${a.assignment.itemsDone} / ${a.assignment.items} içerik bitti.`, link: ['/odev', open.id],
            action: a.assignment.itemsDone ? 'Ödeve devam et' : 'Ödeve başla',
            steps: items.slice(0, 5).map((i, index) => ({ label: i.roleName, state: i.done ? 'done' : index === now ? 'now' : 'todo' })) });
        },
        error: () => this.nextTopic()
      });
      return;
    }
    this.nextTopic();
  }

  private nextTopic(): void {
    const recent = this.report()?.recentTopics?.[0];
    if (recent) {
      forkJoin({ topic: this.api.topic(recent.topicId), progress: this.api.topicProgress(recent.topicId) }).subscribe({
        next: ({ topic, progress }) => {
          const done = new Set(progress.items.filter(i => i.completedAt).map(i => i.itemId));
          const items = topic.sections.flatMap(s => s.items);
          const now = items.findIndex(i => !done.has(i.id));
          const item = items[now];
          this.next.set({ kicker: `Kaldığın yer · ${topic.lessonName}`, title: item ? `${topic.name}: ${item.title}` : topic.name,
            detail: `${progress.itemsCompleted} / ${progress.itemsTotal} içerik bitti.${item?.estimatedMinutes ? ' Yaklaşık ' + item.estimatedMinutes + ' dakika.' : ''}`,
            link: item && !TEST_ROLES.includes(item.role) ? ['/icerik', item.id] : ['/konu', topic.topicId], action: 'Devam et',
            steps: items.slice(0, 5).map((i, index) => ({ label: i.roleName, state: done.has(i.id) ? 'done' : index === now ? 'now' : 'todo' })) });
        },
        error: () => this.firstTopic()
      });
      return;
    }
    this.firstTopic();
  }

  private firstTopic(): void {
    const lesson = byGoal(this.goal(), this.catalog()?.lessons ?? [])[0];
    if (!lesson) return;
    this.api.lesson(lesson.id).subscribe({
      next: page => {
        const topic = page.units.flatMap(u => u.topics).find(t => t.itemCount > 0);
        if (!topic) return;
        this.next.set({ kicker: `Başlamak için · ${page.lesson.name}`, title: topic.name, detail: `${topic.itemCount} içerik${topic.estimatedMinutes ? ', yaklaşık ' + topic.estimatedMinutes + ' dakika' : ''}.`,
          link: ['/konu', topic.id], action: 'Başla', steps: [] });
      },
      error: () => undefined
    });
  }
}
