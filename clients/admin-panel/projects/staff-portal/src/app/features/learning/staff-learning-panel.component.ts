import { Component, DestroyRef, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable } from 'rxjs';
import { Debounce, PagerComponent } from './pager.component';
import { TeacherContentComponent } from './teacher-content.component';
import { LEARNING_PANEL_STYLES } from './panel-styles';
import {
  AssignmentReport, AssignmentView, InstitutionAiSetting, LearningClassView, LearningLessonInfo, LearningMember, SeatStudent, StaffLearningService, StudentWork, TeacherLesson,
  TeacherSeats
} from './staff-learning.service';


/** A failed call as a sentence the teacher can act on. */
export function learningProblem(error: unknown, fallback = 'İşlem tamamlanamadı. Biraz sonra yeniden deneyin.'): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 0) return 'Sunucuya ulaşılamadı. Bağlantınızı denetleyip yeniden deneyin.';
    if (error.status === 403) return 'Bu işlem için maxöğren öğretmen yetkiniz yok.';
    const body = error.error as { detail?: string; message?: string } | null;
    if (error.status < 500 && typeof (body?.detail ?? body?.message) === 'string') return (body?.detail ?? body?.message)!;
  }
  return fallback;
}

/**
 * ADR-004 L2.3: "maxöğren ödevleri" in the staff portal, for every product's teachers and kurum staff: classes joined with a
 * code, assignments of maxöğren topic items, follow-up and grading of open-ended answers.
 */
