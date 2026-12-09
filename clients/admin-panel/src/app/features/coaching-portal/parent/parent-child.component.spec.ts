import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { ToasterService } from '../../../core/services/toaster.service';
import { CoachingManagementService } from '../../../core/services/coaching-management.service';
import { CoachingStudentExamOverviewService } from '../../../core/services/coaching-student-exam-overview.service';
import { CoachingScoreEstimateService } from '../../../core/services/coaching-score-estimate.service';
import { CoachingParentService } from './coaching-parent.service';
import { ParentChildComponent } from './parent-child.component';
import { ParentCoachingTabComponent } from './parent-coaching-tab.component';
import { ParentPaymentsComponent } from './parent-payments.component';
import { ParentSpeedReadingTabComponent } from './parent-speed-reading-tab.component';

const parentWeek = {
  weekStart: '2026-10-26', planned: 14, completed: 9,
  overdue: [{ title: 'Paragraf 40 soru', date: '2026-10-28', kind: 'Study' }],
  nextSession: { startsAt: '2026-11-03T15:00:00Z', title: 'Haftalık görüşme', teacherName: 'Mehmet Kaya' },
  examCountdown: { name: 'YKS 2027', date: '2027-06-19', daysLeft: 230 },
  attention: [{ kind: 'overdue', text: '2 görev gecikti' }]
};
const readingOverview = {
  studentId: 'child-1', lastActivityAt: '2026-10-31T18:00:00Z',
  program: { name: 'Hızlı okuma temel', level: 2, currentDay: 12, totalDays: 28, completedDays: 11, completedTasks: 33, totalTasks: 84, status: 'Active' },
  thisWeek: { minutes: 95, activeDays: 4, exercisesCompleted: 12 },
  weeks: ['2026-09-07', '2026-09-14', '2026-09-21', '2026-09-28', '2026-10-05', '2026-10-12', '2026-10-19', '2026-10-26']
    .map((weekStart, i) => ({ weekStart, minutes: 20 + i * 10, activeDays: 2 + (i % 4) })),
  reading: { latestWpm: 312, firstWpm: 210, latestComprehension: 80, trend: [
    { date: '2026-10-01', wpm: 210, comprehension: 70 }, { date: '2026-10-12', wpm: 260, comprehension: 75 }, { date: '2026-10-29', wpm: 312, comprehension: 80 }] },
  gamification: { level: 4, xp: 1240, streakDays: 5, badgesEarned: 3, recentBadges: [{ name: 'İlk hafta', earnedAt: '2026-10-08T10:00:00Z' }] },
  recentResults: [{ date: '2026-10-29', exerciseType: 'Reading', exerciseName: 'Anlama testi', score: 80, wpm: 312, comprehension: 80 }]
};

const learningOverview = {
  report: { topicsCompleted: 3, topicsStarted: 5, studyMinutes: 140, tests: 4, averagePercent: 72.5, correct: 29, wrong: 8, empty: 3,
    lessons: [{ lessonId: 'l-1', lessonName: 'Matematik', topicsCompleted: 3, topicsStarted: 5, tests: 4, averagePercent: 72.5, studyMinutes: 140 }],
    recentTests: [{ id: 't-1', submittedAt: '2026-12-08T17:00:00Z', percent: 80, correct: 8, wrong: 2, empty: 0 }] },
  assignments: [
    { id: 'a-1', title: 'Kesirler tekrar', className: '8-A', dueAt: '2026-12-01T20:00:00Z', status: 'Graded', submittedAt: '2026-11-30T10:00:00Z', late: false,
      percent: 90, needsGrading: false, items: 2, itemsDone: 2, isOpen: false },
    { id: 'a-2', title: 'Üslü sayılar', className: '8-A', dueAt: '2026-12-12T20:00:00Z', status: 'Assigned', submittedAt: null, late: false,
      percent: null, needsGrading: false, items: 3, itemsDone: 1, isOpen: true }]
};

