import { CoachingLearningSetupService, LearningContext } from '../../../core/services/coaching-learning-setup.service';
import { contextExamCodes } from './student-goal-context';
import { coachingFeedback, coachingToaster } from '../coaching-feedback';
import { CommonModule } from '@angular/common';
import { Component, DestroyRef, computed, inject, input, output, signal, ChangeDetectionStrategy } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { catchError, finalize, forkJoin, of } from 'rxjs';
import { CoachingStudentExamsService, LessonAnswers, StudentExam, StudentExamType } from '../../../core/services/coaching-student-exams.service';
import { CoachingStudyPlanningService, StudyTopic, TargetPage } from '../../../core/services/coaching-study-planning.service';
import { PracticeExamInput, PracticeExamProfile, examTypeForProfile, practiceExamName, practiceTotals, requiresSections } from '../../../core/models/practice-exam';
import { PracticeExamEditorComponent } from './practice-exam-editor.component';
import { StudentScoreEstimateComponent } from './student-score-estimate.component';
import { StudentInstitutionExamsComponent } from './student-institution-exams.component';

import { CoachingDatePipe, CoachingLabelPipe } from '../coaching-labels';
@Component({ selector: 'app-student-exam-results', standalone: true, imports: [CoachingDatePipe, CoachingLabelPipe, CommonModule, FormsModule, PracticeExamEditorComponent, StudentInstitutionExamsComponent, StudentScoreEstimateComponent],
  templateUrl: './student-exam-results.component.html', changeDetection: ChangeDetectionStrategy.Eager,
 styleUrl: './student-study-plans.component.scss' })