@Component({
  selector: 'staff-learning-panel', standalone: true, imports: [FormsModule, TeacherContentComponent, PagerComponent],
  template: `<section class="lp" aria-labelledby="lp-title">
    <header class="lp-head"><div class="lp-actions"><h2 id="lp-title">maxöğren</h2><span class="lp-space"></span>
        <button type="button" [attr.aria-pressed]="view() === 'assignments'" [class.lp-primary]="view() === 'assignments'" (click)="view.set('assignments')">Ödevler</button>
        <button type="button" [attr.aria-pressed]="view() === 'content'" [class.lp-primary]="view() === 'content'" (click)="view.set('content')" data-testid="tab-content">İçeriklerim</button></div>
      <p>Öğrencileriniz sınıf koduyla katılır; maxöğren'deki konu anlatımlarını ve testleri ödev olarak verirsiniz, kendi sorularınızı yazarsınız.</p></header>
    @if (view() === 'content') { <staff-teacher-content /> } @else {
    @if (error()) { <p class="lp-alert" role="alert">{{ error() }}</p> }
    @if (message()) { <p class="lp-ok" role="status">{{ message() }}</p> }
    @for (a of aiSettings(); track a.institutionId) {
      <div class="lp-card" data-testid="ai-setting">
        <h3>Yapay zekâ: öğrenci metni ayarı</h3>
        <p><strong>{{ a.name }}:</strong> {{ a.studentTextToCloud ? 'Gizlenerek bulut' : 'Yalnız kendi sunucumuz' }}</p>
        <p class="lp-muted">
          @if (a.studentTextToCloud) { Öğrencilerinizin yazdığı metinler, ad ve iletişim bilgileri gizlenerek yurt dışındaki yapay zekâ sağlayıcılarına gönderilebilir. }
          @else { Öğrencilerinizin yazdığı metinler yalnız Türkiye'deki kendi sunucumuzda çalışan modelle işlenir. }
          Bu ayarı yalnız platform yöneticisi değiştirir; değişiklik için bizimle iletişime geçin.</p>
      </div>
    }
    @if (seats(); as s) { @if (s.required) {
      <div class="lp-card lp-seats" data-testid="learning-seats">
        @if (s.planName) {
          <p><strong>{{ s.planName }}</strong> ({{ s.owner }}), {{ date(s.endsAt!) }} tarihine kadar</p>
          <p>Koltuk: <strong>{{ s.used }}/{{ s.capacity }}</strong> dolu@if (s.waiting) {, {{ s.waiting }} yer bu ay geri alınan koltuklar için bekliyor}.</p>
          <p class="lp-muted">Ödevdeki konu ve testler yalnız koltuk verdiğiniz öğrencilere açılır. Bir koltuk ayda en çok bir kez başka bir öğrenciye geçer.</p>
        } @else {
          <p>maxöğren koltuk paketiniz yok. Ödevlerin öğrencilere açılması için Abonelik sayfasından öğretmen ya da kurum paketi alın.</p>
        }
      </div>
    } }

    <div class="lp-grid">
      <div class="lp-card">
        <h3>Sınıflarınız</h3>
        <ul class="lp-list">
          @for (c of classes(); track c.id) {
            <li><button type="button" class="lp-row" [class.on]="c.id === classId()" [attr.aria-pressed]="c.id === classId()" (click)="openClass(c)">
              <span>{{ c.name }}</span><small>{{ c.memberCount }} öğrenci</small></button></li>
          } @empty { <li class="lp-muted">Henüz sınıf yok. Aşağıdan bir sınıf açın.</li> }
        </ul>
        <form class="lp-inline" (ngSubmit)="createClass()">
          <label>Yeni sınıf<input name="className" maxlength="80" [(ngModel)]="className" placeholder="Örn. 8-A Matematik"></label>
          <button type="submit" [disabled]="!className.trim() || busy()">Sınıf aç</button>
        </form>
      </div>

      @if (selected(); as c) {
        <div class="lp-card">
          <h3>{{ c.name }}</h3>
          <p>Katılım kodu: <strong class="lp-code">{{ c.code }}</strong></p>
          <p class="lp-muted">Öğrenciler maxöğren'de "Sınıfa katıl" ile bu kodu girer.</p>
          <div class="lp-actions"><button type="button" (click)="newCode(c)">Kodu yenile</button><button type="button" (click)="archive(c)">Sınıfı arşivle</button></div>
          <div class="lp-actions"><h4>Öğrenciler</h4><span class="lp-space"></span>
            @if (seats()?.required && seats()?.planName && members().length) { <button type="button" [disabled]="busy()" (click)="seatClass(c)">Hepsine koltuk ver</button> }</div>
          <ul class="lp-list">@for (m of members(); track m.studentId) {
            <li class="lp-member"><span>{{ m.displayName }}</span>
              @if (seats()?.required) {
                @if (seatOf(m.studentId)?.hasSeat) { <span class="lp-chip">Koltuğu var</span>
                  <button type="button" class="lp-link" [disabled]="busy()" (click)="takeSeat(m.studentId)">Koltuğu geri al</button> }
                @else if (seats()?.planName) { <button type="button" class="lp-link" [disabled]="busy()" (click)="giveSeat(m.studentId)">Koltuk ver</button> }
              }
              <button type="button" class="lp-link" (click)="removeMember(c, m)">Sınıftan çıkar</button></li>
          } @empty { <li class="lp-muted">Bu sınıfa henüz katılan yok.</li> }</ul>
        </div>
      }
    </div>

    @if (selected(); as c) {
      <div class="lp-card">
        <div class="lp-actions"><h3>Ödevler</h3><span class="lp-space"></span><button type="button" (click)="refresh()" [disabled]="busy()">Yenile</button><button type="button" class="lp-primary" (click)="startDraft()">Yeni ödev</button></div>
        @if (assignmentTotal() || assignmentFiltered()) {
          <form class="lp-inline" role="search" aria-label="Ödevleri süz" (ngSubmit)="loadAssignments(1)">
            <label class="lp-field">Başlıkta ara<input type="search" name="assignmentSearch" maxlength="100" autocomplete="off" placeholder="Başlığın bir parçası"
              [ngModel]="assignmentSearch()" (ngModelChange)="setAssignmentSearch($event)"></label>
            <label class="lp-field">Durum<select name="assignmentStatus" [ngModel]="assignmentStatus()" (ngModelChange)="assignmentStatus.set($event); loadAssignments(1)">
              <option value="">Bütün durumlar</option><option value="Draft">Taslak</option><option value="Published">Yayında</option><option value="Closed">Kapandı</option></select></label>
            @if (assignmentFiltered()) { <button type="button" (click)="clearAssignmentFilters()">Süzgeçleri temizle</button> }
          </form>
        }
        <table class="lp-table"><thead><tr><th scope="col">Ödev</th><th scope="col">Teslim</th><th scope="col">Durum</th><th scope="col">Teslim eden</th><th scope="col"></th></tr></thead><tbody>
          @for (a of assignments(); track a.id) { <tr>
            <td>{{ a.title }}<br><small>{{ a.items.length }} içerik</small></td><td>{{ date(a.dueAt) }}</td><td>{{ statusName(a.status) }}</td>
            <td>{{ a.submitted }} / {{ a.recipients }}@if (a.needsGrading) { <br><small>{{ a.needsGrading }} puanlanacak</small> }</td>
            <td class="lp-actions">
              @if (a.status === 'Draft') { <button type="button" (click)="publish(a)">Yayımla</button> }
              @if (a.status !== 'Draft') { <button type="button" (click)="openReport(a)">Takip</button> }
              @if (a.status === 'Published') { <button type="button" (click)="close(a)">Kapat</button> }
            </td></tr>
          } @empty { <tr><td colspan="5" class="lp-muted">{{ assignmentFiltered() ? 'Bu süzgeçlere uyan ödev yok.' : 'Bu sınıfa henüz ödev vermediniz.' }}</td></tr> }
        </tbody></table>
        <staff-pager [page]="assignmentPage()" [pageSize]="assignmentPageSize" [total]="assignmentTotal()" label="Ödev" (go)="loadAssignments($event)" />
      </div>
    }

    @if (draft()) {
      <form class="lp-card lp-form" (ngSubmit)="saveDraft()" aria-labelledby="lp-new">
        <h3 id="lp-new">Yeni ödev</h3>
        <label>Başlık<input name="title" maxlength="150" required [(ngModel)]="title"></label>
        <label>Açıklama<textarea name="instructions" rows="3" maxlength="4000" [(ngModel)]="instructions"></textarea></label>
        <div class="lp-inline">
          <label>Teslim tarihi<input name="due" type="datetime-local" required [(ngModel)]="due"></label>
          <label class="lp-check"><input type="checkbox" name="late" [(ngModel)]="allowLate">Geç teslimi kabul et</label>
        </div>
        <label>Ders<select name="lesson" [ngModel]="lessonId()" (ngModelChange)="openLesson($event)">
          <option [ngValue]="null">Ders seçin</option>
          @for (l of lessons(); track l.id) { <option [ngValue]="l.id">{{ lessonName(l) }}</option> }</select></label>
        @if (lesson(); as l) {
          @for (t of l.topics; track t.id) {
            <fieldset class="lp-topic"><legend>{{ t.unitName }} · {{ t.name }}</legend>
              @for (i of t.items; track i.id) {
                <label class="lp-check"><input type="checkbox" [checked]="picked().has(i.id)" (change)="toggle(i.id)">{{ i.title }} <small>{{ i.roleName }}</small></label>
              }
            </fieldset>
          } @empty { <p class="lp-muted">Bu derste yayımlanmış konu yok.</p> }
        }
        <p class="lp-muted">{{ picked().size }} içerik seçildi. Ödev sınıfın bütün öğrencilerine, sonradan katılanlara da verilir.</p>
        <div class="lp-actions"><span class="lp-space"></span><button type="button" (click)="draft.set(false)">Vazgeç</button>
          <button type="submit" class="lp-primary" [disabled]="busy() || !title.trim() || !due || !picked().size">Taslak olarak kaydet</button></div>
      </form>
    }

    @if (report(); as r) {
      <div class="lp-card" aria-labelledby="lp-report">
        <div class="lp-actions"><h3 id="lp-report">{{ r.assignment.title }}: takip</h3><span class="lp-space"></span>
          <span>Ortalama {{ r.averagePercent === null ? '—' : '%' + round(r.averagePercent) }}</span><button type="button" (click)="report.set(null)">Kapat</button></div>
        <table class="lp-table"><thead><tr><th scope="col">Öğrenci</th><th scope="col">Durum</th><th scope="col">Biten</th><th scope="col">Puan</th><th scope="col"></th></tr></thead><tbody>
          @for (s of r.students; track s.studentId) { <tr>
            <td>{{ s.displayName }}</td><td>{{ recipientName(s.status) }}{{ s.late ? ' (geç)' : '' }}</td><td>{{ s.itemsDone }} / {{ r.assignment.items.length }}</td>
            <td>{{ s.percent === null ? '—' : '%' + round(s.percent) }}</td>
            <td>@if (s.status !== 'Assigned') { <button type="button" (click)="openWork(r, s.studentId)">{{ s.needsGrading ? 'Puanla' : 'Cevaplar' }}</button> }</td></tr>
          } @empty { <tr><td colspan="5" class="lp-muted">Bu ödevi alan öğrenci yok.</td></tr> }
        </tbody></table>
      </div>
    }

    @if (work(); as w) {
      <form class="lp-card lp-form" (ngSubmit)="grade(w)" aria-labelledby="lp-work">
        <h3 id="lp-work">{{ w.student.displayName }}: cevaplar</h3>
        <table class="lp-table"><thead><tr><th scope="col">Soru</th><th scope="col">Cevap</th><th scope="col">Sonuç</th><th scope="col">Puan</th></tr></thead><tbody>
          @for (a of w.answers; track a.sessionId + a.index) { <tr>
            <td>{{ a.index }}</td><td class="lp-answer">{{ answerText(a.responseJson) }}</td><td>{{ outcomeName(a.outcome) }}</td>
            <td>@if (a.outcome === 'Manual') { <input type="number" min="0" [max]="a.max" step="0.5" [name]="'g' + a.sessionId + a.index"
                [(ngModel)]="scores[a.sessionId + ':' + a.index]" [attr.aria-label]="a.index + '. soru puanı'"> / {{ a.max }} }
              @else { {{ a.score }} / {{ a.max }} }</td></tr>
          } @empty { <tr><td colspan="4" class="lp-muted">Bu ödevde test cevabı yok.</td></tr> }
        </tbody></table>
        <label>Öğrenciye not<textarea name="note" rows="2" maxlength="2000" [(ngModel)]="note"></textarea></label>
        <div class="lp-actions"><span class="lp-space"></span><button type="button" (click)="work.set(null)">Kapat</button>
          <button type="submit" class="lp-primary" [disabled]="busy()">Puanı kaydet</button></div>
      </form>
    }
  }
  </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [LEARNING_PANEL_STYLES]
})
export class StaffLearningPanelComponent {
  private readonly api = inject(StaffLearningService);
  private readonly destroyRef = inject(DestroyRef);
  readonly classes = signal<LearningClassView[]>([]);
  readonly classId = signal<string | null>(null);
  readonly members = signal<LearningMember[]>([]);
  readonly assignments = signal<AssignmentView[]>([]);
  /** The class's assignments: a page at a time, narrowed by status and a part of the title. */
  readonly assignmentTotal = signal(0);
  readonly assignmentPage = signal(1);
  readonly assignmentPageSize = 20;
  readonly assignmentSearch = signal('');
  readonly assignmentStatus = signal('');
  readonly assignmentFiltered = computed(() => !!(this.assignmentSearch().trim() || this.assignmentStatus()));
  private readonly typing = new Debounce();
  readonly lessons = signal<LearningLessonInfo[]>([]);
  readonly lessonId = signal<string | null>(null);
  readonly lesson = signal<TeacherLesson | null>(null);
  readonly picked = signal<Set<string>>(new Set());
  readonly draft = signal(false);
  readonly report = signal<AssignmentReport | null>(null);
  readonly work = signal<StudentWork | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  readonly seats = signal<TeacherSeats | null>(null);
  /** ADR-005 A4: shown only to a user who administers a kurum, and only where ai-service is configured. */
  readonly aiSettings = signal<InstitutionAiSetting[]>([]);
  readonly view = signal<'assignments' | 'content'>('assignments');
  readonly selected = computed(() => this.classes().find(c => c.id === this.classId()) ?? null);
  className = ''; title = ''; instructions = ''; due = ''; allowLate = false; note = '';
  scores: Record<string, number | null> = {};

  constructor() {
    this.loadClasses(); this.loadSeats();
    // 11.12.2026 live test: a student who joined or handed in while the page was open showed up only after a reload.
    const onReturn = () => { if (globalThis.document?.visibilityState === 'visible') this.refresh(); };
    globalThis.document?.addEventListener('visibilitychange', onReturn);
    this.destroyRef.onDestroy(() => globalThis.document?.removeEventListener('visibilitychange', onReturn));
    this.api.aiSetting().subscribe({ next: s => this.aiSettings.set(s.enabled ? s.institutions : []), error: () => this.aiSettings.set([]) });
  }

  /** ADR-004 L3.3: a failure to read the seats leaves the panel as it was (seats are then not shown). */
  loadSeats(): void { this.api.seats().subscribe({ next: s => this.seats.set(s), error: () => this.seats.set(null) }); }
  seatOf(studentId: string): SeatStudent | undefined { return this.seats()?.students.find(s => s.studentId === studentId); }
  giveSeat(studentId: string): void { this.call(this.api.giveSeat(studentId), r => { this.seats.set(r.seats); r.done ? this.message.set(r.message) : this.error.set(r.message); }); }
  takeSeat(studentId: string): void { this.call(this.api.takeSeat(studentId), r => { this.seats.set(r.seats); r.done ? this.message.set(r.message) : this.error.set(r.message); }); }
  seatClass(c: LearningClassView): void { this.call(this.api.seatClass(c.id), r => { this.seats.set(r.seats); r.refused ? this.error.set(r.message) : this.message.set(r.message); }); }

  date(value: string): string { return new Date(value).toLocaleString('tr-TR', { dateStyle: 'medium', timeStyle: 'short' }); }
  round(value: number): number { return Math.round(value); }
  lessonName(l: LearningLessonInfo): string { return [l.examCode, l.grade ? `${l.grade}. sınıf` : null, l.name].filter(Boolean).join(' · '); }
  statusName(status: string): string { return ({ Draft: 'Taslak', Published: 'Yayında', Closed: 'Kapandı' } as Record<string, string>)[status] ?? status; }
  recipientName(status: string): string { return ({ Assigned: 'Teslim etmedi', Submitted: 'Puanlanacak', Graded: 'Teslim etti' } as Record<string, string>)[status] ?? status; }
  outcomeName(outcome: string): string {
    return ({ Correct: 'Doğru', Wrong: 'Yanlış', Empty: 'Boş', Partial: 'Kısmen doğru', Manual: 'Puanlanacak' } as Record<string, string>)[outcome] ?? outcome;
  }
  answerText(json: string | null): string {
    if (!json) return '—';
    try {
      const parts = (JSON.parse(json) as { parts?: Record<string, unknown> }).parts ?? {};
      return Object.values(parts).map(v => typeof v === 'string' ? v : JSON.stringify(v)).join(' · ');
    } catch { return json; }
  }

  /** Classes, the open class's students and the assignment page again, quietly (no error banner for a background read). */
  refresh(): void {
    this.api.classes().subscribe({ next: list => this.classes.set(list.filter(c => !c.archivedAt)), error: () => undefined });
    const id = this.classId();
    if (!id) return;
    this.api.members(id).subscribe({ next: m => this.members.set(m), error: () => undefined });
    this.loadAssignments(this.assignmentPage());
    const open = this.report();
    if (open) this.api.report(open.assignment.id).subscribe({ next: r => this.report.set(r), error: () => undefined });
  }

  loadClasses(): void {
    this.call(this.api.classes(), list => {
      this.classes.set(list.filter(c => !c.archivedAt));
      if (!this.selected() && this.classes().length) this.openClass(this.classes()[0]);
    });
  }

  openClass(c: LearningClassView): void {
    this.classId.set(c.id); this.report.set(null); this.work.set(null); this.draft.set(false);
    this.call(this.api.members(c.id), m => this.members.set(m));
    this.assignmentSearch.set(''); this.assignmentStatus.set('');
    this.loadAssignments(1);
  }

  createClass(): void {
    this.call(this.api.createClass(this.className.trim()), created => {
      this.className = ''; this.classes.update(list => [...list, created]); this.openClass(created);
      this.message.set(`"${created.name}" açıldı. Katılım kodu: ${created.code}`);
    });
  }

  newCode(c: LearningClassView): void {
    this.call(this.api.newCode(c.id), updated => { this.classes.update(list => list.map(x => x.id === updated.id ? updated : x)); this.message.set('Yeni kod oluşturuldu; eski kod artık geçmez.'); });
  }

  archive(c: LearningClassView): void {
    this.call(this.api.archive(c.id), () => { this.classId.set(null); this.loadClasses(); this.message.set('Sınıf arşivlendi.'); });
  }

  removeMember(c: LearningClassView, m: LearningMember): void {
    this.call(this.api.removeMember(c.id, m.studentId), () => this.members.update(list => list.filter(x => x.studentId !== m.studentId)));
  }

  startDraft(): void {
    this.draft.set(true); this.report.set(null); this.work.set(null);
    this.title = ''; this.instructions = ''; this.due = ''; this.allowLate = false; this.picked.set(new Set());
    if (!this.lessons().length) this.call(this.api.lessons(), l => this.lessons.set(l));
  }

  openLesson(id: string | null): void {
    this.lessonId.set(id); this.lesson.set(null);
    if (id) this.call(this.api.lesson(id), l => this.lesson.set(l));
  }

  toggle(id: string): void {
    this.picked.update(set => { const next = new Set(set); if (next.has(id)) next.delete(id); else next.add(id); return next; });
  }

  saveDraft(): void {
    const classId = this.classId();
    if (!classId) return;
    this.call(this.api.create({ classId, title: this.title.trim(), instructions: this.instructions.trim() || null, availableFrom: null,
      dueAt: new Date(this.due).toISOString(), allowLate: this.allowLate, packageItemIds: [...this.picked()], studentIds: null }), created => {
      this.draft.set(false); this.assignmentSearch.set(''); this.assignmentStatus.set(''); this.loadAssignments(1);
      this.message.set('Ödev taslak olarak kaydedildi. Yayımlayınca öğrencilerinize görünür.');
    });
  }

  publish(a: AssignmentView): void {
    this.call(this.api.publish(a.id), updated => { this.replace(updated); this.message.set('Ödev yayımlandı.'); });
  }

  close(a: AssignmentView): void { this.call(this.api.close(a.id), updated => this.replace(updated)); }

  openReport(a: AssignmentView): void { this.work.set(null); this.call(this.api.report(a.id), r => this.report.set(r)); }

  openWork(r: AssignmentReport, studentId: string): void {
    this.call(this.api.work(r.assignment.id, studentId), w => {
      this.scores = {}; this.note = w.student.teacherNote ?? '';
      for (const a of w.answers) if (a.outcome === 'Manual') this.scores[`${a.sessionId}:${a.index}`] = null;
      this.work.set(w);
    });
  }

  grade(w: StudentWork): void {
    const r = this.report();
    if (!r) return;
    const answers = Object.entries(this.scores).filter(([, score]) => score !== null && score !== undefined)
      .map(([key, score]) => { const [sessionId, index] = key.split(':'); return { sessionId, index: Number(index), score: Number(score) }; });
    this.call(this.api.grade(r.assignment.id, w.student.studentId, answers, this.note.trim() || null), () => {
      this.work.set(null); this.openReport(r.assignment); this.message.set('Puan kaydedildi.');
    });
  }

  setAssignmentSearch(text: string): void { this.assignmentSearch.set(text); this.typing.run(() => this.loadAssignments(1)); }
  clearAssignmentFilters(): void { this.assignmentSearch.set(''); this.assignmentStatus.set(''); this.loadAssignments(1); }
  loadAssignments(page: number): void {
    const c = this.selected();
    if (!c) return;
    this.call(this.api.assignments(c.id, { status: this.assignmentStatus(), search: this.assignmentSearch(), page, pageSize: this.assignmentPageSize }), result => {
      this.assignments.set(result.items); this.assignmentTotal.set(result.total); this.assignmentPage.set(result.page);
    });
  }

  private replace(updated: AssignmentView): void { this.assignments.update(list => list.map(x => x.id === updated.id ? updated : x)); }

  private call<T>(request: Observable<T>, next: (value: T) => void): void {
    this.busy.set(true); this.error.set(''); this.message.set('');
    request.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: value => { this.busy.set(false); next(value); },
      error: e => { this.busy.set(false); this.error.set(learningProblem(e)); }
    });
  }
}