function parentServiceMock(overrides: Record<string, unknown> = {}) {
  return {
    getLinks: vi.fn(() => of([])),
    getCoachingWeek: vi.fn(() => of(parentWeek)),
    getAdherence: vi.fn(() => of([{ weekStart: '2026-10-26', planned: 14, completed: 9, minutes: 320 }])),
    getPlanWeek: vi.fn(() => of({ weekStart: '2026-10-26', today: '2026-10-28', hasActivePlan: true, tasks: [
      { date: '2026-10-26', startMinute: 1020, minutes: 30, title: 'Üslü Sayılar', lesson: 'Matematik', questions: 10, completed: true, continuation: false }] })),
    getWeeklyReview: vi.fn(() => of(null)),
    getAssignments: vi.fn(() => of({ items: [], totalCount: 0 })),
    getSessions: vi.fn(() => of({ items: [], totalCount: 0 })),
    getFees: vi.fn(() => of({ balance: 0, overdueAmount: 0, agreements: [] })),
    getAccess: vi.fn(() => of({ hasAccess: true, enforcementEnabled: true, planName: 'Bireysel', status: 'Active', accessUntil: '2026-12-01T00:00:00Z',
      subscriptions: [{ id: 'sub-1', status: 'Active', endDate: '2026-12-01T00:00:00Z', plan: { name: 'Bireysel aylık' } }] })),
    getSpeedReadingOverview: vi.fn(() => of(readingOverview)),
    getSpeedReadingSubscription: vi.fn(() => of({ requireSubscription: true, hasAccess: false, accessUntil: null, known: true })),
    getLearningOverview: vi.fn(() => of(learningOverview)),
    ...overrides
  };
}

function parentProviders(service: object) {
  return [provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
    { provide: CoachingParentService, useValue: service },
    { provide: CoachingStudentExamOverviewService, useValue: { get: vi.fn(() => of({ trends: [], subjects: [], exams: [] })) } },
    { provide: CoachingScoreEstimateService, useValue: { estimate: vi.fn(() => of({ estimates: [], target: null, notice: null })) } },
    { provide: CoachingManagementService, useValue: {} },
    { provide: ToasterService, useValue: { confirm: vi.fn().mockResolvedValue(true), success: vi.fn(), error: vi.fn(), info: vi.fn(), warning: vi.fn() } }];
}

