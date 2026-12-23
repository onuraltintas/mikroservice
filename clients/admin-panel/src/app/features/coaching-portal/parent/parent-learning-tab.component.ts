import { Component, OnInit, computed, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { trPercent } from '../../../../../../shared/utils/tr-number';
import { CsCardComponent, CsProgressBarComponent, CsStatusChipComponent } from '../ui';
import { CoachingParentService } from './coaching-parent.service';
import { ParentLearningOverview, firstName, shortDate } from './parent-model';

type Assignment = ParentLearningOverview['assignments'][number];

/**
 * ADR-004 L2.4: the maxöğren tab of a child — topics and tests, study time per lesson, assignments from teachers and the
 * latest tests. Read only; Identity decides on every request whether the parent may see it.
 */
@Component({
  selector: 'app-parent-learning-tab',
  standalone: true,
  imports: [CsCardComponent, CsProgressBarComponent, CsStatusChipComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    @if (forbidden()) { <p class="cp-notice" role="status">{{ name() }} maxöğren ilerlemesini şu an seninle paylaşmıyor ya da veli bağlantısı artık geçerli değil. Çocuklarım sayfasından durumu görebilirsin.</p> }
    @else if (error()) { <p class="cp-alert" role="alert">maxöğren ilerlemesi şu an görüntülenemiyor. Biraz sonra yeniden dene.</p> }
    @else if (view(); as v) {
      <div class="cp-top">
        <cs-card tone="raised" class="cp-program" data-testid="learning-topics">
          <h2>Konular</h2>
          @if (v.report.topicsStarted > 0) {
            <p class="cp-big"><strong>{{ v.report.topicsCompleted }}/{{ v.report.topicsStarted }} konu</strong></p>
            <cs-progress-bar [value]="v.report.topicsCompleted" [max]="v.report.topicsStarted"
              [label]="'Başladığı konulardan tamamlanan: ' + v.report.topicsCompleted + '/' + v.report.topicsStarted" />
            <p class="cp-muted">Toplam çalışma süresi: <strong>{{ v.report.studyMinutes }} dk</strong></p>
          } @else {
            <p class="cp-line">{{ name() }} henüz maxöğren'de bir konu çalışmadı.</p>
          }
        </cs-card>
        <cs-card class="cp-stats" data-testid="learning-tests">
          <h2>Testler</h2>
          <dl class="cp-stat-grid">
            <div><dt>Çözülen test</dt><dd>{{ v.report.tests }}</dd></div>
            <div><dt>Ortalama başarı</dt><dd>{{ pct(v.report.averagePercent) }}</dd></div>
            <div><dt>Doğru / yanlış / boş</dt><dd>{{ v.report.correct }} / {{ v.report.wrong }} / {{ v.report.empty }}</dd></div>
          </dl>
        </cs-card>
      </div>

      <section class="cp-section" aria-labelledby="cp-learning-assignments-title" data-testid="learning-assignments">
        <h2 id="cp-learning-assignments-title">Ödevler</h2>
        <ul class="cp-rows">
          @for (row of assignments(); track row.id) {
            <li><span class="cp-row-main"><strong>{{ row.title }}</strong><small>{{ row.className }}, son gün {{ day(row.dueAt) }}</small></span>
              <span class="cp-row-side"><cs-status-chip [label]="state(row).label" [tone]="state(row).tone" />
                @if (row.percent !== null) { <strong>{{ pct(row.percent) }}</strong> } @else { <span>{{ row.itemsDone }}/{{ row.items }} adım</span> }</span></li>
          } @empty { <li class="cp-muted">Öğretmenlerinden gelen bir ödev yok.</li> }
        </ul>
      </section>

      <section class="cp-section" aria-labelledby="cp-learning-lessons-title" data-testid="learning-lessons">
        <h2 id="cp-learning-lessons-title">Derslere göre</h2>
        <ul class="cp-rows">
          @for (lesson of v.report.lessons; track lesson.lessonId) {
            <li><span class="cp-row-main"><strong>{{ lesson.lessonName || 'Ders' }}</strong>
                <small>{{ lesson.topicsCompleted }}/{{ lesson.topicsStarted }} konu, {{ lesson.studyMinutes }} dk, {{ lesson.tests }} test</small></span>
              <span class="cp-row-side"><strong>{{ pct(lesson.averagePercent) }}</strong></span></li>
          } @empty { <li class="cp-muted">{{ name() }} bir ders çalıştığında burada derse göre özeti görünür.</li> }
        </ul>
      </section>

      <section class="cp-section" aria-labelledby="cp-learning-recent-title">
        <h2 id="cp-learning-recent-title">Son testler</h2>
        <ul class="cp-rows">
          @for (test of v.report.recentTests.slice(0, 5); track test.id) {
            <li><span class="cp-row-main"><strong>{{ day(test.submittedAt) }}</strong><small>{{ test.correct }} doğru, {{ test.wrong }} yanlış, {{ test.empty }} boş</small></span>
              <span class="cp-row-side"><strong>{{ pct(test.percent) }}</strong></span></li>
          } @empty { <li class="cp-muted">Henüz çözülmüş bir test yok.</li> }
        </ul>
      </section>
    } @else { <div class="cp-skeleton" role="status" aria-label="maxöğren ilerlemesi yükleniyor"></div> }`
})
export class ParentLearningTabComponent implements OnInit {
  private readonly service = inject(CoachingParentService);
  readonly studentId = input.required<string>();
  readonly childName = input('');
  readonly name = computed(() => firstName(this.childName()));
  readonly view = signal<ParentLearningOverview | null>(null);
  readonly error = signal(false);
  /** 403 ParentReadForbidden: the child hid maxöğren or the link is no longer valid. */
  readonly forbidden = signal(false);
  /** Open assignments first, by due date; then the rest, newest first. */
  readonly assignments = computed(() => {
    const rows = [...(this.view()?.assignments ?? [])];
    const open = (row: Assignment) => row.status === 'Assigned' && row.isOpen;
    return rows.sort((a, b) => open(a) !== open(b) ? (open(a) ? -1 : 1)
      : open(a) ? a.dueAt.localeCompare(b.dueAt) : b.dueAt.localeCompare(a.dueAt)).slice(0, 10);
  });

  ngOnInit(): void {
    this.service.getLearningOverview(this.studentId()).subscribe({
      next: view => this.view.set(normalize(view)),
      error: (response: { status?: number }) => response?.status === 403 ? this.forbidden.set(true) : this.error.set(true)
    });
  }

  state(row: Assignment): { label: string; tone: 'success' | 'warning' | 'danger' | 'brand' | 'neutral' } {
    if (row.status === 'Graded') return { label: 'Değerlendirildi', tone: 'success' };
    if (row.status === 'Submitted') return { label: row.late ? 'Geç teslim' : 'Teslim edildi', tone: row.late ? 'warning' : 'brand' };
    if (!row.isOpen) return { label: 'Teslim edilmedi', tone: 'danger' };
    return { label: 'Yapılacak', tone: 'neutral' };
  }

  pct(value: number | null) { return value === null ? '—' : trPercent(value, 0); }
  day(iso: string) { return shortDate(iso); }
}

/** Missing sections become empty ones, so a partial answer never breaks the page. */
function normalize(view: ParentLearningOverview): ParentLearningOverview {
  const report: Partial<ParentLearningOverview['report']> = view.report ?? {};
  return {
    report: { topicsCompleted: report.topicsCompleted ?? 0, topicsStarted: report.topicsStarted ?? 0, studyMinutes: report.studyMinutes ?? 0,
      tests: report.tests ?? 0, averagePercent: report.averagePercent ?? null, correct: report.correct ?? 0, wrong: report.wrong ?? 0,
      empty: report.empty ?? 0, lessons: report.lessons ?? [], recentTests: report.recentTests ?? [] },
    assignments: view.assignments ?? []
  };
}
