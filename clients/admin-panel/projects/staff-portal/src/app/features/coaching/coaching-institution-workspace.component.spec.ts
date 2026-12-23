import { StaffSectionMenuComponent } from '../../navigation/staff-section-menu.component';
import { ToasterService } from '../../../../../../src/app/core/services/toaster.service';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { CoachingInstitutionAnalyticsComponent } from './coaching-institution-analytics.component';
import { HttpErrorResponse, provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { of, Subject, throwError } from 'rxjs';
import { vi } from 'vitest';
import { CoachingInstitutionService, CoachingInstitutionStudent, CoachingInstitutionTeacher } from './coaching-institution.service';
import { CoachingInstitutionSelection } from './coaching-institution-selection';
import { CoachingInstitutionWorkspaceComponent } from './coaching-institution-workspace.component';

/** The sections are links in the side menu (user decision 23.12.2026). */
function sectionLink(testId: string): HTMLAnchorElement | null {
  const menu = TestBed.createComponent(StaffSectionMenuComponent); menu.detectChanges();
  return menu.nativeElement.querySelector(`a[data-testid="${testId}"]`);
}

describe('CoachingInstitutionWorkspaceComponent', () => {
  it('Roadmap O13: shows workload, prints and starts over after a branch switch or bulk upload', async () => {
    const service = institutionService({ students: [student('student-1')] }); const fixture = await createFixture(service); fixture.detectChanges();
    const component = fixture.componentInstance; const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('staff-coaching-institution-workload')).toBeTruthy();
    expect(element.querySelector('staff-coaching-institution-branches')).toBeTruthy();
    const print = vi.spyOn(window, 'print').mockImplementation(() => undefined);
    (element.querySelector('[data-testid="print-overview"]') as HTMLButtonElement).click(); expect(print).toHaveBeenCalled();

    await component.selectSection('students'); fixture.detectChanges();
    (element.querySelector('[data-testid="toggle-bulk-import"]') as HTMLButtonElement).click(); fixture.detectChanges();
    expect(element.querySelector('staff-coaching-institution-bulk-import')).toBeTruthy();
    component.bulkApplied();
    await vi.waitFor(() => expect(service.getStudentRoster).toHaveBeenCalledTimes(2));
    expect(component.invitationRefreshKey()).toBe(1);

    await component.switchBranch();
    expect(service.getReadScope).toHaveBeenCalledTimes(2);
    expect(component.activeSection()).toBe('overview'); expect(component.students()).toEqual([]);
    expect(component.institutionId()).toBe('institution-1'); expect(component.bulkImportVisible()).toBe(false);
  });

  it('switches to the branch of a parent\'s message before opening it', async () => {
    const branch = { institutionId: '22222222-2222-4222-8222-222222222222', name: 'Kadıköy', isCurrent: false };
    const service = Object.assign(institutionService(), { getMessageBranch: vi.fn(() => of(branch)) });
    const fixture = await createFixture(service); fixture.detectChanges(); const component = fixture.componentInstance;
    const selection = TestBed.inject(CoachingInstitutionSelection);
    try {
      component.announcementsPanel = { canLeavePage: async () => false };
      expect(await component.openMessageFromNotification('c1')).toBe(false); expect(selection.current()).toBeNull();

      component.announcementsPanel = undefined;
      expect(await component.openMessageFromNotification('c1')).toBe(true);
      expect(selection.current()).toBe(branch.institutionId); expect(service.getReadScope).toHaveBeenCalledTimes(2);
      expect(component.activeSection()).toBe('parent-messages'); expect(component.parentConversationId()).toBe('c1');

      branch.isCurrent = true;
      expect(await component.openMessageFromNotification('c2')).toBe(true);
      expect(service.getReadScope).toHaveBeenCalledTimes(2); expect(component.parentConversationId()).toBe('c2');
    } finally { selection.choose(null); }
  });

  it('retains the student report and section while a financial operation is pending', async () => {
    const fixture = await createFixture(institutionService()); fixture.detectChanges();
    const component = fixture.componentInstance; const selected = student('student-1'); (await component.openStudentReport(selected));
    component.studentReportPanel = { canLeavePage: async () => false }; (await component.closeStudentReport()); (await component.selectSection('finance'));
    expect(component.selectedStudent()).toEqual(selected); expect(component.activeSection()).toBe('overview');
    component.studentReportPanel = undefined; component.financePanel = { canLeavePage: async () => false };
    expect((await component.canLeavePage())).toBe(false);
  });
  it('opens institution subscription management and delegates its pending navigation guard', async () => {
    const service = institutionService(); const fixture = await createFixture(service); fixture.detectChanges();
    const tab = sectionLink('institution-subscription-tab');
    expect(tab).toBeTruthy(); await fixture.componentInstance.selectSection('subscription'); fixture.detectChanges();
    expect(service.getSubscription).toHaveBeenCalled();
    fixture.componentInstance.subscriptionPanel = { canLeavePage: () => false };
    (await fixture.componentInstance.selectSection('students'));
    expect(fixture.componentInstance.activeSection()).toBe('subscription');
    expect((await fixture.componentInstance.canLeavePage())).toBe(false);
  });
  it('reassigns a roster student while preserving a valid grade and refreshes the roster', async () => {
    const service = institutionService({ students: [student('student-1')], teachers: [teacher('teacher-1'), teacher('teacher-2')] });
    const fixture = await createFixture(service); fixture.detectChanges();
    const component = fixture.componentInstance; (await component.selectSection('students')); fixture.detectChanges();
    const edit = fixture.nativeElement.querySelector('[data-testid="edit-student-student-1"]') as HTMLButtonElement;
    expect(edit).toBeTruthy(); await component.startStudentEdit(student('student-1'));
    expect(component.editStudentStage).toBe('middle');
    component.editStudentStage = 'high'; component.editStudentGrade = 9; component.editStudentTeacherId = 'teacher-2'; component.saveStudentEdit();
    expect(service.updateStudent).toHaveBeenCalledWith('student-1', { educationStatus: 'Student', gradeLevel: 9 }, 'teacher-2');
    await vi.waitFor(()=>expect(service.getStudentRoster).toHaveBeenCalledTimes(2));
    expect(component.editingStudentId()).toBeNull();
  });

  // E3 #14 (06.11.2026): the institution sets the education status too; a non-student status clears the grade and the school.
  it('sets a non-student education status after telling the admin what is cleared', async () => {
    const service = institutionService({ students: [student('student-1')], teachers: [teacher('teacher-1')] });
    const fixture = await createFixture(service); fixture.detectChanges();
    const component = fixture.componentInstance; (await component.selectSection('students')); (await component.startStudentEdit(student('student-1')));
    fixture.detectChanges(); await fixture.whenStable();
    const stage = fixture.nativeElement.querySelector('select[name="memberStage"]') as HTMLSelectElement;
    expect(Array.from(stage.options).map(x => x.textContent!.trim())).toEqual(['Ortaokul öğrencisi', 'Lise öğrencisi', 'Lise mezunu', 'Üniversite öğrencisi', 'Üniversite mezunu']);
    stage.value = 'UniversityGraduate'; stage.dispatchEvent(new Event('change')); fixture.detectChanges(); await fixture.whenStable();
    expect(component.editStudentStage).toBe('UniversityGraduate');
    expect(fixture.nativeElement.querySelector('[name="memberGrade"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('[data-testid="member-clears-school"]')!.textContent).toContain('sınıf, okul ve şube bilgisi silinir');
    const toaster = TestBed.inject(ToasterService) as unknown as { confirm: ReturnType<typeof vi.fn> };
    toaster.confirm.mockResolvedValueOnce(false);
    await component.saveStudentEdit(); expect(service.updateStudent).not.toHaveBeenCalled();
    toaster.confirm.mockResolvedValueOnce(true);
    await component.saveStudentEdit();
    expect(service.updateStudent).toHaveBeenCalledWith('student-1', { educationStatus: 'UniversityGraduate', gradeLevel: null }, null);
  });

  it('warns before a lise student moved to ortaokul loses the stored school and branch', async () => {
    const service = institutionService({ students: [{ ...student('student-1'), gradeLevel: 10, educationStatus: 'Student' }] });
    const fixture = await createFixture(service); fixture.detectChanges();
    const component = fixture.componentInstance; (await component.selectSection('students'));
    (await component.startStudentEdit({ ...student('student-1'), gradeLevel: 10, educationStatus: 'Student' }));
    fixture.detectChanges(); await fixture.whenStable();
    const stage = fixture.nativeElement.querySelector('select[name="memberStage"]') as HTMLSelectElement;
    stage.value = 'middle'; stage.dispatchEvent(new Event('change')); fixture.detectChanges(); await fixture.whenStable();
    expect(fixture.nativeElement.querySelector('[data-testid="member-clears-school"]')!.textContent).toContain('okul ve şube bilgisi silinir');
    component.editStudentGrade = 7;
    const toaster = TestBed.inject(ToasterService) as unknown as { confirm: ReturnType<typeof vi.fn> };
    toaster.confirm.mockResolvedValueOnce(false);
    await component.saveStudentEdit(); expect(service.updateStudent).not.toHaveBeenCalled();
    toaster.confirm.mockResolvedValueOnce(true);
    await component.saveStudentEdit();
    expect(service.updateStudent).toHaveBeenCalledWith('student-1', { educationStatus: 'Student', gradeLevel: 7 }, null);
  });

  it('labels each student with the education status in the roster', async () => {
    const service = institutionService({ students: [{ ...student('student-1'), gradeLevel: null, educationStatus: 'HighSchoolGraduate' }, student('student-2')] });
    const fixture = await createFixture(service); fixture.detectChanges();
    (await fixture.componentInstance.selectSection('students')); fixture.detectChanges();
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Lise mezunu'); expect(text).toContain('8. sınıf');
  });

  it('rejects invalid grade and blocks navigation and duplicate membership saves while pending', async () => {
    const service = institutionService({ students: [student('student-1')] });
    const fixture = await createFixture(service); fixture.detectChanges();
    const component = fixture.componentInstance; (await component.selectSection('students')); (await component.startStudentEdit(student('student-1')));
    component.editStudentGrade = 13; component.saveStudentEdit(); expect(service.updateStudent).not.toHaveBeenCalled();
    component.editStudentGrade = 4; component.saveStudentEdit(); expect(service.updateStudent).not.toHaveBeenCalled();
    component.editStudentGrade = 8;
    const pending = new Subject<undefined>(); service.updateStudent.mockReturnValueOnce(pending);
    component.saveStudentEdit(); component.saveStudentEdit(); (await component.selectSection('teachers'));
    (await component.searchStudents('Ece')); (await component.setTeacherFilter('teacher-2')); (await component.setGradeFilter('9')); (await component.loadStudents());
    expect(service.getStudentRoster).toHaveBeenCalledTimes(1);
    expect(component.studentSearchTerm()).toBe(''); expect(component.studentTeacherFilter()).toBe(''); expect(component.studentGradeFilter()).toBeNull();
    component.teacherPageNumber.set(2); (await component.searchTeachers('Yeni'));
    expect(component.teacherSearchTerm()).toBe(''); expect(component.teacherPageNumber()).toBe(2);
    expect(service.updateStudent).toHaveBeenCalledTimes(1); expect(component.activeSection()).toBe('students'); expect((await component.canLeavePage())).toBe(false);
    pending.complete(); expect(component.isMembershipSaving()).toBe(false);
  });

  it('confirms member removal and keeps authorization failures visible without clearing the roster', async () => {
    const service = institutionService({ students: [student('student-1')], teachers: [teacher('teacher-1')] });
    const fixture = await createFixture(service); fixture.detectChanges(); const component = fixture.componentInstance; (await component.selectSection('students'));
    const confirm = vi.spyOn(TestBed.inject(ToasterService), 'confirm').mockResolvedValue(false);
    (await component.removeStudent(student('student-1'))); expect(service.removeStudent).not.toHaveBeenCalled();
    confirm.mockResolvedValue(true); service.removeStudent.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 403 })));
    (await component.removeStudent(student('student-1'))); expect(component.students().length).toBe(1); expect(component.membershipError()).toBeTruthy();
    (await component.selectSection('teachers')); (await component.removeTeacher(teacher('teacher-1')));
    expect(service.removeTeacher).toHaveBeenCalledWith('teacher-1'); await vi.waitFor(()=>expect(service.getTeacherRoster).toHaveBeenCalledTimes(4));
  });

  it('lists every teacher of a student and ends one link without touching the others', async () => {
    const both = { ...student('student-1'), teachers: [{ userId: 'teacher-1', name: 'Ayşe Demir' }, { userId: 'teacher-2', name: 'Can Kaya' }], progressShared: false };
    const service = institutionService({ students: [both], teachers: [teacher('teacher-1'), teacher('teacher-2')] });
    const fixture = await createFixture(service); fixture.detectChanges(); const component = fixture.componentInstance;
    (await component.selectSection('students')); fixture.detectChanges();
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Ayşe Demir'); expect(text).toContain('Can Kaya'); expect(text).toContain('Gelişimini paylaşmıyor');
    vi.spyOn(TestBed.inject(ToasterService), 'confirm').mockResolvedValue(true);
    await component.removeStudentTeacher(both, both.teachers[0]);
    expect(service.removeStudentTeacher).toHaveBeenCalledWith('student-1', 'teacher-1');
    await vi.waitFor(() => expect(service.getStudentRoster).toHaveBeenCalledTimes(2));
  });

  it('hands a removed teacher over to the chosen replacement', async () => {
    const service = institutionService({ teachers: [teacher('teacher-1'), teacher('teacher-2')] });
    const fixture = await createFixture(service); fixture.detectChanges(); const component = fixture.componentInstance;
    (await component.selectSection('teachers')); fixture.detectChanges();
    component.handoverTeacherIds['teacher-1'] = 'teacher-2';
    vi.spyOn(TestBed.inject(ToasterService), 'confirm').mockResolvedValue(true); (await component.removeTeacher(teacher('teacher-1')));
    expect(service.removeTeacher).toHaveBeenCalledWith('teacher-1', 'teacher-2');
  });

  // Decision 31.10.2026 (a): handed-in work waiting for a grade needs a successor before the teacher can leave.
  it('asks for a successor when the leaving teacher has ungraded submissions', async () => {
    const service = institutionService({ teachers: [teacher('teacher-1'), teacher('teacher-2')] });
    service.getTeacherRemovalPreview.mockReturnValue(of({ ungradedSubmissionCount: 2 }));
    const fixture = await createFixture(service); fixture.detectChanges(); const component = fixture.componentInstance;
    (await component.selectSection('teachers')); fixture.detectChanges();
    const confirm = vi.spyOn(TestBed.inject(ToasterService), 'confirm').mockResolvedValue(true);
    (await component.removeTeacher(teacher('teacher-1'))); fixture.detectChanges();
    expect(service.getTeacherRemovalPreview).toHaveBeenCalledWith('teacher-1');
    expect(service.removeTeacher).not.toHaveBeenCalled(); expect(confirm).not.toHaveBeenCalled();
    expect(component.membershipError()).toBe('2 teslim edilmiş iş notlanmayı bekliyor; devralacak öğretmen seçin.');
    expect(fixture.nativeElement.textContent).toContain('2 teslim edilmiş iş notlanmayı bekliyor');
    component.handoverTeacherIds['teacher-1'] = 'teacher-2';
    (await component.removeTeacher(teacher('teacher-1')));
    expect(service.removeTeacher).toHaveBeenCalledWith('teacher-1', 'teacher-2');
  });
  it('shows the server reason when a teacher removal is refused', async () => {
    const service = institutionService({ teachers: [teacher('teacher-1')] });
    service.removeTeacher.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 409,
      error: { code: 'Profiles.SuccessorRequired', message: '1 teslim edilmiş iş notlanmayı bekliyor; devralacak öğretmen seçin.' } })));
    const fixture = await createFixture(service); fixture.detectChanges(); const component = fixture.componentInstance;
    (await component.selectSection('teachers'));
    vi.spyOn(TestBed.inject(ToasterService), 'confirm').mockResolvedValue(true); (await component.removeTeacher(teacher('teacher-1')));
    await vi.waitFor(() => expect(component.membershipError()).toBe('1 teslim edilmiş iş notlanmayı bekliyor; devralacak öğretmen seçin.'));
    expect(component.teachers().length).toBe(1);
  });
  it('drops removed teachers from fresh assignment filter options', async () => {
    const service = institutionService({ teachers: [teacher('teacher-1')] });
    const fixture = await createFixture(service); fixture.detectChanges(); const component = fixture.componentInstance;
    (await component.selectSection('students')); (await component.selectSection('teachers'));
    service.getTeacherRoster.mockReturnValue(of({ teachers: [], totalCount: 0 }));
    vi.spyOn(TestBed.inject(ToasterService), 'confirm').mockResolvedValue(true); (await component.removeTeacher(teacher('teacher-1')));
    expect(component.teacherFilterOptions()).toEqual([]);
  });
  it('evicts a successfully removed teacher even when subsequent roster refresh fails', async () => {
    const service = institutionService({ teachers: [teacher('teacher-1')] });
    const fixture = await createFixture(service); fixture.detectChanges(); const component = fixture.componentInstance;
    (await component.selectSection('students')); (await component.selectSection('teachers'));
    service.getTeacherRoster.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 503 })));
    vi.spyOn(TestBed.inject(ToasterService), 'confirm').mockResolvedValue(true); (await component.removeTeacher(teacher('teacher-1')));
    expect(component.teacherFilterOptions()).toEqual([]); expect(component.teachers()).toEqual([]);
    await vi.waitFor(()=>expect(service.getTeacherRoster).toHaveBeenCalledTimes(4));
  });
  it('opens scoped analysis only after selecting the institution analytics tab', async () => {
    const fixture = await createFixture(); fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    http.expectNone(request => request.url.includes('/reports/institution/'));
    const tab = sectionLink('institution-analytics-tab');
    expect(tab).toBeTruthy(); await fixture.componentInstance.selectSection('analytics'); fixture.detectChanges();
    const comparison = http.expectOne(request => request.url === '/api/reports/institution/institution-1/comparison');
    const warnings = http.expectOne(request => request.url === '/api/reports/institution/institution-1/early-warnings');
    comparison.flush({ studentCount: 1, assignedAssignmentCount: 0, submittedAssignmentCount: 0, goalCount: 0, completedGoalCount: 0 });
    warnings.flush({ items: [], totalCount: 0, pageNumber: 1, totalPages: 0 }); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Kurum analizi ve erken uyarılar');
    expect(fixture.nativeElement.querySelector('#institution-teachers-title')).toBeNull();
    const analytics = fixture.debugElement.query(By.directive(CoachingInstitutionAnalyticsComponent)).componentInstance;
    analytics.fromDate = '2026-10-01'; analytics.gradeLevel = 8;
    analytics.warnings.set({ items: [], totalCount: 30, pageNumber: 2, totalPages: 2 });
    (await fixture.componentInstance.openStudentReport(student('student-1'))); fixture.detectChanges();
    (await fixture.componentInstance.closeStudentReport()); fixture.detectChanges();
    const returned = fixture.debugElement.query(By.directive(CoachingInstitutionAnalyticsComponent)).componentInstance;
    expect(returned).toBe(analytics); expect(returned.fromDate).toBe('2026-10-01'); expect(returned.gradeLevel).toBe(8);
    expect(returned.warnings()?.pageNumber).toBe(2);
  });
  it('uses the authenticated institution scope and loads an operational overview', async () => {
    const service = institutionService();
    const fixture = await createFixture(service);
    fixture.detectChanges();

    expect(service.getReadScope).toHaveBeenCalledOnce();
    expect(service.getOverview).toHaveBeenCalledWith(10);
    expect(fixture.nativeElement.textContent).toContain('Kurumunuzun Koçluk özeti');
    expect(fixture.nativeElement.textContent).toContain('12');
  });

  it('loads institution-scoped student data only after selecting the student roster', async () => {
    const students = [student('student-1')];
    const service = institutionService({ students });
    const fixture = await createFixture(service);
    fixture.detectChanges();
    expect(service.getStudentRoster).not.toHaveBeenCalled();

    await fixture.componentInstance.selectSection('students');
    fixture.detectChanges();

    expect(service.getStudentRoster).toHaveBeenCalledWith('institution-1', 1, '', undefined, null);
    expect(fixture.nativeElement.textContent).toContain('Ada Yılmaz');
    expect(fixture.nativeElement.textContent).toContain('Ayşe Demir');
  });

  it('opens a student report from the institution roster without changing the server authority scope', async () => {
    const service = institutionService({ students: [student('student-1')] });
    const fixture = await createFixture(service);
    fixture.detectChanges();
    (await fixture.componentInstance.selectSection('students'));
    fixture.detectChanges();

    await fixture.componentInstance.openStudentReport(student('student-1'));
    fixture.detectChanges();
    await fixture.whenStable();

    expect(fixture.componentInstance.selectedStudent()?.userId).toBe('student-1');
    expect(service.getStudentDetail).toHaveBeenCalledWith('student-1');
  });

  it('opens a teacher report and preserves its context when drilling into a student report', async () => {
    const service = institutionService({ teachers: [teacher('teacher-1')], students: [student('student-1')] });
    const fixture = await createFixture(service);
    fixture.detectChanges();
    (await fixture.componentInstance.selectSection('teachers'));
    fixture.detectChanges();

    await fixture.componentInstance.openTeacherReport(teacher('teacher-1'));
    fixture.detectChanges();
    await fixture.whenStable();
    expect(fixture.componentInstance.selectedTeacher()?.userId).toBe('teacher-1');
    expect(service.getTeacherOverview).toHaveBeenCalledWith('teacher-1');

    (await fixture.componentInstance.openStudentReport(student('student-1')));
    (await fixture.componentInstance.closeStudentReport());
    expect(fixture.componentInstance.selectedStudent()).toBeNull();
    expect(fixture.componentInstance.selectedTeacher()?.userId).toBe('teacher-1');
  });

  it('applies search, teacher, and grade filters on the server and supports paging', async () => {
    const service = institutionService();
    service.getStudentRoster.mockReturnValueOnce(of(studentPage([student('student-1')], 1, 2)))
      .mockReturnValueOnce(of(studentPage([student('student-1')], 1, 2)))
      .mockReturnValueOnce(of(studentPage([student('student-1')], 1, 2)))
      .mockReturnValueOnce(of(studentPage([student('student-1')], 1, 2)))
      .mockReturnValueOnce(of(studentPage([student('student-2')], 2, 2)));
    const fixture = await createFixture(service);
    fixture.detectChanges();
    const component = fixture.componentInstance;
    (await component.selectSection('students'));
    (await component.searchStudents('  Ada  '));
    (await component.setTeacherFilter('teacher-1'));
    (await component.setGradeFilter('8'));

    expect(service.getStudentRoster).toHaveBeenLastCalledWith('institution-1', 1, 'Ada', 'teacher-1', 8);
    (await component.loadMoreStudents());
    expect(service.getStudentRoster).toHaveBeenLastCalledWith('institution-1', 2, 'Ada', 'teacher-1', 8);
    expect(component.students().map(item => item.userId)).toEqual(['student-1', 'student-2']);
  });

  it('searches and pages teachers within the active institution', async () => {
    const service = institutionService({ teachers: [teacher('teacher-1')] });
    const fixture = await createFixture(service);
    fixture.detectChanges();
    (await fixture.componentInstance.selectSection('teachers'));
    (await fixture.componentInstance.searchTeachers('Zeynep'));
    fixture.detectChanges();

    expect(service.getTeacherRoster).toHaveBeenLastCalledWith('institution-1', 1, 'Zeynep');
    expect(fixture.nativeElement.textContent).toContain('Zeynep Koç');
  });

  it('shows matching invitation controls on the institution teacher and student rosters', async () => {
    const service = institutionService();
    const fixture = await createFixture(service);
    fixture.detectChanges();

    await fixture.componentInstance.selectSection('teachers');
    fixture.detectChanges();
    const teacherEmail = fixture.nativeElement.querySelector('[data-testid="institution-teacher-invite-email"]') as HTMLInputElement;
    expect(teacherEmail).toBeTruthy();
    fixture.componentInstance.teacherInviteEmail = '  teacher@example.test  ';
    fixture.componentInstance.sendTeacherInvitation();
    fixture.detectChanges();
    expect(service.inviteTeacher).toHaveBeenCalledWith('teacher@example.test');
    expect(fixture.nativeElement.textContent).toContain('Öğretmen daveti gönderildi');

    await fixture.componentInstance.selectSection('students');
    fixture.detectChanges();
    const studentEmail = fixture.nativeElement.querySelector('[data-testid="institution-student-invite-email"]') as HTMLInputElement;
    expect(studentEmail).toBeTruthy();
    fixture.componentInstance.studentInviteEmail = 'student@example.test';
    fixture.componentInstance.studentInviteTeacherUserId = 'teacher-1';
    fixture.componentInstance.sendStudentInvitation();
    fixture.detectChanges();
    expect(service.inviteStudent).toHaveBeenCalledWith('student@example.test', 'teacher-1');
    expect(fixture.nativeElement.textContent).toContain('Öğrenci daveti gönderildi');
  });

  it('loads pending Coaching invitations from Identity when institution management is opened', async () => {
    const fixture = await createFixture();
    fixture.detectChanges();
    (await fixture.componentInstance.selectSection('teachers'));
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('[data-testid="toggle-pending-invitations"]') as HTMLButtonElement).click();
    fixture.detectChanges();

    TestBed.inject(HttpTestingController).expectOne('/api/coaching/invitations/sent-pending').flush([{
      invitationId: 'teacher-invitation-1',
      email: 'teacher@example.test',
      role: 'TeacherToInstitution',
      createdAt: '2026-09-29T10:00:00Z',
      expiresAt: '2026-10-06T10:00:00Z',
    }]);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('teacher@example.test');
    expect(fixture.nativeElement.textContent).toContain('Öğretmen daveti');
  });

  it('shows the institution API duplicate-invitation reason instead of a generic error', async () => {
    const service = institutionService();
    service.inviteTeacher.mockReturnValueOnce(throwError(() => new HttpErrorResponse({
      status: 409,
      error: { Error: { code: 'InviteTeacher.DuplicateInvitation', description: 'Bu e-posta için bekleyen bir Koçluk daveti var.' } }
    })));
    const fixture = await createFixture(service);
    fixture.detectChanges();
    (await fixture.componentInstance.selectSection('teachers'));
    fixture.detectChanges();
    fixture.componentInstance.teacherInviteEmail = 'teacher@example.test';
    fixture.componentInstance.sendTeacherInvitation();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent).toContain('Bu e-posta için bekleyen bir Koçluk daveti var.');
  });

  it('pages the institution teacher filter options for large teacher rosters', async () => {
    const service = institutionService();
    service.getTeacherRoster.mockReturnValue(of(teacherPage([], 101)));
    const fixture = await createFixture(service);
    fixture.detectChanges();
    (await fixture.componentInstance.selectSection('students'));
    expect(fixture.componentInstance.teacherFilterTotalPages()).toBe(2);

    fixture.componentInstance.loadMoreTeacherFilterOptions();

    expect(service.getTeacherRoster).toHaveBeenLastCalledWith('institution-1', 2, '', 100);
  });

  it('does not request institutional data when the server returns no institution scope', async () => {
    const service = institutionService();
    service.getReadScope.mockReturnValue(of({ isGlobal: false, institutionId: null as string | null }));
    const fixture = await createFixture(service);
    fixture.detectChanges();

    expect(service.getOverview).not.toHaveBeenCalled();
    expect(service.getStudentRoster).not.toHaveBeenCalled();
    expect(fixture.componentInstance.errorMessage()).toContain('aktif kurum kapsamı');
  });

  it('shows a recoverable message when overview loading fails', async () => {
    const service = institutionService();
    service.getOverview.mockReturnValue(throwError(() => new Error('offline')));
    const fixture = await createFixture(service);
    fixture.detectChanges();

    expect(fixture.componentInstance.errorMessage()).toContain('özet');
  });
});