// V4 (01.11.2026): the child page shows a tab per product the child shares; one product → no tab strip.
describe('ParentChildComponent', () => {
  const both = [{ product: 'Coaching', studentHasAccess: true, visibleToParent: true }, { product: 'SpeedReading', studentHasAccess: true, visibleToParent: true }];
  const link = (products: unknown) => ({ id: 'link-1', studentUserId: 'child-1', studentName: 'Elif Yılmaz', status: 'Verified', relationship: 'Mother', products });

  function setup(service: object, query: Record<string, string> = {}, id = 'child-1') {
    TestBed.configureTestingModule({ imports: [ParentChildComponent], providers: [...parentProviders(service),
      { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ studentId: id }), queryParamMap: convertToParamMap(query) } } }] });
    const fixture = TestBed.createComponent(ParentChildComponent); fixture.detectChanges(); return fixture;
  }

  it('shows tabs for both products and opens Koçluk first', () => {
    const fixture = setup(parentServiceMock({ getLinks: vi.fn(() => of([link(both)])) }));
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('h1')?.textContent).toContain('Elif Yılmaz');
    const tabs = [...root.querySelectorAll('[role=tab]')].map(t => t.textContent?.trim());
    expect(tabs).toEqual(['Koçluk', 'Hızlı okuma']);
    expect(root.querySelector('app-parent-coaching-tab')).toBeTruthy();
    expect(root.querySelector('app-parent-speed-reading-tab')).toBeNull();
  });

  it('opens the tab named in the address and writes the choice back', async () => {
    const fixture = setup(parentServiceMock({ getLinks: vi.fn(() => of([link(both)])) }), { urun: 'hizli-okuma' });
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('app-parent-speed-reading-tab')).toBeTruthy();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    ([...root.querySelectorAll('[role=tab]')][0] as HTMLButtonElement).click();
    fixture.detectChanges(); await fixture.whenStable();
    expect(root.querySelector('app-parent-coaching-tab')).toBeTruthy();
    expect(navigate).toHaveBeenCalledWith([], expect.objectContaining({ queryParams: { urun: 'kocluk' }, replaceUrl: true }));
  });

  it('shows a single product without a tab strip', () => {
    const fixture = setup(parentServiceMock({ getLinks: vi.fn(() => of([link([
      { product: 'Coaching', studentHasAccess: false, visibleToParent: true }, { product: 'SpeedReading', studentHasAccess: true, visibleToParent: true }])])) }),
      { urun: 'kocluk' });
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('[role=tablist]')).toBeNull();
    expect(root.querySelector('app-parent-speed-reading-tab')).toBeTruthy();
    expect(root.querySelector('app-parent-coaching-tab')).toBeNull();
    expect(root.querySelector('edu-coaching-checkout')).toBeNull();
  });

  it('explains a child who shares nothing and shows no payment form', () => {
    const fixture = setup(parentServiceMock({ getLinks: vi.fn(() => of([link([
      { product: 'Coaching', studentHasAccess: true, visibleToParent: false }, { product: 'SpeedReading', studentHasAccess: true, visibleToParent: false }])])) }));
    const root = fixture.nativeElement as HTMLElement;
    expect(root.textContent).toContain('paylaşmayı kapattı');
    expect(root.querySelector('app-parent-coaching-tab')).toBeNull();
    expect(root.querySelector('edu-coaching-checkout')).toBeNull();
  });

  it('shows maxöğren as its own tab with open assignments first (ADR-004 L2.4)', () => {
    const three = [...both, { product: 'Learning', studentHasAccess: true, visibleToParent: true }];
    const fixture = setup(parentServiceMock({ getLinks: vi.fn(() => of([link(three)])) }), { urun: 'maxogren' });
    const root = fixture.nativeElement as HTMLElement;
    expect([...root.querySelectorAll('[role=tab]')].map(t => t.textContent?.trim())).toEqual(['Koçluk', 'Hızlı okuma', 'maxöğren']);
    const tab = root.querySelector('app-parent-learning-tab') as HTMLElement;
    expect(tab.textContent).toContain('3/5 konu');
    expect(tab.textContent).toContain('%73');
    const rows = [...tab.querySelectorAll('[data-testid="learning-assignments"] li')].map(li => li.textContent ?? '');
    expect(rows[0]).toContain('Üslü sayılar'); expect(rows[0]).toContain('Yapılacak');
    expect(rows[1]).toContain('Değerlendirildi'); expect(rows[1]).toContain('%90');
  });

  it('tells the parent when the child hid maxöğren', () => {
    const fixture = setup(parentServiceMock({ getLinks: vi.fn(() => of([link([{ product: 'Learning', studentHasAccess: true, visibleToParent: true }])])),
      getLearningOverview: vi.fn(() => throwError(() => ({ status: 403 }))) }));
    expect(fixture.nativeElement.textContent).toContain('maxöğren ilerlemesini şu an seninle paylaşmıyor');
  });

  it('does not show a child the parent is not linked to', () => {
    const fixture = setup(parentServiceMock({ getLinks: vi.fn(() => of([])) }), {}, 'child-9');
    expect(fixture.nativeElement.textContent).toContain('Bu öğrenciyle doğrulanmış bir veli bağlantın yok');
    expect(fixture.nativeElement.querySelector('app-parent-coaching-tab')).toBeNull();
  });

  it('prints the child page from the browser (O13)', () => {
    const fixture = setup(parentServiceMock({ getLinks: vi.fn(() => of([link(both)])) }));
    const print = vi.spyOn(window, 'print').mockImplementation(() => undefined);
    (fixture.nativeElement.querySelector('[data-testid="print-child"]') as HTMLButtonElement).click();
    expect(print).toHaveBeenCalled(); print.mockRestore();
  });
});

