import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { environment } from '../../../environments/environment';
import { Debounce, Paged, PagerComponent } from './pager.component';
import { LEARNING_PANEL_STYLES } from './panel-styles';

export interface AnswerRow {
  id: string; contentId: string; title: string; studentId: string; studentName: string; needsManual: boolean; correct: boolean;
  firstCorrect: boolean; attempts: number; answeredAt: string; text: string | null; gradePercent: number | null; gradeNote: string | null; gradedAt: string | null;
}
export interface QuestionSummary { contentId: string; title: string; manual: boolean; answered: number; firstCorrect: number; correct: number; waiting: number; lastAnsweredAt: string }
export type AnswerStatus = '' | 'pending' | 'graded' | 'correct' | 'wrong';
const STATUSES: { value: AnswerStatus; name: string }[] = [
  { value: '', name: 'Bütün cevaplar' }, { value: 'pending', name: 'Değerlendirmenizi bekleyenler' }, { value: 'graded', name: 'Değerlendirdikleriniz' },
  { value: 'correct', name: 'Doğru cevaplar' }, { value: 'wrong', name: 'Yanlış cevaplar' }];

/**
 * ADR-004 L4.3: what the teacher's students answered to the teacher's own questions, a page at a time, narrowed by class,
 * question, result and the student's name. Open-ended answers get a grade here (0–100 and a short note), which can be
 * corrected later; the summary shows each question's answers at a glance.
 */