async function createFixture(service = institutionService()) {
  TestBed.configureTestingModule({
    imports: [CoachingInstitutionWorkspaceComponent],
    providers: [
      { provide: CoachingInstitutionService, useValue: service },
      provideHttpClient(withXhr()),
      provideHttpClientTesting(),
    ]
  });
  await TestBed.compileComponents();
  return TestBed.createComponent(CoachingInstitutionWorkspaceComponent);
}

function institutionService(options: { students?: CoachingInstitutionStudent[]; teachers?: CoachingInstitutionTeacher[] } = {}) {
  return {
    getSubscription: vi.fn(() => of(null)),
    setSubscriptionSeat: vi.fn(() => of(void 0)),
    getReadScope: vi.fn(() => of({ isGlobal: false, institutionId: 'institution-1' as string | null })),
    inviteTeacher: vi.fn(() => of({ invitationId: 'teacher-invitation-1' })),
    inviteStudent: vi.fn(() => of({ invitationId: 'student-invitation-1' })),
    updateStudent: vi.fn(() => of(void 0)),
    removeStudent: vi.fn(() => of(void 0)),
    removeTeacher: vi.fn(() => of(void 0)),
    getTeacherRemovalPreview: vi.fn(() => of({ ungradedSubmissionCount: 0 })),
    removeStudentTeacher: vi.fn(() => of(void 0)),
    getOverview: vi.fn(() => of({
      totalAssignments: 12, activeAssignments: 4, completedAssignments: 8, cancelledAssignments: 0,
      totalAssignmentStudents: 30, submittedAssignmentStudents: 24, totalExams: 5, totalExamResults: 21,
      totalSessions: 18, upcomingSessions: 3, totalGoals: 9, completedGoals: 4,
      recentAssignments: [{ id: 'assignment-1', teacherId: 'teacher-1', title: 'Haftalık tekrar', status: 'Active', dueDate: '2030-01-05T10:00:00Z', studentCount: 6, submittedStudentCount: 4, createdAt: '2030-01-01T10:00:00Z' }]
    })),
    getStudentRoster: vi.fn(() => of(studentPage(options.students ?? [], 1))),
    getTeacherRoster: vi.fn(() => of(teacherPage(options.teachers ?? [teacher('teacher-1')], 1))),
    getTeacherOverview: vi.fn(() => of({
      teacherId: 'teacher-1', totalAssignments: 0, totalAssignmentStudents: 0,
      submittedAssignmentStudents: 0, totalExams: 0, totalSessions: 0
    })),
    getTeacherAnalytics: vi.fn(() => of({
      teacherId: 'teacher-1', currentPeriod: { assignments: 0, exams: 0, sessions: 0 },
      previousPeriod: { assignments: 0, exams: 0, sessions: 0 }, lowResults: 0, mediumResults: 0, highResults: 0
    })),
    getStudentDetail: vi.fn(() => of({
      studentId: 'student-1', totalAssignments: 0, submittedAssignments: 0,
      totalExams: 0, totalSessions: 0, totalGoals: 0, assignments: [], exams: []
    })),
    getStudentHistory: vi.fn(() => of({ items: [], totalCount: 0 }))
  };
}

function student(id: string): CoachingInstitutionStudent {
  return { userId: id, firstName: id === 'student-1' ? 'Ada' : 'Ece', lastName: 'Yılmaz', email: `${id}@example.test`, gradeLevel: 8, teacherName: 'Ayşe Demir', teacherUserId: 'teacher-1' };
}

function teacher(id: string): CoachingInstitutionTeacher {
  return { userId: id, firstName: 'Zeynep', lastName: 'Koç', email: `${id}@example.test` };
}

function studentPage(items: CoachingInstitutionStudent[], pageNumber: number, totalPages = 1) {
  return { students: items, totalCount: totalPages * 25 };
}

function teacherPage(items: CoachingInstitutionTeacher[], totalCount: number) {
  return { teachers: items, totalCount };
}

beforeEach(() => { TestBed.overrideProvider(ToasterService, {useValue:{confirm:vi.fn().mockResolvedValue(true),success:vi.fn(),error:vi.fn(),info:vi.fn(),warning:vi.fn()}}); });