// V4: Koçluk tab — this week, attention, 8-week adherence, goal and exams in the parent's voice, paged lists, review notes.
describe('ParentCoachingTabComponent', () => {
  function setup(service: object, exams?: object) {
    TestBed.configureTestingModule({ imports: [ParentCoachingTabComponent], providers: [...parentProviders(service),
      ...(exams ? [{ provide: CoachingStudentExamOverviewService, useValue: { get: vi.fn(() => of(exams)) } }] : [])] });
    const fixture = TestBed.createComponent(ParentCoachingTabComponent);
    fixture.componentRef.setInput('studentId', 'child-1'); fixture.componentRef.setInput('childName', 'Elif Yılmaz');
    fixture.detectChanges(); return fixture;
  }
  const assignment = (n: number) => ({ id: `a-${n}`, title: `Ödev ${n}`, dueDate: '2026-11-04T15:00:00Z', status: 'Graded', score: 85, maxScore: 100,
    teacherFeedback: n === 1 ? 'Çok iyi, paragrafa devam.' : undefined, isOverdue: false });

  it('shows this week, what needs attention and the next session', () => {
    const fixture = setup(parentServiceMock());
    const week = fixture.nativeElement.querySelector('[data-testid="parent-week"]') as HTMLElement;
    expect(week.querySelector('cs-progress-ring')).toBeTruthy();
    expect(week.textContent).toContain('9'); expect(week.textContent).toContain('14');
    expect(week.textContent).toContain('Paragraf 40 soru');
    expect(week.textContent).toContain('Haftalık görüşme'); expect(week.textContent).toContain('Mehmet Kaya');
    expect(week.textContent).toContain('YKS 2027'); expect(week.textContent).toContain('230 gün');
    expect(fixture.nativeElement.querySelector('[data-testid="parent-attention"]')?.textContent).toContain('2 görev gecikti');
    expect(week.querySelector('[data-testid="exam-estimated"]')).toBeNull();
  });

  // G2 review (M3): a year without an exam date yet counts down to an estimated day, said as such.
  it('marks an estimated exam countdown', () => {
    const fixture = setup(parentServiceMock({ getCoachingWeek: vi.fn(() => of({ ...parentWeek,
      examCountdown: { name: 'YKS', date: '2028-06-17', daysLeft: 590, source: 'Estimated', estimated: true } })) }));
    const week = fixture.nativeElement.querySelector('[data-testid="parent-week"]') as HTMLElement;
    expect(week.textContent).toContain('yaklaşık 590 gün');
    expect(week.querySelector('[data-testid="exam-estimated"]')!.textContent).toContain('tahmini tarih');
  });

  it('draws the last weeks of plan adherence as labelled bars', () => {
    const weeks = ['2026-09-07', '2026-09-14', '2026-09-21', '2026-09-28', '2026-10-05', '2026-10-12', '2026-10-19', '2026-10-26'];
    const fixture = setup(parentServiceMock({ getAdherence: vi.fn(() => of(weeks.map((weekStart, i) => ({ weekStart, planned: 10, completed: i, minutes: 60 })))) }));
    const section = fixture.nativeElement.querySelector('[data-testid="adherence"]') as HTMLElement;
    expect(section.querySelectorAll('li').length).toBe(8);
    expect(section.textContent).toContain('7/10');
  });

  it('talks about the child, not to the child, in the goal and exam views', () => {
    const fixture = setup(parentServiceMock(), { trends: [{ examCode: 'TYT', examName: 'TYT', maxNet: 120, points: [
      { examId: 'e1', examDate: '2026-10-01T06:00:00Z', net: 60, source: 'Student' }, { examId: 'e2', examDate: '2026-10-20T06:00:00Z', net: 70, source: 'Teacher' }] }],
      subjects: [{ examCode: 'TYT', sectionCode: 'MAT', name: 'Matematik', averageNet: 20, questionCount: 40, successRatio: .5, examsUsed: 2, weakest: true }],
      exams: [{ examId: 'e1', resultId: 'r1', source: 'Student', title: 'TYT 1', examDate: '2026-10-01T06:00:00Z', examType: 'Mock', examCode: 'TYT', examName: 'TYT',
        net: 60, score: 0, maxScore: 0, sections: [], rank: null, participants: null, topPercent: null }] });
    const text = fixture.nativeElement.textContent as string;
    expect(text).not.toContain('Hedefin'); expect(text).not.toContain('Derslerin'); expect(text).not.toContain('Net gidişatın');
    expect(text).not.toMatch(/(^|\s)Ben(\s|$)/); expect(text).not.toContain('zorlandığın');
    expect(text).toContain("Elif'in");
    expect(text).not.toContain('kayıtlı sonuç');
  });

  it('lists assignments with grade and feedback and loads more on request', () => {
    const service = parentServiceMock({ getAssignments: vi.fn((_: string, page = 1) => of(page === 1
      ? { items: Array.from({ length: 10 }, (_, i) => assignment(i + 1)), totalCount: 12 }
      : { items: [assignment(11), assignment(12)], totalCount: 12 })) });
    const fixture = setup(service);
    const section = fixture.nativeElement.querySelector('[data-testid="parent-assignments"]') as HTMLElement;
    expect(section.textContent).toContain('85/100'); expect(section.textContent).toContain('Çok iyi, paragrafa devam.');
    const more = section.querySelector('[data-testid="more-assignments"]') as HTMLButtonElement;
    expect(more.textContent).toContain('Daha fazla');
    more.click(); fixture.detectChanges();
    expect(service.getAssignments).toHaveBeenLastCalledWith('child-1', 2);
    expect(section.textContent).toContain('Ödev 12');
    expect(section.querySelector('[data-testid="more-assignments"]')).toBeNull();
  });

  it('shows session attendance for the child', () => {
    const fixture = setup(parentServiceMock({ getSessions: vi.fn(() => of({ items: [{ id: 's-1', subject: 'Haftalık görüşme', startTime: '2026-10-28T15:00:00Z', status: 'Completed', type: 'OneOnOne',
      studentReflections: [{ studentId: 'child-1', note: null, attendanceStatus: 'Present' }] }], totalCount: 1 })) }));
    const section = fixture.nativeElement.querySelector('[data-testid="parent-sessions"]') as HTMLElement;
    expect(section.textContent).toContain('Haftalık görüşme'); expect(section.textContent).toContain('Katıldı');
    expect(section.querySelector('[data-testid="more-sessions"]')).toBeNull();
  });

  it('shows the teacher weekly review read-only', () => {
    const fixture = setup(parentServiceMock({ getWeeklyReview: vi.fn(() => of({ weekStart: '2026-10-26', reviews: [{ note: 'Matematikte düzenli, fizikte tekrar gerekli.', reviewedAt: '2026-10-31T10:00:00Z' }],
      decisions: [{ title: 'Elektrik konusunu tekrar et', note: '', dueOn: '2026-11-05', status: 'Open', isOverdue: false }] })) }));
    const section = fixture.nativeElement.querySelector('[data-testid="parent-review"]') as HTMLElement;
    expect(section.textContent).toContain('Matematikte düzenli'); expect(section.textContent).toContain('Elektrik konusunu tekrar et');
    expect(section.querySelector('textarea, input')).toBeNull();
  });

  // Live test 16.11.2026 (#49): the plan of the week is read, day by day, with nothing to press but the week arrows.
  it('shows the plan of the week read-only', () => {
    const service = parentServiceMock();
    const fixture = setup(service);
    const plan: HTMLElement = fixture.nativeElement.querySelector('[data-testid="parent-plan"]');
    expect(plan.textContent).toContain('Üslü Sayılar');
    expect(plan.textContent).toContain('17:00–17:30, 30 dk');
    expect(plan.textContent).toContain('Tamamlandı');
    expect(plan.querySelectorAll('.days > li').length).toBe(7);
    expect([...plan.querySelectorAll('button')].map(button => button.getAttribute('aria-label'))).toEqual(['Önceki hafta', 'Sonraki hafta']);
    (plan.querySelector('button[aria-label="Sonraki hafta"]') as HTMLButtonElement).click();
    expect(service.getPlanWeek).toHaveBeenLastCalledWith('child-1', '2026-11-02');
  });

  it('keeps the other sections when one read fails', () => {
    const fixture = setup(parentServiceMock({ getCoachingWeek: vi.fn(() => throwError(() => ({ status: 500 }))) }));
    expect(fixture.nativeElement.textContent).toContain('Bu haftanın özeti şu an yüklenemedi');
    expect(fixture.nativeElement.querySelector('[data-testid="adherence"]')).toBeTruthy();
  });
});

