import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { environment } from '../../../environments/environment';
import { LEARNING_PANEL_STYLES } from './panel-styles';

export interface AnswerRow {
  id: string; contentId: string; title: string; studentId: string; studentName: string; needsManual: boolean; correct: boolean;
  firstCorrect: boolean; attempts: number; answeredAt: string; text: string | null; gradePercent: number | null; gradeNote: string | null; gradedAt: string | null;
}
export interface QuestionAnswers { contentId: string; title: string; manual: boolean; rows: AnswerRow[]; firstCorrect: number; correct: number; waiting: number }

/** The answers grouped by question, the one answered most recently first. */
export function byQuestion(rows: AnswerRow[]): QuestionAnswers[] {
  const groups = new Map<string, AnswerRow[]>();
  for (const row of rows) groups.set(row.contentId, [...(groups.get(row.contentId) ?? []), row]);
  return [...groups.values()].map(list => ({
    contentId: list[0].contentId, title: list[0].title, manual: list.some(row => row.needsManual),
    rows: [...list].sort((a, b) => a.studentName.localeCompare(b.studentName, 'tr')),
    firstCorrect: list.filter(row => row.firstCorrect).length, correct: list.filter(row => row.correct).length,
    waiting: list.filter(row => row.needsManual && !row.gradedAt).length
  }));
}

/**
 * ADR-004 L4.3: what the teacher's students answered to the teacher's own questions. Open-ended answers wait here for a
 * grade (0–100 and a short note); the others show who got it right, at the first try or later.
 */
@Component({
  selector: 'staff-teacher-answers', standalone: true, imports: [FormsModule],
  template: `<section class="ta" aria-labelledby="ta-title">
    <h4 id="ta-title">Öğrenci cevapları</h4>
    @if (error()) { <p class="lp-alert" role="alert">{{ error() }}</p> }
    @if (message()) { <p class="lp-ok" role="status">{{ message() }}</p> }
    @if (!loaded()) { <p class="lp-muted" role="status">Cevaplar yükleniyor…</p> }
    @else if (!rows().length) { <p class="lp-muted">Henüz cevap yok. Öğrencileriniz yayımladığınız soruları çözdükçe burada görünür.</p> }
    @else {
      @if (pending().length) {
        <h5>Değerlendirmenizi bekleyenler ({{ pending().length }})</h5>
        @for (row of pending(); track row.id) {
          <form class="lp-card ta-card" (ngSubmit)="grade(row)" [attr.data-testid]="'pending-' + row.id">
            <p><strong>{{ row.studentName }}</strong>, {{ row.title }} <small class="lp-muted">({{ date(row.answeredAt) }})</small></p>
            <p class="lp-answer">{{ row.text }}</p>
            <div class="lp-inline">
              <label>Puan (0–100)<input type="number" min="0" max="100" required [name]="'p' + row.id" [(ngModel)]="draft(row).percent"></label>
              <label class="ta-note">Not (isteğe bağlı)<input maxlength="1000" [name]="'n' + row.id" [(ngModel)]="draft(row).note"></label>
              <button type="submit" class="lp-primary" [disabled]="busy() || !valid(row)">Değerlendir</button>
            </div>
            <small class="lp-muted">Değerlendirince öğrenciye bildirim gider ve cevabını artık değiştiremez.</small>
          </form>
        }
      }
      <h5>Sorulara göre</h5>
      @for (q of questions(); track q.contentId) {
        <details class="lp-card">
          <summary><strong>{{ q.title }}</strong>: {{ q.rows.length }} öğrenci cevapladı{{ summary(q) }}</summary>
          <table class="lp-table"><thead><tr><th scope="col">Öğrenci</th><th scope="col">Sonuç</th><th scope="col">Deneme</th><th scope="col">Son cevap</th></tr></thead><tbody>
            @for (row of q.rows; track row.id) {
              <tr><td>{{ row.studentName }}</td><td>{{ result(row) }}@if (row.gradeNote) { <br><small class="lp-muted">{{ row.gradeNote }}</small> }</td>
                <td>{{ row.attempts }}</td><td>{{ date(row.answeredAt) }}</td></tr>
            }
          </tbody></table>
        </details>
      }
    }
  </section>`,
  styles: [LEARNING_PANEL_STYLES, `.ta{display:grid;gap:10px}h4,h5{margin:8px 0 0}.ta-card{display:grid;gap:6px}.ta-card p{margin:0}
    .ta-card label{display:grid;gap:4px}.ta-note{flex:1;min-width:200px}summary{cursor:pointer;min-height:44px;display:flex;align-items:center}`]
})
export class TeacherAnswersComponent {
  private readonly http = inject(HttpClient);
  private readonly root = `${environment.apiUrl}/learning/v1/teacher/item-answers`;
  readonly rows = signal<AnswerRow[]>([]);
  readonly loaded = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  readonly pending = computed(() => this.rows().filter(row => row.needsManual && !row.gradedAt));
  readonly questions = computed(() => byQuestion(this.rows()));
  private readonly drafts = new Map<string, { percent: number | null; note: string }>();

  constructor() { this.load(); }

  draft(row: AnswerRow): { percent: number | null; note: string } {
    if (!this.drafts.has(row.id)) this.drafts.set(row.id, { percent: null, note: '' });
    return this.drafts.get(row.id)!;
  }
  valid(row: AnswerRow): boolean { const p = this.draft(row).percent; return p !== null && Number.isInteger(p) && p >= 0 && p <= 100; }
  date(value: string): string { return new Date(value).toLocaleDateString('tr-TR', { day: 'numeric', month: 'long' }); }
  summary(q: QuestionAnswers): string {
    return q.manual ? (q.waiting ? `, ${q.waiting} cevap değerlendirmenizi bekliyor` : ', hepsi değerlendirildi')
      : `, ${q.firstCorrect} öğrenci ilk denemede doğru yaptı, ${q.correct} öğrencinin son cevabı doğru`;
  }
  result(row: AnswerRow): string {
    if (row.needsManual) return row.gradedAt ? `Değerlendirildi: %${row.gradePercent}` : 'Değerlendirmenizi bekliyor';
    return row.correct ? (row.firstCorrect ? 'Doğru (ilk denemede)' : 'Doğru') : 'Yanlış';
  }

  grade(row: AnswerRow): void {
    if (!this.valid(row) || this.busy()) return;
    const draft = this.draft(row);
    this.busy.set(true); this.error.set(''); this.message.set('');
    this.http.post<AnswerRow>(`${this.root}/${row.id}/grade`, { percent: draft.percent, note: draft.note.trim() || null }).subscribe({
      next: graded => {
        this.busy.set(false); this.drafts.delete(row.id);
        this.rows.update(list => list.map(item => item.id === graded.id ? graded : item));
        this.message.set(`${graded.studentName} için puan kaydedildi; öğrenciye bildirim gitti.`);
      },
      error: e => { this.busy.set(false); this.error.set(e?.error?.detail ?? e?.error?.message ?? 'Puan kaydedilemedi. Yeniden deneyin.'); }
    });
  }

  private load(): void {
    this.http.get<AnswerRow[]>(this.root).subscribe({
      next: rows => { this.rows.set(rows); this.loaded.set(true); },
      error: () => { this.loaded.set(true); this.error.set('Cevaplar yüklenemedi. Sayfayı yenileyip yeniden deneyin.'); }
    });
  }
}