@Component({
  selector: 'staff-teacher-answers', standalone: true, imports: [FormsModule, PagerComponent],
  template: `<section class="ta" aria-labelledby="ta-title">
    <h4 id="ta-title">Öğrenci cevapları</h4>
    @if (error()) { <p class="lp-alert" role="alert">{{ error() }}</p> }
    @if (message()) { <p class="lp-ok" role="status">{{ message() }}</p> }
    @if (waiting() && status() !== 'pending') {
      <p class="ta-wait" data-testid="waiting">{{ waiting() }} açık uçlu cevap değerlendirmenizi bekliyor.
        <button type="button" class="lp-primary" (click)="setStatus('pending')">Bekleyenleri göster</button></p>
    }

    @if (summary().length) {
      <details class="lp-card"><summary>Sorulara göre özet ({{ summary().length }} soru)</summary>
        <table class="lp-table"><thead><tr><th scope="col">Soru</th><th scope="col">Cevaplayan</th><th scope="col">Sonuç</th><th scope="col"><span class="ta-sr">İşlem</span></th></tr></thead><tbody>
          @for (q of summary(); track q.contentId) {
            <tr><td>{{ q.title }}</td><td>{{ q.answered }} öğrenci</td><td>{{ outcome(q) }}</td>
              <td><button type="button" (click)="setQuestion(q.contentId)" [attr.aria-label]="q.title + ' sorusunun cevaplarını göster'">Cevapları göster</button></td></tr>
          }
        </tbody></table>
      </details>
    }

    @if (summary().length || filtered()) {
      <form class="ta-filters" role="search" aria-label="Cevapları süz" (ngSubmit)="reload()">
        @if (classes().length > 1) {
          <label>Sınıf<select name="answerClass" [ngModel]="classId()" (ngModelChange)="setClass($event)">
            <option value="">Bütün sınıflar</option>@for (c of classes(); track c.id) { <option [value]="c.id">{{ c.name }}</option> }</select></label>
        }
        <label>Soru<select name="answerQuestion" [ngModel]="contentId()" (ngModelChange)="setQuestion($event)">
          <option value="">Bütün sorular</option>@for (q of summary(); track q.contentId) { <option [value]="q.contentId">{{ q.title }}</option> }</select></label>
        <label>Durum<select name="answerStatus" [ngModel]="status()" (ngModelChange)="setStatus($event)">
          @for (s of statuses; track s.value) { <option [value]="s.value">{{ s.name }}</option> }</select></label>
        <label>Öğrenci adı<input type="search" name="answerSearch" maxlength="100" autocomplete="off" placeholder="Adın bir parçası" [ngModel]="search()" (ngModelChange)="setSearch($event)"></label>
        @if (filtered()) { <button type="button" (click)="clear()">Süzgeçleri temizle</button> }
      </form>
    }

    @if (!loaded()) { <p class="lp-muted" role="status">Cevaplar yükleniyor…</p> }
    @else if (!rows().length) {
      <p class="lp-muted" data-testid="no-answers">{{ filtered() ? 'Bu süzgeçlere uyan cevap yok.' : 'Henüz cevap yok. Öğrencileriniz yayımladığınız soruları çözdükçe burada görünür.' }}</p>
    } @else {
      <ul class="ta-list" [attr.aria-busy]="loading()">
        @for (row of rows(); track row.id) {
          <li class="lp-card ta-card" [attr.data-testid]="'answer-' + row.id">
            <p><strong>{{ row.studentName }}</strong>, {{ row.title }} <small class="lp-muted">({{ date(row.answeredAt) }}, {{ row.attempts }}. deneme)</small></p>
            @if (row.needsManual) {
              <p class="lp-answer">{{ row.text }}</p>
              @if (!row.gradedAt || regrading() === row.id) {
                <form class="lp-inline" (ngSubmit)="grade(row)">
                  <label>Puan (0–100)<input type="number" min="0" max="100" required [name]="'p' + row.id" [(ngModel)]="draft(row).percent"></label>
                  <label class="ta-note">Not (isteğe bağlı)<input maxlength="1000" [name]="'n' + row.id" [(ngModel)]="draft(row).note"></label>
                  <button type="submit" class="lp-primary" [disabled]="busy() || !valid(row)">{{ row.gradedAt ? 'Puanı güncelle' : 'Değerlendir' }}</button>
                  @if (row.gradedAt) { <button type="button" (click)="regrading.set(null)">Vazgeç</button> }
                </form>
                <small class="lp-muted">{{ row.gradedAt ? 'Güncellenen puan öğrenciye yeniden bildirilir.' : 'Değerlendirince öğrenciye bildirim gider ve cevabını artık değiştiremez. Puanı sonradan düzeltebilirsiniz.' }}</small>
              } @else {
                <p><span class="lp-chip">{{ result(row) }}</span>@if (row.gradeNote) { <small class="lp-muted"> {{ row.gradeNote }}</small> }
                  <button type="button" class="lp-link" (click)="regrade(row)" [attr.aria-label]="row.studentName + ' için puanı değiştir'">Puanı değiştir</button></p>
              }
            } @else { <p><span [class.lp-chip]="row.correct" [class.ta-wrong]="!row.correct">{{ result(row) }}</span></p> }
          </li>
        }
      </ul>
      <staff-pager [page]="page()" [pageSize]="pageSize" [total]="total()" label="Cevap" (go)="goTo($event)" />
    }
  </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [LEARNING_PANEL_STYLES, `.ta{display:grid;gap:10px}h4{margin:8px 0 0}.ta-list{list-style:none;margin:0;padding:0;display:grid;gap:8px}
    .ta-card{display:grid;gap:6px}.ta-card p{margin:0}.ta-card label,.ta-filters label{display:grid;gap:4px}.ta-note{flex:1;min-width:200px}
    .ta-filters{display:grid;gap:10px;grid-template-columns:repeat(auto-fit,minmax(180px,1fr));align-items:end}
    .ta-wait{display:flex;flex-wrap:wrap;gap:10px;align-items:center;margin:0}
    .ta-wrong{padding:2px 8px;border-radius:999px;font-size:.8125rem;background:var(--ds-danger-soft);color:var(--ds-danger)}
    summary{cursor:pointer;min-height:44px;display:flex;align-items:center}.ta-list[aria-busy=true]{opacity:.6}
    .ta-sr{position:absolute;width:1px;height:1px;overflow:hidden;clip:rect(0 0 0 0)}`]
})
export class TeacherAnswersComponent {
  private readonly http = inject(HttpClient);
  private readonly root = `${environment.apiUrl}/learning/v1/teacher/item-answers`;
  private readonly typing = new Debounce();
  private readonly drafts = new Map<string, { percent: number | null; note: string }>();
  readonly statuses = STATUSES;
  readonly pageSize = 20;
  readonly rows = signal<AnswerRow[]>([]);
  readonly total = signal(0);
  readonly page = signal(1);
  readonly summary = signal<QuestionSummary[]>([]);
  readonly classes = signal<{ id: string; name: string }[]>([]);
  readonly classId = signal('');
  readonly contentId = signal('');
  readonly status = signal<AnswerStatus>('');
  readonly search = signal('');
  readonly regrading = signal<string | null>(null);
  readonly loaded = signal(false);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  readonly waiting = computed(() => this.summary().reduce((sum, q) => sum + q.waiting, 0));
  readonly filtered = computed(() => !!(this.classId() || this.contentId() || this.status() || this.search().trim()));

  constructor() {
    this.reload(); this.loadSummary();
    this.http.get<{ id: string; name: string; archivedAt: string | null }[]>(`${environment.apiUrl}/learning/v1/teacher/classes`)
      .subscribe({ next: list => this.classes.set(list.filter(item => !item.archivedAt)), error: () => undefined });
  }

  setClass(id: string): void { this.classId.set(id); this.contentId.set(''); this.loadSummary(); this.reload(); }
  setQuestion(id: string): void { this.contentId.set(id); this.reload(); }
  setStatus(status: AnswerStatus): void { this.status.set(status); this.reload(); }
  setSearch(text: string): void { this.search.set(text); this.typing.run(() => this.reload()); }
  clear(): void {
    const hadClass = !!this.classId();
    this.classId.set(''); this.contentId.set(''); this.status.set(''); this.search.set('');
    if (hadClass) this.loadSummary();
    this.reload();
  }
  /** Any change of the filters starts again from the first page. */
  reload(): void { this.goTo(1); }
  goTo(page: number): void {
    const params: Record<string, string> = { page: String(page), pageSize: String(this.pageSize) };
    if (this.classId()) params['classId'] = this.classId();
    if (this.contentId()) params['contentId'] = this.contentId();
    if (this.status()) params['status'] = this.status();
    if (this.search().trim()) params['search'] = this.search().trim();
    this.loading.set(true); this.regrading.set(null);
    this.http.get<Paged<AnswerRow>>(this.root, { params }).subscribe({
      next: result => {
        // The last row of the last page was just graded away: step back instead of showing an empty page.
        if (!result.items.length && result.total > 0 && page > 1) { this.goTo(Math.ceil(result.total / this.pageSize)); return; }
        this.rows.set(result.items); this.total.set(result.total); this.page.set(result.page); this.loaded.set(true); this.loading.set(false);
      },
      error: () => { this.loaded.set(true); this.loading.set(false); this.error.set('Cevaplar yüklenemedi. Sayfayı yenileyip yeniden deneyin.'); }
    });
  }

  draft(row: AnswerRow): { percent: number | null; note: string } {
    if (!this.drafts.has(row.id)) this.drafts.set(row.id, { percent: null, note: '' });
    return this.drafts.get(row.id)!;
  }
  valid(row: AnswerRow): boolean { const p = this.draft(row).percent; return p !== null && Number.isInteger(p) && p >= 0 && p <= 100; }
  date(value: string): string { return new Date(value).toLocaleDateString('tr-TR', { day: 'numeric', month: 'long' }); }
  outcome(q: QuestionSummary): string {
    return q.manual ? (q.waiting ? `${q.waiting} cevap değerlendirmenizi bekliyor` : 'Hepsi değerlendirildi')
      : `${q.firstCorrect} ilk denemede doğru, ${q.correct} son cevabı doğru`;
  }
  result(row: AnswerRow): string {
    if (row.needsManual) return row.gradedAt ? `Değerlendirildi: %${row.gradePercent}` : 'Değerlendirmenizi bekliyor';
    return row.correct ? (row.firstCorrect ? 'Doğru (ilk denemede)' : 'Doğru') : 'Yanlış';
  }
  /** Opens a graded answer's form again, with the grade it has. */
  regrade(row: AnswerRow): void { this.drafts.set(row.id, { percent: row.gradePercent, note: row.gradeNote ?? '' }); this.regrading.set(row.id); this.message.set(''); }

  grade(row: AnswerRow): void {
    if (!this.valid(row) || this.busy()) return;
    const draft = this.draft(row);
    this.busy.set(true); this.error.set(''); this.message.set('');
    this.http.post<AnswerRow>(`${this.root}/${row.id}/grade`, { percent: draft.percent, note: draft.note.trim() || null }).subscribe({
      next: graded => {
        this.busy.set(false); this.drafts.delete(row.id); this.regrading.set(null);
        this.message.set(`${graded.studentName} için puan kaydedildi; öğrenciye bildirim gitti.`);
        this.loadSummary();
        // In the queue of waiting answers the graded one leaves the list; elsewhere it stays, with its grade.
        if (this.status() === 'pending') this.goTo(this.page()); else this.rows.update(list => list.map(item => item.id === graded.id ? graded : item));
      },
      error: e => { this.busy.set(false); this.error.set(e?.error?.detail ?? e?.error?.message ?? 'Puan kaydedilemedi. Yeniden deneyin.'); }
    });
  }

  private loadSummary(): void {
    this.http.get<QuestionSummary[]>(`${this.root}/summary`, { params: this.classId() ? { classId: this.classId() } : {} })
      .subscribe({ next: list => this.summary.set(list), error: () => undefined });
  }
}