// The child's subscription is shown to the parent; it is bought in the student's own account (decision 15.11.2026).
describe('ParentPaymentsComponent', () => {
  function setup(service: object) {
    TestBed.configureTestingModule({ imports: [ParentPaymentsComponent], providers: parentProviders(service) });
    const fixture = TestBed.createComponent(ParentPaymentsComponent);
    fixture.componentRef.setInput('studentId', 'child-1'); fixture.componentRef.setInput('childName', 'Elif Yılmaz');
    fixture.detectChanges(); return fixture;
  }
  const access = (hasAccess: boolean, enforcementEnabled: boolean, accessUntil: string | null = null, planName: string | null = null) =>
    vi.fn(() => of({ hasAccess, enforcementEnabled, planName, status: hasAccess && enforcementEnabled ? 'Active' : null, accessUntil, subscriptions: [] }));

  it('shows a running subscription with its end date and no form', () => {
    const fixture = setup(parentServiceMock({ getAccess: access(true, true, '2026-12-15T09:00:00Z') }));
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Etkin'); expect(text).toContain('tarihine kadar');
    expect(fixture.nativeElement.querySelector('form')).toBeNull();
    expect(fixture.nativeElement.querySelector('edu-coaching-checkout')).toBeNull();
  });

  it('says where the subscription is bought when the child has none, without offering to pay here', () => {
    const fixture = setup(parentServiceMock({ getAccess: access(false, true) }));
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Elif'); expect(text).toContain('etkin bir Koçluk aboneliği yok');
    expect(text).toContain('kendi hesabından'); expect(text).toContain('ödeme kodunu');
    expect(fixture.nativeElement.querySelector('form')).toBeNull();
  });

  it('never shows internal wording when no subscription is needed', () => {
    const fixture = setup(parentServiceMock({ getAccess: access(true, false) }));
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('bir ödeme yapılması gerekmiyor');
    expect(text).not.toContain('zorunluluğu'); expect(text).not.toContain('etkin değil');
  });

  it('shows fees with the overdue amount', () => {
    const fixture = setup(parentServiceMock({ getFees: vi.fn(() => of({ balance: 6000, overdueAmount: 1500, agreements: [{ id: 'f1', title: 'YKS paketi', totalAmount: 18000 }] })) }));
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('YKS paketi'); expect(text).toContain('1.500');
  });

  it('says so when the subscription cannot be read', () => {
    const fixture = setup(parentServiceMock({ getAccess: vi.fn(() => throwError(() => new Error('x'))) }));
    expect(fixture.nativeElement.textContent).toContain('Abonelik bilgisi yüklenemedi.');
  });
});

