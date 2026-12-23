import { CommonModule } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { SpeedReadingStudentReportComponent } from './speed-reading-institution-student-report.component';
import { SpeedReadingReportStudent } from './speed-reading-institution.service';
import { StaffPendingInvitationsComponent } from '../staff-pending-invitations.component';
import { SpeedReadingAssignmentManagementComponent } from './speed-reading-assignment-management.component';
import {
  SpeedReadingTeacherClassOverview,
  SpeedReadingTeacherRosterFilters,
  SpeedReadingTeacherStudent,
  SpeedReadingTeacherService,
} from './speed-reading-teacher.service';

type StudentStatusFilter = 'all' | 'active' | 'inactive';

@Component({
  selector: 'staff-speed-reading-teacher-workspace',
  standalone: true,
  imports: [CommonModule, FormsModule, SpeedReadingStudentReportComponent, StaffPendingInvitationsComponent, SpeedReadingAssignmentManagementComponent],
  templateUrl: './speed-reading-teacher-workspace.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './speed-reading-teacher-workspace.component.scss',
})
export class SpeedReadingTeacherWorkspaceComponent implements OnInit {
  private readonly service = inject(SpeedReadingTeacherService);
  private rosterRequestVersion = 0;
  private overviewRequestVersion = 0;

  readonly students = signal<SpeedReadingTeacherStudent[]>([]);
  readonly overview = signal<SpeedReadingTeacherClassOverview | null>(null);
  readonly isLoading = signal(true);
  readonly isOverviewLoading = signal(true);
  readonly errorMessage = signal<string | null>(null);
  readonly overviewErrorMessage = signal<string | null>(null);
  readonly pageNumber = signal(1);
  readonly totalPages = signal(1);
  readonly totalCount = signal(0);
  readonly filters = signal<SpeedReadingTeacherRosterFilters>({});
  readonly selectedStudentReport = signal<SpeedReadingReportStudent | null>(null);
  readonly isInvitationSending = signal(false);
  readonly invitationErrorMessage = signal<string | null>(null);
  readonly invitationSuccessMessage = signal<string | null>(null);
  readonly pendingInvitationsVisible = signal(false);
  readonly invitationRefreshKey = signal(0);
  readonly assignmentManagementVisible = signal(false);

  invitationEmail = '';
  searchInput = '';
  selectedGradeLevel = '';
  selectedStatus: StudentStatusFilter = 'all';
  readonly gradeLevels = Array.from({ length: 12 }, (_, index) => index + 1);

  ngOnInit(): void {
    this.loadStudents();
    this.loadOverview();
  }

  loadStudents(): void {
    const requestVersion = ++this.rosterRequestVersion;
    this.isLoading.set(true);
    this.errorMessage.set(null);
    this.service.getMyStudents(this.pageNumber(), 25, this.filters()).subscribe({
      next: (page) => {
        if (requestVersion !== this.rosterRequestVersion) return;
        this.students.set(page.items);
        this.totalCount.set(page.totalCount);
        this.totalPages.set(Math.max(1, Math.ceil(page.totalCount / Math.max(1, page.pageSize))));
      },
      error: () => {
        if (requestVersion !== this.rosterRequestVersion) return;
        this.errorMessage.set('Öğrenci listesi yüklenemedi. Lütfen tekrar deneyin.');
        this.isLoading.set(false);
      },
      complete: () => {
        if (requestVersion === this.rosterRequestVersion) this.isLoading.set(false);
      },
    });
  }

  loadOverview(): void {
    const requestVersion = ++this.overviewRequestVersion;
    const dateTo = new Date();
    // H22: the 30-day window starts at 00:00 Europe/Istanbul (UTC+3), not 00:00 UTC.
    const istanbulNow = new Date(dateTo.getTime() + 3 * 3_600_000);
    istanbulNow.setUTCDate(istanbulNow.getUTCDate() - 29);
    istanbulNow.setUTCHours(0, 0, 0, 0);
    const dateFrom = new Date(istanbulNow.getTime() - 3 * 3_600_000);
    this.isOverviewLoading.set(true);
    this.overviewErrorMessage.set(null);
    this.service.getClassOverview(dateFrom, dateTo).subscribe({
      next: (overview) => {
        if (requestVersion === this.overviewRequestVersion) this.overview.set(overview);
      },
      error: () => {
        if (requestVersion !== this.overviewRequestVersion) return;
        this.overviewErrorMessage.set('Sınıf özeti yüklenemedi. Lütfen tekrar deneyin.');
        this.isOverviewLoading.set(false);
      },
      complete: () => {
        if (requestVersion === this.overviewRequestVersion) this.isOverviewLoading.set(false);
      },
    });
  }