export class StudentExamResultsComponent {
  /** T6: inside the Denemeler sheet only the entry form is shown; `editId` opens one of the student's own results. */
  readonly formOnly = input(false);
  readonly editId = input<string | null>(null);
  /** T6: a result was saved or deleted, so the overview can reload. */
  readonly saved = output<void>();
  private readonly learningSetup = inject(CoachingLearningSetupService);
  readonly learningContext = signal<LearningContext|null>(null);
  readonly profileWarning = signal('');
  private readonly toaster = coachingToaster();
  private readonly service = inject(CoachingStudentExamsService);
  // One key per new result: retries of the same form reuse it; it changes after a successful create.
  private createKey = crypto.randomUUID();
  private readonly catalog = inject(CoachingStudyPlanningService);
  private readonly destroyRef = inject(DestroyRef);
  readonly page = signal<TargetPage<StudentExam>>({ items: [], totalCount: 0, pageNumber: 1, pageSize: 20 });
  readonly topics = signal<TargetPage<StudyTopic>>({ items: [], totalCount: 0, pageNumber: 1, pageSize: 20 });
  readonly catalogLessons = computed(() => [...new Map(this.topics().items.filter(x => x.lessonId).map(x => [x.lessonId!, x])).values()]);
  readonly busy = signal(false); readonly stale = signal(false);
  readonly error = signal<string | null>(null); readonly success = signal<string | null>(null);
  selected: StudentExam | null = null;
  private autoTitle = '';
  title = ''; examType: StudentExamType = 'Mock'; examDate = ''; score: number | null = null; maxScore = 100;
  correctAnswers = 0; wrongAnswers = 0; emptyAnswers = 0;
  lessons: LessonAnswers[] = []; search = ''; grade: number | null = null; examCode = '';
  confirmed = false; dirty = false;
  readonly profiles = signal<PracticeExamProfile[]>([]);
  practiceExam: PracticeExamInput | null = null;
  readonly examTypes: { value: StudentExamType; label: string }[] = [
    { value: 'Mock', label: 'Deneme' }, { value: 'LGS', label: 'LGS denemesi' }, { value: 'YKS', label: 'YKS denemesi' },
    { value: 'AGS', label: 'AGS / ÖABT denemesi' }, { value: 'YDS', label: 'YDS denemesi' }, { value: 'YOKDIL', label: 'YÖKDİL denemesi' },
    { value: 'Weekly', label: 'Haftalık' }, { value: 'Monthly', label: 'Aylık' }, { value: 'MidTerm', label: 'Ara sınav' },
    { value: 'Final', label: 'Final' }, { value: 'Quiz', label: 'Kısa sınav' } ];
  ngOnInit() {
    if (!this.formOnly()) this.loadList();
    const editId = this.editId();
    if (editId) void this.open(editId);
    forkJoin({profiles:this.service.profiles(),setup:this.learningSetup.get().pipe(catchError(()=>{
      this.profileWarning.set('Profil tercihlerin yüklenemedi; deneme kapsamını kendin seçebilirsin.');return of({context:null});
    }))}).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: ({profiles,setup}) => {this.profiles.set(profiles);this.learningContext.set(setup.context);this.suggestScope();},
      error: () => this.error.set('Deneme kapsamları yüklenemedi. Sayfayı yenileyip tekrar dene.')
    });
  }
  availableProfiles(): PracticeExamProfile[] {
    if(this.selected)return this.profiles();
    const codes=contextExamCodes(this.learningContext());return codes.length?this.profiles().filter(x=>codes.includes(x.code)):this.profiles();
  }
  private suggestScope(){
    if(this.selected || this.dirty || this.practiceExam)return;
    const code=contextExamCodes(this.learningContext())[0];const profile=this.profiles().find(x=>x.code===code);if(!profile)return;
    this.examType=examTypeForProfile(code);this.useCentralExamScale();
    this.practiceExam={examCode:code,sections:profile.sections.map(x=>({sectionCode:x.code,correct:0,wrong:0,empty:x.questionCount}))};
    if(!this.title.trim()){this.autoTitle=`${practiceExamName(code)} denemesi`;this.title=this.autoTitle;}
    if(!this.examDate)this.examDate=new Intl.DateTimeFormat('en-CA',{timeZone:'Europe/Istanbul',year:'numeric',month:'2-digit',day:'2-digit'}).format(new Date());
  }

  /** Live test 16.11.2026 (#13): LGS and YKS are scored out of 500; the scale stood at 100 for them. A scale the student typed stays. */
  private useCentralExamScale() {
    if (this.maxScore === 100 && this.score === null && (this.examType === 'LGS' || this.examType === 'YKS')) this.maxScore = 500;
  }
  async practiceChanged(value: PracticeExamInput | null) {
    if (this.busy()) return;
    if (value && this.lessons.length && !await this.toaster.confirm('Deneme kapsamına geçmek mevcut serbest ders/konu satırlarını kaldıracak. Devam edilsin mi?')) return;
    this.practiceExam = value;
    if (value) {
      this.lessons = []; this.examType = examTypeForProfile(value.examCode);
      this.useCentralExamScale();
      // Roadmap O1: a new result is named after its scope and dated today until the student changes them.
      if (!this.title.trim() || this.title === this.autoTitle) { this.autoTitle = `${practiceExamName(value.examCode)} denemesi`; this.title = this.autoTitle; }
      if (!this.examDate) this.examDate = new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Istanbul', year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date());
    }
    this.changed();
  }
  changed() { if (!this.busy()) { this.dirty = true; this.confirmed = false; this.success.set(null); } }
  loadList(pageNumber = 1) {
    if (this.busy()) return;
    this.busy.set(true); this.error.set(null);
    this.service.list(pageNumber).pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.busy.set(false)))
      .subscribe({ next: page => this.page.set(page), error: () => this.error.set('Sonuçlar yüklenemedi. Yeniden dene.') });
  }
  searchTopics(pageNumber = 1) {
    if (this.busy()) return;
    this.busy.set(true);
    this.catalog.searchTopics(this.search, this.grade, this.examCode, pageNumber)
      .pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.busy.set(false)))
      .subscribe({ next: page => this.topics.set(page), error: () => this.error.set('Konu listesi yüklenemedi. Seçimlerin korundu.') });
  }
  addTopic(id: string) {
    if (this.busy() || this.lessons.length >= 50) return;
    const topic = this.topics().items.find(x => x.id === id);
    if (!topic?.lessonId || this.lessons.some(x => x.topicId === id || (x.lessonId === topic.lessonId && !x.topicId))) return;
    this.lessons.push({ lessonId: topic.lessonId, topicId: id, lessonName: topic.lessonName, topicName: topic.name,
      questionCount: 1, correct: 0, wrong: 0, empty: 1 }); this.changed();
  }
  addLesson(lessonId: string) {
    if (this.busy() || this.lessons.length >= 50 || this.lessons.some(x => x.lessonId === lessonId)) return;
    const lesson = this.catalogLessons().find(x => x.lessonId === lessonId);
    if (!lesson) return;
    this.lessons.push({ lessonId, topicId: null, lessonName: lesson.lessonName, topicName: null,
      questionCount: 1, correct: 0, wrong: 0, empty: 1 }); this.changed();
  }
  removeTopic(index: number) { if (!this.busy()) { this.lessons.splice(index, 1); this.changed(); } }
  async newExam() {
    if (!await this.canLeavePage()) return;
    this.selected = null; this.title = ''; this.examDate = ''; this.score = null; this.maxScore = 100;
    this.examType = 'Mock'; this.correctAnswers = this.wrongAnswers = this.emptyAnswers = 0; this.lessons = [];
    this.practiceExam = null;
    this.dirty = false; this.confirmed = false; this.stale.set(false); this.error.set(null); this.success.set(null);
    this.suggestScope();
  }
  async open(id: string) {
    if (!await this.canLeavePage()) return;
    this.busy.set(true);
    this.service.get(id).pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.busy.set(false)))
      .subscribe({ next: exam => this.apply(exam), error: () => this.error.set('Sonuç yüklenemedi. Mevcut formun korundu.') });
  }
  private apply(exam: StudentExam) {
    this.selected = exam; this.title = exam.title; this.examType = exam.examType; this.examDate = exam.examDate;
    this.score = exam.score; this.maxScore = exam.maxScore;
    this.practiceExam = exam.practiceExam ? structuredClone(exam.practiceExam) : null;
    this.correctAnswers = exam.correctAnswers; this.wrongAnswers = exam.wrongAnswers; this.emptyAnswers = exam.emptyAnswers;
    this.lessons = exam.lessons?.map(x => ({ ...x })) ?? []; this.confirmed = false; this.dirty = false; this.stale.set(false);
  }
  save() {
    if (this.busy() || this.stale() || !this.confirmed) return;
    if (requiresSections(this.examType) && !this.practiceExam) { this.error.set('Deneme kapsamını ve ders cevaplarını gir.'); return; }
    const totals = practiceTotals(this.practiceExam, this.profiles());
    if (this.practiceExam && !totals) { this.error.set('Deneme derslerinin doğru/yanlış/boş sayılarını kontrol et.'); return; }
    const date = /^\d{4}-\d{2}-\d{2}$/.test(this.examDate) ? new Date(`${this.examDate}T00:00:00Z`) : new Date(NaN);
    const counts = totals ? [totals.correct, totals.wrong, totals.empty] : this.lessons.length ? [this.lessons.reduce((a, x) => a + x.correct, 0), this.lessons.reduce((a, x) => a + x.wrong, 0), this.lessons.reduce((a, x) => a + x.empty, 0)]
      : [this.correctAnswers, this.wrongAnswers, this.emptyAnswers];
    // Live test 13.11.2026: one message for every mistake did not say which field was wrong.
    const missing = !this.title.trim() ? 'Deneme adını yaz.'
      : !Number.isFinite(date.getTime()) ? 'Deneme tarihini seç.'
      // Paket I4 (user decision 14.11.2026): a practice exam solved at home has no result document; the score may be left empty.
      : this.score !== null && !Number.isFinite(this.score) ? 'Puan sayı olmalı; puanın yoksa alanı boş bırak.'
      : this.score !== null && (this.score < 0 || this.score > this.maxScore) ? 'Puan, 0 ile puan ölçeği arasında olmalı.' : null;
    if (missing) { this.error.set(missing); return; }
    if (!this.title.trim() || this.title.trim().length > 200 || !Number.isFinite(date.getTime())
      || date.toISOString().slice(0, 10) !== this.examDate || this.examDate <= '0001-01-01'
      || !Number.isFinite(this.maxScore) || this.maxScore <= 0 || this.maxScore > 999.99
      || this.score !== null && (!Number.isFinite(this.score) || this.score < 0 || this.score > this.maxScore)
      || counts.some(x => !Number.isInteger(x) || x < 0) || counts.reduce((a, x) => a + x, 0) > 1000
      || this.lessons.some(x => !Number.isInteger(x.questionCount) || x.questionCount < 1 || x.questionCount > 1000
        || [x.correct, x.wrong, x.empty].some(n => !Number.isInteger(n) || n < 0) || x.correct + x.wrong + x.empty !== x.questionCount)) {
      this.error.set('Başlık, tarih, puan ve doğru/yanlış/boş sayılarını kontrol et. Ders/konu toplamları soru sayısıyla eşleşmeli.'); return;
    }
    const input = { title: this.title.trim(), examType: this.examType, examDate: this.examDate, score: this.score,
      maxScore: this.maxScore, correctAnswers: counts[0], wrongAnswers: counts[1], emptyAnswers: counts[2], lessons: this.lessons.map(x => ({ ...x })), practiceExam: this.practiceExam };
    const isNew = !this.selected;
    const write = this.selected ? this.service.replace(this.selected.id, this.selected.version, input) : this.service.create(input, this.createKey);
    this.busy.set(true); this.error.set(null);
    write.pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.busy.set(false))).subscribe({ next: exam => {
      if (isNew) this.createKey = crypto.randomUUID();
      this.apply(exam); this.success.set('Sonucun kaydedildi. Öğrenci beyanı olarak raporlanacak.'); this.saved.emit();
      this.page.update(page => ({ ...page, totalCount: page.totalCount + (isNew ? 1 : 0), items: [exam, ...page.items.filter(x => x.id !== exam.id)].slice(0, 20) }));
    }, error: error => { this.confirmed = false; if (error?.status === 409) this.stale.set(true);
      this.error.set(error?.status === 409 ? 'Sonuç değişti. Kaydı yeniden yükle; formun henüz kaydedilmedi.' : 'Sonuç kaydedilemedi. Bilgilerin korundu; kontrol edip yeniden dene.'); } });
  }
  async deleteSelected() {
    if (this.busy() || this.dirty || !this.selected || !await this.toaster.confirm('Bu öğrenci beyanını kalıcı olarak silmek istiyor musun?')) return;
    const exam = this.selected; this.busy.set(true);
    this.service.delete(exam.id, exam.version).pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.busy.set(false)))
      .subscribe({ next: () => { this.selected = null; this.lessons = []; this.practiceExam = null; this.title = ''; this.score = null; this.confirmed = false;
          this.page.update(page => ({ ...page, items: page.items.filter(x => x.id !== exam.id), totalCount: Math.max(0, page.totalCount - 1) })); this.success.set('Sonuç silindi.'); this.saved.emit(); },
        error: error => { if (error?.status === 409) this.stale.set(true); this.error.set('Sonuç silinemedi. Güncel kaydı yükleyip tekrar dene.'); } });
  }
  async canLeavePage() { return !this.busy() && (!this.dirty || await this.toaster.confirm('Kaydedilmemiş değişiklikleri bırakmak istiyor musun?')); }
  private readonly feedback = coachingFeedback(this.success, this.error);
}