// Live test 19.11.2026 (A15): the Hızlı okuma tab shows the child's subscription, as the Koçluk tab does.
describe('ParentSpeedReadingTabComponent subscription', () => {
  function setup(subscription: object) {
    TestBed.configureTestingModule({ imports: [ParentSpeedReadingTabComponent], providers: parentProviders(parentServiceMock({
      getSpeedReadingSubscription: vi.fn(() => of(subscription)) })) });
    const fixture = TestBed.createComponent(ParentSpeedReadingTabComponent);
    fixture.componentRef.setInput('studentId', 'child-1'); fixture.componentRef.setInput('childName', 'Elif Yılmaz');
    fixture.detectChanges(); return fixture;
  }

  it('shows a running subscription with its end date', () => {
    const fixture = setup({ requireSubscription: true, hasAccess: true, accessUntil: '2027-11-19T00:00:00Z', known: true });
    const section = fixture.nativeElement.querySelector('[data-testid=parent-reading-subscription]') as HTMLElement;
    expect(section.textContent).toContain('Hızlı Okuma aboneliği');
    expect(section.textContent).toContain('Etkin'); expect(section.textContent).toContain('tarihine kadar');
    expect(section.querySelector('form')).toBeNull();
  });

  it('says where it is bought when the child has none', () => {
    const fixture = setup({ requireSubscription: true, hasAccess: false, accessUntil: null, known: true });
    const text = fixture.nativeElement.querySelector('[data-testid=parent-reading-subscription]').textContent as string;
    expect(text).toContain('etkin bir Hızlı Okuma aboneliği yok'); expect(text).toContain('ödeme kodunu');
  });

  it('says no payment is needed when the product asks for none', () => {
    const fixture = setup({ requireSubscription: false, hasAccess: true, accessUntil: null, known: true });
    expect(fixture.nativeElement.querySelector('[data-testid=parent-reading-subscription]').textContent).toContain('bir ödeme yapılması gerekmiyor');
  });
});