  applyFilters(): void {
    const filters: SpeedReadingTeacherRosterFilters = {};
    const searchTerm = this.searchInput.trim();
    const gradeLevel = Number(this.selectedGradeLevel);
    if (searchTerm) filters.searchTerm = searchTerm;
    if (Number.isInteger(gradeLevel) && gradeLevel >= 1 && gradeLevel <= 12)
      filters.gradeLevel = gradeLevel;
    if (this.selectedStatus !== 'all') filters.isActive = this.selectedStatus === 'active';
    this.filters.set(filters);
    this.pageNumber.set(1);
    this.loadStudents();
  }

  sendStudentInvitation(): void {
    const email = this.invitationEmail.trim();
    if (!email || this.isInvitationSending()) return;
    this.isInvitationSending.set(true);
    this.invitationErrorMessage.set(null);
    this.invitationSuccessMessage.set(null);
    this.service.inviteStudent(email).subscribe({
      next: () => {
        if (this.invitationEmail.trim() === email) this.invitationEmail = '';
        this.invitationSuccessMessage.set('Hızlı Okuma öğrenci daveti gönderildi. Öğrenci aynı e-posta adresiyle Hızlı Okuma hesabı açıp daveti kabul etmelidir.');
        this.invitationRefreshKey.update(value => value + 1);
      },
      error: (error) => {
        this.invitationErrorMessage.set(
          this.getApiMessage(error, 'Hızlı Okuma öğrenci daveti gönderilemedi. E-posta adresini ve öğretmen yetkinizi kontrol edip yeniden deneyin.'),
        );
        this.isInvitationSending.set(false);
      },
      complete: () => this.isInvitationSending.set(false),
    });
  }

  clearFilters(): void {
    this.searchInput = '';
    this.selectedGradeLevel = '';
    this.selectedStatus = 'all';
    this.filters.set({});
    this.pageNumber.set(1);
    this.loadStudents();
  }

  togglePendingInvitations(): void {
    this.pendingInvitationsVisible.update(visible => !visible);
  }

  openStudentReport(student: SpeedReadingTeacherStudent): void {
    this.selectedStudentReport.set({
      userId: student.id,
      firstName: student.firstName,
      lastName: student.lastName,
      gradeLevel: student.gradeLevel,
    });
  }

  closeStudentReport(): void {
    this.selectedStudentReport.set(null);
  }

  previousPage(): void {
    if (this.pageNumber() <= 1) return;
    this.pageNumber.update((page) => page - 1);
    this.loadStudents();
  }

  nextPage(): void {
    if (this.pageNumber() >= this.totalPages()) return;
    this.pageNumber.update((page) => page + 1);
    this.loadStudents();
  }

  formatNumber(value: number): string {
    return new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 0 }).format(value);
  }

  formatDate(value: string): string {
    const date = new Date(value);
    if (!value || Number.isNaN(date.getTime())) return '—';
    return new Intl.DateTimeFormat('tr-TR', {
      day: 'numeric',
      month: 'short',
      year: 'numeric',
    }).format(date);
  }

  private getApiMessage(error: unknown, fallback: string): string {
    if (error instanceof HttpErrorResponse && error.error && typeof error.error === 'object') {
      const body = error.error as { message?: unknown; description?: unknown };
      if (typeof body.message === 'string') return body.message;
      if (typeof body.description === 'string') return body.description;
    }
    return fallback;
  }

  trackById(_: number, student: SpeedReadingTeacherStudent): string {
    return student.id;
  }
}
