import { coachingToaster } from '../../../../../../src/app/features/coaching-portal/coaching-feedback';
import { EDUCATION_STAGES, EducationStage, educationLabel, educationRequest, gradesFor, isStudentStage, stageOf } from '../../../../../../src/app/features/coaching-portal/coaching-education';
import { CommonModule } from '@angular/common';
import { Component, DestroyRef, OnInit, ViewChild, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { Observable, finalize, firstValueFrom } from 'rxjs';
import {
  CoachingInstitutionOverview,
  CoachingInstitutionService,
  CoachingInstitutionStudent,
  CoachingInstitutionStudentTeacher,
  CoachingInstitutionTeacher
} from './coaching-institution.service';
import { CoachingInstitutionStudentReportComponent } from './coaching-institution-student-report.component';
import { CoachingInstitutionAnalyticsComponent } from './coaching-institution-analytics.component';
import { CoachingInstitutionSubscriptionComponent } from './coaching-institution-subscription.component';
import { CoachingInstitutionTeacherReportComponent } from './coaching-institution-teacher-report.component';
import { StaffPendingInvitationsComponent } from '../staff-pending-invitations.component';
import { CoachingFinanceComponent } from '../../../../../../src/app/features/coaching-portal/pages/coaching-finance.component';
import { CoachingExpensesComponent } from './coaching-expenses.component';

import { CoachingLabelPipe } from '../../../../../../src/app/features/coaching-portal/coaching-labels';
import { StaffLocationService, StaffPlace } from '../../navigation/staff-location.service';
import { StaffSectionGroup, StaffSectionMenuService } from '../../navigation/staff-section-menu.component';
import { CoachingInstitutionExamsComponent } from './coaching-institution-exams.component';
import { CoachingInstitutionSelection } from './coaching-institution-selection';
import { CoachingInstitutionMessagesComponent } from './coaching-institution-messages.component';
import { CoachingInstitutionAnnouncementsComponent } from './coaching-institution-announcements.component';
import { CoachingMessagesComponent } from '../../../../../../shared/coaching-messages.component';
import { environment } from '../../../environments/environment';
import { StaffMeterComponent, StaffSplitComponent } from '../../shared/staff-charts';
import { CoachingInstitutionBranchesComponent, CoachingInstitutionBulkImportComponent, CoachingInstitutionWorkloadComponent } from './coaching-institution-reports';
type InstitutionSection = 'overview' | 'students' | 'teachers' | 'analytics' | 'exams' | 'messages' | 'parent-messages' | 'announcements' | 'subscription' | 'finance' | 'expenses';

@Component({
  selector: 'staff-coaching-institution-workspace',
  standalone: true,
  imports: [CoachingLabelPipe, CommonModule, FormsModule, CoachingInstitutionStudentReportComponent, CoachingInstitutionTeacherReportComponent, CoachingInstitutionAnalyticsComponent, CoachingInstitutionSubscriptionComponent, StaffPendingInvitationsComponent, CoachingFinanceComponent, CoachingExpensesComponent, CoachingInstitutionExamsComponent, CoachingInstitutionMessagesComponent, CoachingMessagesComponent, CoachingInstitutionAnnouncementsComponent, CoachingInstitutionBranchesComponent, CoachingInstitutionWorkloadComponent, CoachingInstitutionBulkImportComponent, StaffMeterComponent, StaffSplitComponent],
  templateUrl: './coaching-institution-workspace.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './coaching-institution-workspace.component.scss'
})
export class CoachingInstitutionWorkspaceComponent implements OnInit {
  /** Live test 22.11.2026: an assignment every student has turned in counts as completed though its status is still
   * "active"; "active" and "completed" overlapped (1 + 1 of 1). Ongoing = total − completed − cancelled. */
  ongoingAssignments(summary: { totalAssignments: number; completedAssignments: number; cancelledAssignments: number }): number {
    return Math.max(0, summary.totalAssignments - summary.completedAssignments - summary.cancelledAssignments);
  }

  private readonly toaster = coachingToaster();
  @ViewChild(CoachingInstitutionSubscriptionComponent) subscriptionPanel?: Pick<CoachingInstitutionSubscriptionComponent, 'canLeavePage'>;
  @ViewChild(CoachingInstitutionStudentReportComponent) studentReportPanel?: Pick<CoachingInstitutionStudentReportComponent, 'canLeavePage'>;
  @ViewChild(CoachingFinanceComponent) financePanel?: Pick<CoachingFinanceComponent, 'canLeavePage'>;
  @ViewChild(CoachingExpensesComponent) expensesPanel?: Pick<CoachingExpensesComponent, 'canLeavePage'>;
  @ViewChild(CoachingInstitutionAnnouncementsComponent) announcementsPanel?: Pick<CoachingInstitutionAnnouncementsComponent, 'canLeavePage'>;
  readonly apiUrl = environment.apiUrl;
  /** The open conversation of "Veli mesajları". */
  readonly parentConversationId = signal<string | null>(null);
  /** 17.12.2026: the notice of a parent's message opens its conversation. */
  async openMessageFromNotification(id: string): Promise<boolean> {
    // The notice may be about another branch. When that cannot be told, the inbox itself says what is wrong.
    const branch = await firstValueFrom(this.institutionService.getMessageBranch(id)).catch(() => null);
    if (branch && !branch.isCurrent) {
      if (!await this.canLeavePage()) return false;
      this.branchSelection.choose(branch.institutionId);
      await this.switchBranch();
      this.activeSection.set('parent-messages'); this.rememberSection();
      this.parentConversationId.set(id);
      this.toaster.success(`${branch.name} şubesine geçildi.`);
      return true;
    }
    if (this.activeSection() !== 'parent-messages') {
      await this.selectSection('parent-messages');
      if (this.activeSection() !== 'parent-messages') return false;
    }
    this.parentConversationId.set(id);
    return true;
  }
  private readonly institutionService = inject(CoachingInstitutionService);
  private readonly branchSelection = inject(CoachingInstitutionSelection);
  private readonly destroyRef = inject(DestroyRef);
  readonly editingStudentId = signal<string | null>(null);
  readonly isMembershipSaving = signal(false);
  readonly membershipError = signal<string | null>(null);
  readonly membershipSuccess = signal<string | null>(null);
  editStudentGrade: number | null = null;
  /** E3 #14: the education status the institution sets ("" until chosen); a non-student status has no grade. */
  editStudentStage: EducationStage | '' = ''; private editStudentSavedStage: EducationStage | '' = '';
  readonly educationStages = EDUCATION_STAGES; readonly gradesFor = gradesFor; readonly isStudentStage = isStudentStage;
  readonly educationLabel = educationLabel;
  readonly memberClearsSchoolText = 'Öğrenci olmayan bir eğitim durumu seçilirse öğrencinin sınıf, okul ve şube bilgisi silinir.';
  memberClearsSchool() { return isStudentStage(this.editStudentSavedStage) && this.editStudentStage !== '' && !isStudentStage(this.editStudentStage); }
  /** E3 re-check: lise -> ortaokul drops the stored lise and branch on the server; said first, as on Profilim. */
  readonly memberDropsLiseText = 'Lise öğrencisi ortaokula geçirilirse kayıtlı okul ve şube bilgisi silinir.';
  memberClearsSchoolNotice() {
    return this.memberClearsSchool() ? this.memberClearsSchoolText
      : this.editStudentSavedStage === 'high' && this.editStudentStage === 'middle' ? this.memberDropsLiseText : null;
  }
  changeStudentStage(stage: EducationStage | '') {
    this.editStudentStage = stage; this.membershipDirty = true;
    if (!gradesFor(stage).includes(Number(this.editStudentGrade))) this.editStudentGrade = null;
  }
  editStudentTeacherId = '';
  membershipDirty = false;

  async canLeavePage(): Promise<boolean> {
    if (!(await this.studentReportPanel?.canLeavePage() ?? true) || !(await this.financePanel?.canLeavePage() ?? true) || !(await this.expensesPanel?.canLeavePage() ?? true)) return false;
    if (!(await this.subscriptionPanel?.canLeavePage() ?? true) || !(await this.announcementsPanel?.canLeavePage() ?? true)) return false;
    if (this.isMembershipSaving()) { this.membershipError.set('Üye işlemi sürüyor. Tamamlanmasını bekleyin.'); return false; }
    return !this.membershipDirty || await this.toaster.confirm('Kaydedilmemiş öğrenci değişikliklerinden vazgeçerek ayrılmak istiyor musunuz?');
  }
  async startStudentEdit(student: CoachingInstitutionStudent): Promise<void> {
    if (!this.students().some(item => item.userId === student.userId) || !await this.canLeavePage()) return;
    this.editingStudentId.set(student.userId); this.editStudentGrade = student.gradeLevel ?? null;
    this.editStudentStage = this.editStudentSavedStage = stageOf(student.educationStatus ?? (student.gradeLevel ? 'Student' : null), student.gradeLevel);
    // The teacher choice adds a teacher; existing links are listed in the row and ended one by one.
    this.editStudentTeacherId = ''; this.membershipDirty = false; this.membershipError.set(null);
  }
  cancelStudentEdit(): void {
    this.editingStudentId.set(null); this.membershipDirty = false;
  }
  async saveStudentEdit(): Promise<void> {
    const id = this.editingStudentId(); const grade = this.editStudentGrade; const stage = this.editStudentStage;
    if (!id || this.isMembershipSaving()) return;
    if (!stage) { this.membershipError.set('Öğrencinin eğitim durumunu seçin.'); return; }
    if (isStudentStage(stage) && (grade === null || !Number.isInteger(grade) || !gradesFor(stage).includes(grade))) {
      this.membershipError.set(stage === 'middle' ? '5–8 arasında geçerli bir sınıf seçin.' : '9–12 arasında geçerli bir sınıf seçin.'); return;
    }
    const original = this.students().find(student => student.userId === id);
    if (!original) return;
    if (this.editStudentTeacherId && this.editStudentTeacherId !== original.teacherUserId
      && !this.teacherFilterOptions().some(teacher => teacher.userId === this.editStudentTeacherId)) {
      this.membershipError.set('Kurum öğretmenlerinden birini seçin.'); return;
    }
    const notice = this.memberClearsSchoolNotice();
    if (notice && !await this.toaster.confirm(`${notice} Kaydedilsin mi?`)) return;
    if (this.isMembershipSaving() || this.editingStudentId() !== id) return;
    this.changeMembership(this.institutionService.updateStudent(id, educationRequest(stage, grade), this.editStudentTeacherId || null),
      this.editStudentTeacherId ? 'Öğrenci sınıfı güncellendi ve öğretmen eklendi.' : 'Öğrenci sınıfı güncellendi.', async () => {
      this.cancelStudentEdit(); await this.loadStudents();
    });
  }
  async removeStudent(student: CoachingInstitutionStudent): Promise<void> {
    if (this.isMembershipSaving() || this.editingStudentId() || !this.students().some(item => item.userId === student.userId)) return;
    if (!await this.toaster.confirm(`${student.firstName} ${student.lastName} kurumdan çıkarılsın mı? Kurum ve öğretmen erişimi sona erer; geçmiş koçluk kayıtları silinmez.`)) return;
    this.changeMembership(this.institutionService.removeStudent(student.userId), 'Öğrencinin kurum ilişkisi sona erdi.', async () => await this.loadStudents());
  }
  /** Teacher chosen to take over each leaving teacher's students, keyed by the leaving teacher. */
  handoverTeacherIds: Record<string, string> = {};
  handoverOptions(teacher: CoachingInstitutionTeacher): CoachingInstitutionTeacher[] {
    return this.teachers().filter(item => item.userId !== teacher.userId);
  }
  teacherLinks(student: CoachingInstitutionStudent): CoachingInstitutionStudentTeacher[] {
    if (student.teachers?.length) return student.teachers;
    return student.teacherUserId ? [{ userId: student.teacherUserId, name: student.teacherName || 'Öğretmen' }] : [];
  }
  async removeStudentTeacher(student: CoachingInstitutionStudent, link: CoachingInstitutionStudentTeacher): Promise<void> {
    if (this.isMembershipSaving() || this.editingStudentId() || !this.students().some(item => item.userId === student.userId)) return;
    if (!await this.toaster.confirm(`${link.name} ile ${student.firstName} ${student.lastName} arasındaki öğretmen ataması sona ersin mi? Öğrencinin diğer öğretmenleri değişmez.`)) return;
    this.changeMembership(this.institutionService.removeStudentTeacher(student.userId, link.userId), 'Öğretmen ataması sona erdi.', async () => await this.loadStudents());
  }
  /** Decision 31.10.2026 (a): ungraded handed-in work per teacher, known before removal so a successor can be required. */
  readonly ungradedByTeacher = signal<Partial<Record<string, number>>>({});
  async removeTeacher(teacher: CoachingInstitutionTeacher): Promise<void> {
    if (this.isMembershipSaving() || this.editingStudentId() || !this.teachers().some(item => item.userId === teacher.userId)) return;
    const replacement = this.handoverOptions(teacher).find(item => item.userId === this.handoverTeacherIds[teacher.userId]);
    if (!replacement) {
      this.membershipError.set(null); this.membershipSuccess.set(null);
      let ungraded = 0;
      try { ungraded = (await firstValueFrom(this.institutionService.getTeacherRemovalPreview(teacher.userId))).ungradedSubmissionCount; }
      catch { this.membershipError.set('Öğretmenin bekleyen işleri kontrol edilemedi. Biraz sonra yeniden deneyin.'); return; }
      this.ungradedByTeacher.update(current => ({ ...current, [teacher.userId]: ungraded }));
      if (ungraded > 0) {
        this.membershipError.set(`${ungraded} teslim edilmiş iş notlanmayı bekliyor; devralacak öğretmen seçin.`
          + (this.handoverOptions(teacher).length ? '' : ' Önce kuruma başka bir öğretmen ekleyin.'));
        return;
      }
    }
    const consequence = replacement
      ? `Öğrencileri ve açık ödevleri ${replacement.firstName} ${replacement.lastName} öğretmene devredilir; ileri tarihli seansları iptal edilir.`
      : 'Bu kurumdaki öğrenci atamaları sona erer ve ileri tarihli seansları iptal edilir.';
    if (!await this.toaster.confirm(`${teacher.firstName} ${teacher.lastName} kurumdan çıkarılsın mı? ${consequence} Geçmiş koçluk kayıtları silinmez.`)) return;
    const operation = replacement
      ? this.institutionService.removeTeacher(teacher.userId, replacement.userId)
      : this.institutionService.removeTeacher(teacher.userId);
    this.changeMembership(operation, replacement ? 'Öğretmen kurumdan çıkarıldı; öğrencileri devredildi.' : 'Öğretmenin kurum ilişkisi sona erdi.', async () => {
      delete this.handoverTeacherIds[teacher.userId];
      this.teachers.update(current => current.filter(item => item.userId !== teacher.userId));
      this.teacherFilterOptions.update(current => current.filter(item => item.userId !== teacher.userId));
      if (this.studentTeacherFilter() === teacher.userId) this.studentTeacherFilter.set('');
      if (this.studentInviteTeacherUserId === teacher.userId) this.studentInviteTeacherUserId = '';
      await this.loadTeachers(); this.loadTeacherFilterOptions();
      if (this.students().length) await this.loadStudents();
    });
  }
  private changeMembership(operation: Observable<void>, message: string, refresh: () => void): void {
    this.isMembershipSaving.set(true); this.membershipError.set(null); this.membershipSuccess.set(null);
    operation.pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.isMembershipSaving.set(false))).subscribe({
      next: () => { this.isMembershipSaving.set(false); this.membershipSuccess.set(message); refresh(); this.loadOverview(); },
      error: error => this.membershipError.set(error.status === 403 ? 'Kurum yetkiniz doğrulanamadı. Oturumunuzu yenileyin.'
        : error.status === 409 && typeof error.error?.message === 'string' ? error.error.message
        : 'Üye işlemi kaydedilemedi. Kurum ilişkisini ve alanları kontrol edip yeniden deneyin.')
    });
  }
  private async prepareMemberNavigation(): Promise<boolean> {
    if (!await this.canLeavePage()) return false;
    this.cancelStudentEdit(); return true;
  }
  private studentRequestId = 0;
  private teacherRequestId = 0;
  private filterTeacherRequestId = 0;

  readonly institutionId = signal<string | null>(null);
  readonly overview = signal<CoachingInstitutionOverview | null>(null);
  readonly students = signal<CoachingInstitutionStudent[]>([]);
  readonly teachers = signal<CoachingInstitutionTeacher[]>([]);
  readonly teacherFilterOptions = signal<CoachingInstitutionTeacher[]>([]);
  readonly isInvitationSending = signal(false);
  readonly teacherInvitationError = signal<string | null>(null);
  readonly teacherInvitationSuccess = signal<string | null>(null);
  readonly studentInvitationError = signal<string | null>(null);
  readonly studentInvitationSuccess = signal<string | null>(null);
  readonly pendingInvitationsVisible = signal(false);
  readonly invitationRefreshKey = signal(0);
  readonly selectedStudent = signal<CoachingInstitutionStudent | null>(null);
  readonly selectedTeacher = signal<CoachingInstitutionTeacher | null>(null);
  readonly activeSection = signal<InstitutionSection>('overview');
  // Roadmap O2: grouped sections, a phone menu and the section kept in the address.
  readonly sectionGroups: StaffSectionGroup[] = [
    { label: 'Kurum', icon: 'home', items: [
      { value: 'overview', label: 'Genel bakış', testId: 'institution-overview-tab' },
      { value: 'analytics', label: 'Analiz ve uyarılar', testId: 'institution-analytics-tab' },
      { value: 'exams', label: 'Denemeler', testId: 'institution-exams-tab' }] },
    { label: 'Kişiler', icon: 'user', items: [
      { value: 'students', label: 'Öğrenciler', testId: 'institution-students-tab' },
      { value: 'teachers', label: 'Öğretmenler', testId: 'institution-teachers-tab' },
      { value: 'parent-messages', label: 'Veli mesajları', testId: 'institution-parent-messages-tab' },
      { value: 'announcements', label: 'Duyurular', testId: 'institution-announcements-tab' },
      { value: 'messages', label: 'Yazışmalar', testId: 'institution-messages-tab' }] },
    { label: 'Ödeme', icon: 'wallet', items: [
      { value: 'subscription', label: 'Abonelik ve kontenjan', testId: 'institution-subscription-tab' },
      { value: 'finance', label: 'Tahsilat hareketleri', testId: 'institution-finance-tab' },
      { value: 'expenses', label: 'Giderler ve net kazanç', testId: 'institution-expenses-tab' }] }
  ];
  private readonly staffLocation = inject(StaffLocationService, { optional: true });
  constructor() {
    inject(StaffSectionMenuService).register({ role: 'institution', label: 'Kurum bölümleri', groups: this.sectionGroups, active: this.activeSection,
      ready: () => this.institutionId() !== null,
      select: section => this.selectSection(section as InstitutionSection) }, this.destroyRef);
    const place = this.staffLocation?.place();
    if (this.isMine(place) && place!.section) this.activeSection.set(place!.section as InstitutionSection);
    this.staffLocation?.pops.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(next => {
      if (!this.isMine(next)) return;
      const section = (next!.section ?? 'overview') as InstitutionSection;
      if (section !== this.activeSection()) void this.selectSection(section).then(() => {
        if (this.activeSection() !== section) this.rememberSection(true);
      });
    });
  }
  private isMine(place: StaffPlace | null | undefined): boolean { return place?.product === 'coaching' && place.role === 'institution'; }
  private rememberSection(replace = false): void {
    this.staffLocation?.go({ product: 'coaching', role: 'institution', section: this.activeSection(), id: null, week: null }, replace);
  }
  readonly isLoadingScope = signal(true);
  readonly isLoadingOverview = signal(false);
  readonly isLoadingStudents = signal(false);
  readonly isLoadingTeachers = signal(false);
  readonly isLoadingTeacherFilter = signal(false);
  readonly loadingMoreStudents = signal(false);
  readonly loadingMoreTeachers = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly studentSearchTerm = signal('');
  readonly studentTeacherFilter = signal('');
  readonly studentGradeFilter = signal<number | null>(null);
  readonly teacherSearchTerm = signal('');
  readonly studentPageNumber = signal(1);
  readonly studentTotalPages = signal(1);
  readonly studentTotalCount = signal(0);
  readonly teacherPageNumber = signal(1);
  readonly teacherTotalPages = signal(1);
  readonly teacherTotalCount = signal(0);
  readonly teacherFilterPageNumber = signal(1);
  readonly teacherFilterTotalPages = signal(1);
  teacherInviteEmail = '';
  studentInviteEmail = '';
  studentInviteTeacherUserId = '';

  ngOnInit(): void {
    this.loadScope();
  }

  async selectSection(section: InstitutionSection): Promise<void> {
    if (!await this.canLeavePage()) return;
    this.cancelStudentEdit();
    this.activeSection.set(section);
    this.rememberSection();
    this.selectedStudent.set(null);
    this.selectedTeacher.set(null);
    this.teacherInvitationError.set(null);
    this.studentInvitationError.set(null);
    if (section === 'students' && this.studentPageNumber() === 1 && this.students().length === 0) {
      await this.loadStudents();
      this.loadTeacherFilterOptions();
    } else if (section === 'teachers' && this.teacherPageNumber() === 1 && this.teachers().length === 0) {
      await this.loadTeachers();
    }
  }

  async openStudentReport(student: CoachingInstitutionStudent): Promise<void> {
    if (!await this.canLeavePage()) return;
    this.cancelStudentEdit();
    this.selectedStudent.set(student);
  }

  async closeStudentReport(): Promise<void> {
    if (!await this.canLeavePage()) return;
    this.selectedStudent.set(null);
  }

  async openTeacherReport(teacher: CoachingInstitutionTeacher): Promise<void> {
    if (!await this.canLeavePage()) return;
    this.cancelStudentEdit();
    this.selectedTeacher.set(teacher);
  }

  closeTeacherReport(): void {
    this.selectedTeacher.set(null);
  }

  loadScope(): void {
    this.isLoadingScope.set(true);
    this.errorMessage.set(null);
    this.institutionService.getReadScope().pipe(finalize(() => this.isLoadingScope.set(false))).subscribe({
      next: scope => {
        if (scope.isGlobal || !scope.institutionId) {
          this.errorMessage.set('Bu hesap için aktif kurum kapsamı doğrulanamadı. Lütfen kurum yöneticisi hesabıyla giriş yapın.');
          return;
        }
        this.institutionId.set(scope.institutionId);
        this.loadOverview();
      },
      error: () => this.errorMessage.set('Kurum yetkiniz doğrulanamadı. Lütfen oturumunuzu yenileyip tekrar deneyin.')
    });
  }

  readonly bulkImportVisible = signal(false);
  @ViewChild(CoachingInstitutionWorkloadComponent) workloadPanel?: Pick<CoachingInstitutionWorkloadComponent, 'load'>;
  @ViewChild(CoachingInstitutionBranchesComponent) branchesPanel?: Pick<CoachingInstitutionBranchesComponent, 'load'>;

  /** Roadmap O13: the browser's print dialog, where the page can also be saved as PDF. */
  print(): void { window.print(); }

  refreshOverview(): void {
    this.loadOverview(); this.workloadPanel?.load(); this.branchesPanel?.load();
  }

  /** Roadmap O13: after a bulk upload the roster, pending invitations and workload are reloaded. */
  bulkApplied(): void {
    this.invitationRefreshKey.update(value => value + 1);
    this.loadOverview();
    void this.loadStudents();
  }

  /** Roadmap O13: the chosen branch is sent with every coaching call, so the workspace starts over for it. */
  async switchBranch(): Promise<void> {
    this.cancelStudentEdit();
    this.selectedStudent.set(null); this.selectedTeacher.set(null);
    this.overview.set(null); this.students.set([]); this.teachers.set([]); this.teacherFilterOptions.set([]);
    this.studentPageNumber.set(1); this.teacherPageNumber.set(1); this.studentTotalCount.set(0); this.teacherTotalCount.set(0);
    this.studentTeacherFilter.set(''); this.studentInviteTeacherUserId = ''; this.handoverTeacherIds = {};
    this.membershipSuccess.set(null); this.membershipError.set(null); this.bulkImportVisible.set(false);
    this.institutionId.set(null); this.parentConversationId.set(null);
    this.activeSection.set('overview'); this.rememberSection(true);
    this.loadScope();
  }

  loadOverview(): void {
    if (!this.institutionId()) return;
    this.isLoadingOverview.set(true);
    this.errorMessage.set(null);
    this.institutionService.getOverview(10).pipe(finalize(() => this.isLoadingOverview.set(false))).subscribe({
      next: overview => this.overview.set(overview),
      error: () => this.errorMessage.set('Kurum özeti yüklenemedi. Lütfen tekrar deneyin.')
    });
  }

  async loadStudents(append = false): Promise<void> {
    if (!await this.prepareMemberNavigation()) return;
    const institutionId = this.institutionId();
    if (!institutionId) return;
    const requestId = ++this.studentRequestId;
    const pageNumber = append ? this.studentPageNumber() + 1 : 1;
    if (!append) this.loadingMoreStudents.set(false);
    const loading = append ? this.loadingMoreStudents : this.isLoadingStudents;
    loading.set(true);
    this.errorMessage.set(null);
    this.institutionService.getStudentRoster(
      institutionId,
      pageNumber,
      this.studentSearchTerm(),
      this.studentTeacherFilter() || undefined,
      this.studentGradeFilter()
    ).pipe(finalize(() => {
      if (requestId === this.studentRequestId) loading.set(false);
    })).subscribe({
      next: page => {
        if (requestId !== this.studentRequestId) return;
        this.students.update(current => append ? [...current, ...page.students] : page.students);
        this.studentPageNumber.set(pageNumber);
        this.studentTotalCount.set(page.totalCount);
        this.studentTotalPages.set(Math.max(1, Math.ceil(page.totalCount / 25)));
      },
      error: () => {
        if (requestId === this.studentRequestId) this.errorMessage.set('Kurum öğrenci listesi yüklenemedi. Lütfen tekrar deneyin.');
      }
    });
  }

  async searchStudents(value: string): Promise<void> {
    if (!await this.prepareMemberNavigation()) return;
    this.studentSearchTerm.set(value.trim());
    this.studentPageNumber.set(1);
    await this.loadStudents();
  }

  async setTeacherFilter(value: string): Promise<void> {
    if (!await this.prepareMemberNavigation()) return;
    this.studentTeacherFilter.set(value);
    this.studentPageNumber.set(1);
    await this.loadStudents();
  }

  async setGradeFilter(value: string): Promise<void> {
    if (!await this.prepareMemberNavigation()) return;
    const grade = value ? Number(value) : null;
    this.studentGradeFilter.set(grade !== null && Number.isInteger(grade) && grade >= 1 && grade <= 12 ? grade : null);
    this.studentPageNumber.set(1);
    await this.loadStudents();
  }

  async loadMoreStudents(): Promise<void> {
    if (!this.isLoadingStudents() && !this.loadingMoreStudents()
      && this.studentPageNumber() < this.studentTotalPages()) await this.loadStudents(true);
  }

  async loadTeachers(append = false): Promise<void> {
    if (!await this.prepareMemberNavigation()) return;
    const institutionId = this.institutionId();
    if (!institutionId) return;
    const requestId = ++this.teacherRequestId;
    const pageNumber = append ? this.teacherPageNumber() + 1 : 1;
    if (!append) this.loadingMoreTeachers.set(false);
    const loading = append ? this.loadingMoreTeachers : this.isLoadingTeachers;
    loading.set(true);
    this.errorMessage.set(null);
    this.institutionService.getTeacherRoster(institutionId, pageNumber, this.teacherSearchTerm()).pipe(
      finalize(() => {
        if (requestId === this.teacherRequestId) loading.set(false);
      })
    ).subscribe({
      next: page => {
        if (requestId !== this.teacherRequestId) return;
        this.teachers.update(current => append ? [...current, ...page.teachers] : page.teachers);
        this.teacherPageNumber.set(pageNumber);
        this.teacherTotalCount.set(page.totalCount);
        this.teacherTotalPages.set(Math.max(1, Math.ceil(page.totalCount / 25)));
      },
      error: () => {
        if (requestId === this.teacherRequestId) this.errorMessage.set('Kurum öğretmen listesi yüklenemedi. Lütfen tekrar deneyin.');
      }
    });
  }

  async searchTeachers(value: string): Promise<void> {
    if (!await this.prepareMemberNavigation()) return;
    this.teacherSearchTerm.set(value.trim());
    this.teacherPageNumber.set(1);
    await this.loadTeachers();
  }

  async loadMoreTeachers(): Promise<void> {
    if (!this.isLoadingTeachers() && !this.loadingMoreTeachers()
      && this.teacherPageNumber() < this.teacherTotalPages()) await this.loadTeachers(true);
  }

  loadMoreTeacherFilterOptions(): void {
    if (!this.isLoadingTeacherFilter() && this.teacherFilterPageNumber() < this.teacherFilterTotalPages()) {
      this.loadTeacherFilterOptions(true);
    }
  }

  sendTeacherInvitation(): void {
    const email = this.teacherInviteEmail.trim();
    if (!email || this.isInvitationSending()) return;
    this.isInvitationSending.set(true);
    this.teacherInvitationError.set(null);
    this.teacherInvitationSuccess.set(null);
    this.institutionService.inviteTeacher(email).subscribe({
      next: () => {
        if (this.teacherInviteEmail.trim() === email) this.teacherInviteEmail = '';
        this.teacherInvitationSuccess.set('Öğretmen daveti gönderildi. Kabul edildiğinde öğretmen kurum listenizde görünür.');
        this.invitationRefreshKey.update(value => value + 1);
      },
      error: error => {
        this.teacherInvitationError.set(this.getInvitationError(error, 'Öğretmen daveti gönderilemedi. E-posta adresini ve kurum yetkinizi kontrol edip yeniden deneyin.'));
        this.isInvitationSending.set(false);
      },
      complete: () => this.isInvitationSending.set(false)
    });
  }

  sendStudentInvitation(): void {
    const email = this.studentInviteEmail.trim();
    if (!email || this.isInvitationSending()) return;
    const teacherUserId = this.studentInviteTeacherUserId || undefined;
    this.isInvitationSending.set(true);
    this.studentInvitationError.set(null);
    this.studentInvitationSuccess.set(null);
    this.institutionService.inviteStudent(email, teacherUserId).subscribe({
      next: () => {
        if (this.studentInviteEmail.trim() === email) {
          this.studentInviteEmail = '';
          this.studentInviteTeacherUserId = '';
        }
        this.studentInvitationSuccess.set('Öğrenci daveti gönderildi. Kabul edildiğinde öğrenci kurum listenizde görünür.');
        this.invitationRefreshKey.update(value => value + 1);
      },
      error: error => {
        this.studentInvitationError.set(this.getInvitationError(error, 'Öğrenci daveti gönderilemedi. E-posta adresini ve kurum yetkinizi kontrol edip yeniden deneyin.'));
        this.isInvitationSending.set(false);
      },
      complete: () => this.isInvitationSending.set(false)
    });
  }

  async retry(): Promise<void> {
    if (!this.institutionId()) this.loadScope();
    else if (this.activeSection() === 'students') await this.loadStudents();
    else if (this.activeSection() === 'teachers') await this.loadTeachers();
    else this.loadOverview();
  }

  togglePendingInvitations(): void {
    this.pendingInvitationsVisible.update(visible => !visible);
  }

  trackByUserId(_: number, user: CoachingInstitutionStudent | CoachingInstitutionTeacher): string {
    return user.userId;
  }

  private loadTeacherFilterOptions(append = false): void {
    if (this.isMembershipSaving()) return;
    const institutionId = this.institutionId();
    if (!institutionId) return;
    const requestId = ++this.filterTeacherRequestId;
    const pageNumber = append ? this.teacherFilterPageNumber() + 1 : 1;
    this.isLoadingTeacherFilter.set(true);
    this.institutionService.getTeacherRoster(institutionId, pageNumber, '', 100).pipe(
      finalize(() => {
        if (requestId === this.filterTeacherRequestId) this.isLoadingTeacherFilter.set(false);
      })
    ).subscribe({
      next: page => {
        if (requestId !== this.filterTeacherRequestId) return;
        this.teacherFilterOptions.update(current => append
          ? [...new Map([...current, ...page.teachers].map(teacher => [teacher.userId, teacher])).values()] : page.teachers);
        this.teacherFilterPageNumber.set(pageNumber);
        this.teacherFilterTotalPages.set(Math.max(1, Math.ceil(page.totalCount / 100)));
      },
      error: () => {
        if (requestId === this.filterTeacherRequestId) this.errorMessage.set('Öğretmen filtresi yüklenemedi. Öğrencileri aramaya devam edebilirsiniz.');
      }
    });
  }

  private getInvitationError(error: unknown, fallback: string): string {
    if (!(error instanceof HttpErrorResponse) || !error.error || typeof error.error !== 'object') return fallback;
    const body = error.error as Record<string, unknown>;
    const candidates = [body, body['error'], body['Error']];
    for (const candidate of candidates) {
      if (!candidate || typeof candidate !== 'object') continue;
      const payload = candidate as Record<string, unknown>;
      for (const key of ['message', 'description', 'Message', 'Description']) {
        if (typeof payload[key] === 'string') return payload[key] as string;
      }
    }
    return fallback;
  }
}
