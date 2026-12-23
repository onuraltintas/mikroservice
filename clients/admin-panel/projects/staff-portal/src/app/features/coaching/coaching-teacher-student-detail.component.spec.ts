import { ToasterService } from '../../../../../../src/app/core/services/toaster.service';
import { CoachingPracticeAdaptationService } from '../../../../../../src/app/core/services/coaching-practice-adaptation.service';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { DeferBlockBehavior, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { StudentStudyPlansComponent } from '../../../../../../src/app/features/coaching-portal/pages/student-study-plans.component';
import { CoachingTeacherStudentDetailComponent } from './coaching-teacher-student-detail.component';
import { CoachingTeacherStudent } from './coaching-teacher-students.service';
import { CoachingPracticeProgressService } from '../../../../../../src/app/core/services/coaching-practice-progress.service';
import { of } from 'rxjs';

describe('CoachingTeacherStudentDetailComponent', () => {
  it('does not close or navigate away from a pending finance form', async () => {
    const fixture = createDetail(); flushInitialReport(); const component = fixture.componentInstance;
    component.financeVisible.set(true); component.financePanel = { canLeavePage: async () => false };
    const back = vi.spyOn(component.back, 'emit'); (await component.toggleFinance()); (await component.goBack());
    expect(component.financeVisible()).toBe(true); expect(back).not.toHaveBeenCalled(); expect((await component.canLeavePage())).toBe(false);
  });
  it('Roadmap F1: shows the student score and rank estimate on request', () => {
    const fixture = createDetail(); flushInitialReport();
    http.expectNone(request => request.url.endsWith('/score-estimate'));
    (fixture.nativeElement.querySelector('[data-testid="toggle-score-estimate"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    http.expectOne(request => request.url === '/api/coaching/students/student-1/score-estimate').flush({
      estimates: [{ scoreType: 'LGS', name: 'LGS', modelYear: 2026, score: 412.5, scoreLow: 400, scoreHigh: 425, rank: 52000, rankBest: 48000, rankWorst: 56000,
        percentile: 4.1, examsUsed: 3, lastExamDate: '2026-10-20T00:00:00Z', includesDiplomaGrade: false }],
      target: null, notice: null
    });
    fixture.detectChanges();
    const card = fixture.nativeElement.querySelector('[data-testid="score-estimate"]') as HTMLElement;
    expect(card.textContent).toContain('Puan ve sıralama tahmini');
    expect(card.textContent).toContain('412,5');
  });
  // 01.11.2026: a score type ÖSYM does not compute (0,5 ham puan, 2026 YKS Kılavuzu Tablo 1D) is named with the tests it needs,
  // in words that address neither the student nor the teacher.
  it('shows a YKS score type that is not computed and the tests it needs', () => {
    const fixture = createDetail(); flushInitialReport();
    (fixture.nativeElement.querySelector('[data-testid="toggle-score-estimate"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    http.expectOne(request => request.url === '/api/coaching/students/student-1/score-estimate').flush({
      estimates: [], target: null, notice: null,
      notComputed: [{ scoreType: 'EA', name: 'YKS Eşit Ağırlık', modelYear: 2026, notComputedReason: 'minRawScore', examsUsed: 3, lastExamDate: '2026-10-20T00:00:00Z',
        failedConditions: [{ anyOf: [{ code: 'AMAT', name: 'AYT Matematik', rawScore: 0.25 },
          { code: 'TDESB1', name: 'AYT Türk Dili ve Edebiyatı-Sosyal Bilimler-1', rawScore: 0 }] }] }]
    });
    fixture.detectChanges();
    const row = fixture.nativeElement.querySelector('[data-testid="estimate-not-computed"]') as HTMLElement;
    expect(row.textContent).toContain('YKS Eşit Ağırlık: puan hesaplanmaz');
    expect(row.textContent).toContain('Bu puan türünde puan hesaplanmaz: AYT Matematik ya da AYT Türk Dili ve Edebiyatı-Sosyal Bilimler-1 testinden en az 0,5 ham puan gerekir.');
    expect(row.textContent).toContain('Son 3 denemenin ortalama ham puanı: AYT Matematik 0,25, AYT Türk Dili ve Edebiyatı-Sosyal Bilimler-1 0.');
    expect(row.textContent).not.toMatch(/\b(sen|senin|siz|sizin)\b/);
  });
  // Paket B (05.11.2026): the teacher sees MEB-AGS with its ± range and the YDS level in words that address nobody.
  it('shows MEB-AGS with its range and YDS with its level', () => {
    const fixture = createDetail(); flushInitialReport();
    (fixture.nativeElement.querySelector('[data-testid="toggle-score-estimate"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    http.expectOne(request => request.url === '/api/coaching/students/student-1/score-estimate').flush({
      estimates: [{ scoreType: 'P2_SINIF', name: 'MEB-AGS P2 · Sınıf Öğretmenliği', modelYear: 2026, score: 71.2, scoreLow: 69.5, scoreHigh: 72.9, rank: null,
        rankBest: null, rankWorst: null, percentile: null, examsUsed: 2, lastExamDate: '2026-10-20T00:00:00Z', includesDiplomaGrade: false,
        group: 'MEB-AGS', label: 'Yaklaşık tahmin', margin: 1.7, scaleMin: 0, scaleMax: 100 }],
      languageScores: [{ examCode: 'YDS_EN', name: 'YDS · İngilizce', score: 72.5, scoreLow: 72.5, scoreHigh: 72.5, examsUsed: 1, lastExamDate: '2026-10-20T00:00:00Z',
        level: 'C', label: 'Deneme sonucuna göre', exact: true, scaleMax: 100 }],
      target: null, notice: null
    });
    fixture.detectChanges();
    const card = fixture.nativeElement.querySelector('[data-testid="score-estimate"]') as HTMLElement;
    expect(card.textContent).toContain('MEB-AGS P2 · Sınıf Öğretmenliği: yaklaşık 71,2 puan (69,5–72,9), model payı ±1,7');
    expect(card.textContent).not.toContain('Tahmini sıralama');
    expect(card.textContent).toContain('YDS · İngilizce: 72,5 puan (72,5–72,5), Seviye C');
    expect(card.textContent).not.toMatch(/\b(sen|senin|denemene|siz|sizin)\b/);
  });
  let http: HttpTestingController;
  const student: CoachingTeacherStudent = {
    userId: 'student-1',
    firstName: 'Ayşe',
    lastName: 'Yılmaz',
    fullName: 'Ayşe Yılmaz',
    gradeLevel: 8,
    institutionName: 'Atatürk Ortaokulu',
    assignmentStartDate: '2026-09-01T00:00:00Z'
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      deferBlockBehavior: DeferBlockBehavior.Manual,
      imports: [CoachingTeacherStudentDetailComponent],
      providers: [{provide:CoachingPracticeAdaptationService,useValue:{get:()=>of({exams:[],advice:[]})}},provideHttpClient(withXhr()), provideHttpClientTesting(), {provide:CoachingPracticeProgressService,useValue:{get:()=>of({trends:[],goals:[],recovery:[]})}}]
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  // Roadmap D5: the motivation card loads on its own; its request is not part of these report checks.
  afterEach(() => { http.match(request => request.url.endsWith('/motivation') || request.url.endsWith('/planning-permission') || request.url.endsWith('/study/resources')); http.verify(); });
  afterEach(() => vi.restoreAllMocks());
  afterEach(() => vi.unstubAllGlobals());

  function createDetail() {
    const fixture = TestBed.createComponent(CoachingTeacherStudentDetailComponent);
    fixture.componentRef.setInput('student', student);
    fixture.detectChanges();
    return fixture;
  }

  function flushInitialReport() {
    http.expectOne('/api/reports/student/student-1/progress').flush({
      studentId: 'student-1',
      totalAssignments: 8,
      submittedAssignments: 6,
      gradedAssignments: 4,
      averageAssignmentPercentage: 82,
      totalExams: 3,
      averageExamPercentage: 76,
      totalGoals: 2,
      completedGoals: 1,
      averageGoalProgress: 65,
      totalSessions: 5,
      upcomingSessions: 1,
      attendedSessions: 4,
      attendancePercentage: 80
    });
    http.expectOne('/api/reports/student/student-1/history?pageNumber=1&pageSize=10&type=Assignments').flush({
      items: [{
        id: 'assignment-1',
        type: 'Assignments',
        title: 'Kesirler çalışma kağıdı',
        eventDate: '2026-09-10T10:00:00Z',
        status: 'Graded',
        score: 82,
        maxScore: 100
      }],
      pageNumber: 1,
      pageSize: 10,
      totalCount: 1,
      totalPages: 1
    });
  }

  it('shows the student summary and coaching history, including earlier institution records', () => {
    const fixture = createDetail();
    flushInitialReport();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Ayşe Yılmaz');
    expect(fixture.nativeElement.textContent).toContain('6 / 8 teslim');
    expect(fixture.nativeElement.textContent).toContain('Kesirler çalışma kağıdı');
    expect(fixture.nativeElement.textContent).toContain('önceki kurumlarında oluşan Koçluk kayıtları da kapsanır');
  });
  it('opens a session briefing with fresh summary and two scoped weekly reports without a plan editor', async () => {
    const fixture = createDetail(); flushInitialReport(); fixture.detectChanges();
    (await fixture.componentInstance.openSessionBrief());
    http.expectOne('/api/reports/student/student-1/progress').flush(fixture.componentInstance.progress()); fixture.detectChanges();
    const reports = http.match(r => r.url === '/api/coaching/staff/students/student-1/study/report'); expect(reports.length).toBe(2);
    for (const report of reports) report.flush({ success: true, data: { fromDate: report.request.params.get('fromDate'), toDate: report.request.params.get('toDate'),
      source: 'StudentReported', reason: 'NoScheduledTasks', scheduledTasks: 0, completedTasks: 0, plannedMinutes: 0, actualMinutes: null, completionPercentage: null, topics: [] } });
    http.expectNone(r => r.url.includes('/study/plans') || r.url.includes('/study/availability')); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Seans hazırlık özeti'); expect(fixture.nativeElement.textContent).toContain('Haftalar arası çalışma karşılaştırması');
    expect(fixture.nativeElement.querySelector('[role="tab"][aria-selected="true"]').textContent).toBe('Çalışma raporu');
    expect(fixture.debugElement.query(By.directive(StudentStudyPlansComponent))).toBeNull();
    (await fixture.componentInstance.openSessionBrief()); fixture.detectChanges();
    http.expectOne('/api/reports/student/student-1/progress').flush(fixture.componentInstance.progress());
    const refreshed = http.match(r => r.url === '/api/coaching/staff/students/student-1/study/report');
    expect(refreshed.length).toBe(2);
    for (const report of refreshed) report.flush({ success: true, data: { fromDate: report.request.params.get('fromDate'), toDate: report.request.params.get('toDate'),
      source: 'StudentReported', reason: 'NoScheduledTasks', scheduledTasks: 0, completedTasks: 0, plannedMinutes: 0, actualMinutes: null, completionPercentage: null, topics: [] } });
  });

  it.each(['section', 'roster', 'brief'])('protects an unsaved weekly plan when leaving through %s', async transition => {
    const fixture = createDetail(); flushInitialReport(); fixture.detectChanges();
    const toggle = Array.from(fixture.nativeElement.querySelectorAll('button')).find((button: any) => button.textContent.includes('Haftalık plan')) as HTMLButtonElement;
    toggle.click(); fixture.detectChanges();
    http.expectOne('/api/coaching/staff/students/student-1/study/availability').flush({ success: true, data: null });
    http.expectOne('/api/coaching/staff/students/student-1/study/plans?pageNumber=1&pageSize=20').flush({ success: true, data: { items: [], totalCount: 0, pageNumber: 1, pageSize: 20 } });
    const editor = fixture.debugElement.query(By.directive(StudentStudyPlansComponent)).componentInstance as StudentStudyPlansComponent;
    // 22.11.2026: "Yeni taslak" makes an empty draft at once; an unsaved new name is what is protected here.
    (await editor.newDraft());
    const draft = { id: 'draft-1', version: 0, status: 'Draft', title: 'Elle hazırlanan plan', tasks: [] };
    http.expectOne('/api/coaching/staff/students/student-1/study/plans').flush({ success: true, data: draft });
    http.expectOne('/api/coaching/staff/students/student-1/study/plans?pageNumber=1&pageSize=20').flush({ success: true, data: { items: [draft], totalCount: 1, pageNumber: 1, pageSize: 20 } });
    editor.draftTitle = 'Kaydedilmemiş hafta';
    const developmentTabs=Array.from(fixture.nativeElement.querySelectorAll('staff-coaching-study [role="tab"]')) as HTMLButtonElement[];
    developmentTabs[0].click();fixture.detectChanges();developmentTabs.at(-1)!.click();fixture.detectChanges();
    expect(fixture.debugElement.query(By.directive(StudentStudyPlansComponent)).componentInstance).toBe(editor);
    expect(editor.draftTitle).toBe('Kaydedilmemiş hafta');
    vi.spyOn(TestBed.inject(ToasterService), 'confirm').mockResolvedValue(false);
    const back = vi.spyOn(fixture.componentInstance.back, 'emit');
    if (transition === 'section') toggle.click();
    else if (transition === 'brief') (await fixture.componentInstance.openSessionBrief());
    else (fixture.nativeElement.querySelector('[data-testid="back-to-roster"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(fixture.debugElement.query(By.directive(StudentStudyPlansComponent))).toBeTruthy();
    expect(back).not.toHaveBeenCalled();
    expect(editor.draftTitle).toBe('Kaydedilmemiş hafta');
  });

  it('filters a category and paginates its history', () => {
    const fixture = createDetail();
    flushInitialReport();
    fixture.detectChanges();

    const examTab = fixture.nativeElement.querySelector('button[role="tab"][data-history-type="Exams"]') as HTMLButtonElement;
    examTab.click();
    const examRequest = http.expectOne(request =>
      request.url === '/api/reports/student/student-1/history'
        && request.params.get('type') === 'Exams'
        && request.params.get('pageNumber') === '1');
    examRequest.flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 21, totalPages: 3 });
    fixture.detectChanges();

    fixture.componentInstance.historySearch = '  Fen sınavı  ';
    fixture.componentInstance.historyStatus = 'Result';
    fixture.componentInstance.historyFromDate = '2026-09-01';
    fixture.componentInstance.historyToDate = '2026-09-02';
    fixture.componentInstance.applyFilters();
    const expectedFromDate = '2026-09-01';
    const expectedToDate = '2026-09-02';

    const filteredRequest = http.expectOne(request =>
      request.url === '/api/reports/student/student-1/history'
        && request.params.get('type') === 'Exams'
        && request.params.get('pageNumber') === '1'
        && request.params.get('search') === 'Fen sınavı'
        && request.params.get('status') === 'Result'
        && request.params.get('fromDate') === expectedFromDate
        && request.params.get('toDate') === expectedToDate);
    filteredRequest.flush({ items: [], pageNumber: 1, pageSize: 10, totalCount: 21, totalPages: 3 });
    fixture.detectChanges();

    fixture.componentInstance.nextPage();
    const pageRequest = http.expectOne(request =>
      request.url === '/api/reports/student/student-1/history'
        && request.params.get('type') === 'Exams'
        && request.params.get('pageNumber') === '2'
        && request.params.get('search') === 'Fen sınavı');
    expect(pageRequest.request.method).toBe('GET');
    pageRequest.flush({ items: [], pageNumber: 2, pageSize: 10, totalCount: 21, totalPages: 3 });
  });
  it('shows student-reported practice nets and subject detail in the teacher history', () => {
    const fixture = createDetail(); flushInitialReport(); fixture.detectChanges();
    (fixture.nativeElement.querySelector('[data-history-type="Exams"]') as HTMLButtonElement).click();
    http.expectOne(request => request.url === '/api/reports/student/student-1/history' && request.params.get('type') === 'Exams').flush({
      items: [{ id: 'practice', type: 'Exams', title: 'TYT denemesi', eventDate: '2026-10-01', status: 'Result', score: 300, maxScore: 500,
        source: 'StudentReported', netSummary: { name: 'TYT', net: 29, sections: [{ sectionCode: 'MAT', name: 'Matematik', net: 29, correct: 30, wrong: 4, empty: 6 }] } }],
      pageNumber: 1, pageSize: 10, totalCount: 1, totalPages: 1
    }); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Öğrenci beyanı');
    expect(fixture.nativeElement.textContent).toContain('29.00 net');
    expect(fixture.nativeElement.querySelector('details').textContent).toContain('Matematik');
  });

  it('allows retrying a failed history request without losing the student summary', () => {
    const fixture = createDetail();
    http.expectOne('/api/reports/student/student-1/progress').flush({
      studentId: 'student-1', totalAssignments: 0, submittedAssignments: 0, gradedAssignments: 0,
      totalExams: 0, totalGoals: 0, completedGoals: 0, averageGoalProgress: 0,
      totalSessions: 0, upcomingSessions: 0, attendedSessions: 0
    });
    http.expectOne('/api/reports/student/student-1/history?pageNumber=1&pageSize=10&type=Assignments').flush({}, {
      status: 500,
      statusText: 'Server Error'
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('0 / 0 teslim');
    expect(fixture.nativeElement.textContent).toContain('Ödevler geçmişi yüklenemedi');
    const retry = fixture.nativeElement.querySelector('button[data-testid="retry-history"]') as HTMLButtonElement;
    retry.click();
    http.expectOne('/api/reports/student/student-1/history?pageNumber=1&pageSize=10&type=Assignments').flush({
      items: [], pageNumber: 1, pageSize: 10, totalCount: 0, totalPages: 1
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Bu kategoride kayıt bulunmuyor');
  });

  it('distinguishes an expired session from a forbidden student report', () => {
    const fixture = createDetail();
    http.expectOne('/api/reports/student/student-1/progress').flush({}, {
      status: 401,
      statusText: 'Unauthorized'
    });
    http.expectOne('/api/reports/student/student-1/history?pageNumber=1&pageSize=10&type=Assignments').flush({}, {
      status: 403,
      statusText: 'Forbidden'
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Oturum süreniz sona erdi');
    expect(fixture.nativeElement.textContent).toContain('Bu öğrenci raporunu görüntüleme yetkiniz bulunmuyor');
  });

  it('exports all filtered history pages before offering a CSV download', async () => {
    const fixture = createDetail();
    flushInitialReport();
    fixture.componentInstance.historySearch = '  Fen  ';
    fixture.componentInstance.historyStatus = 'Result';
    fixture.componentInstance.historyFromDate = '2026-09-01';
    const expectedFromDate = '2026-09-01';
    const createObjectURL = vi.fn(() => 'blob:coaching-history');
    vi.stubGlobal('URL', { createObjectURL, revokeObjectURL: vi.fn() });
    const anchorClick = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);

    const exportPromise = fixture.componentInstance.exportHistory();
    const request = http.expectOne(candidate =>
      candidate.url === '/api/reports/student/student-1/history'
        && candidate.params.get('pageNumber') === '1'
        && candidate.params.get('pageSize') === '100'
        && candidate.params.get('type') === 'Assignments'
        && candidate.params.get('search') === 'Fen'
        && candidate.params.get('status') === 'Result'
        && candidate.params.get('fromDate') === expectedFromDate);
    request.flush({
      items: [
        { id: 'assignment-2', type: 'Assignments', title: 'Fen çalışma', eventDate: '2026-09-11T10:00:00Z', status: 'Graded', score: 90, maxScore: 100 },
        { id: 'assignment-3', type: 'Assignments', title: 'Fen tekrar', eventDate: '2026-09-12T10:00:00Z', status: 'Graded', score: 80, maxScore: 100 }
      ],
      pageNumber: 1, pageSize: 100, totalCount: 2, totalPages: 1
    });
    await exportPromise;

    expect(createObjectURL).toHaveBeenCalledOnce();
    expect(anchorClick).toHaveBeenCalledOnce();
    expect(fixture.componentInstance.historyError()).toBeNull();
    expect(fixture.componentInstance.isExporting()).toBe(false);
  });

  it('does not download a partial CSV when a later report page fails', async () => {
    const fixture = createDetail();
    flushInitialReport();
    const createObjectURL = vi.fn(() => 'blob:coaching-history');
    vi.stubGlobal('URL', { createObjectURL, revokeObjectURL: vi.fn() });
    const anchorClick = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);

    const exportPromise = fixture.componentInstance.exportHistory();
    http.expectOne(request => request.url.endsWith('/history') && request.params.get('pageNumber') === '1')
      .flush({ items: [{ id: 'assignment-2', type: 'Assignments', title: 'Ödev', eventDate: '2026-09-11T10:00:00Z', status: 'Graded' }], pageNumber: 1, pageSize: 100, totalCount: 2, totalPages: 1 });
    await Promise.resolve();
    http.expectOne(request => request.url.endsWith('/history') && request.params.get('pageNumber') === '2')
      .flush({}, { status: 500, statusText: 'Server Error' });
    await exportPromise;

    expect(createObjectURL).not.toHaveBeenCalled();
    expect(anchorClick).not.toHaveBeenCalled();
    expect(fixture.componentInstance.historyError()).toContain('Tam rapor indirilemedi');
    expect(fixture.componentInstance.isExporting()).toBe(false);
  });

  it('prints the complete history into a safely rendered print document', async () => {
    const fixture = createDetail();
    flushInitialReport();
    const printDocument = window.document.implementation.createHTMLDocument('Student report');
    const printWindow = {
      document: printDocument,
      opener: null,
      focus: vi.fn(),
      print: vi.fn()
    } as unknown as Window;
    vi.spyOn(window, 'open').mockReturnValue(printWindow);

    const printPromise = fixture.componentInstance.printHistory();
    http.expectOne(request => request.url.endsWith('/history') && request.params.get('pageSize') === '100').flush({
      items: [{
        id: 'assignment-2', type: 'Assignments', title: '<img src=x onerror=alert(1)>',
        eventDate: '2026-09-11T10:00:00Z', status: 'Graded'
      }],
      pageNumber: 1, pageSize: 100, totalCount: 1, totalPages: 1
    });
    await printPromise;

    expect(printDocument.querySelector('img')).toBeNull();
    expect(printDocument.body.textContent).toContain('<img src=x onerror=alert(1)>');
    expect(printWindow.print).toHaveBeenCalledOnce();
  });

  it('emits a return action to the student roster', async () => {
    const fixture = createDetail();
    http.expectOne('/api/reports/student/student-1/progress').flush({
      studentId: 'student-1', totalAssignments: 0, submittedAssignments: 0, gradedAssignments: 0,
      totalExams: 0, totalGoals: 0, completedGoals: 0, averageGoalProgress: 0,
      totalSessions: 0, upcomingSessions: 0, attendedSessions: 0
    });
    http.expectOne('/api/reports/student/student-1/history?pageNumber=1&pageSize=10&type=Assignments').flush({
      items: [], pageNumber: 1, pageSize: 10, totalCount: 0, totalPages: 1
    });
    let backEmitted = 0;
    fixture.componentInstance.back.subscribe(() => backEmitted++);
    fixture.detectChanges();

    const backButton = fixture.nativeElement.querySelector('button[data-testid="back-to-roster"]') as HTMLButtonElement;
    backButton.click();

    await vi.waitFor(()=>expect(backEmitted).toBe(1));
  });
});

beforeEach(() => { TestBed.overrideProvider(ToasterService, {useValue:{confirm:vi.fn().mockResolvedValue(true),success:vi.fn(),error:vi.fn(),info:vi.fn(),warning:vi.fn()}}); });
