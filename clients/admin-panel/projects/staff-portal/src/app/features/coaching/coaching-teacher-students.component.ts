import { coachingFeedback, coachingToaster } from '../../../../../../src/app/features/coaching-portal/coaching-feedback';
import { educationLabel } from '../../../../../../src/app/features/coaching-portal/coaching-education';
import { CommonModule } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, ViewChild, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { CoachingTeacherStudent, CoachingTeacherStudentsService } from './coaching-teacher-students.service';
import { CoachingTeacherStudentDetailComponent } from './coaching-teacher-student-detail.component';
import { StaffPendingInvitationsComponent } from '../staff-pending-invitations.component';

@Component({
  selector: 'staff-coaching-teacher-students',
  standalone: true,
  imports: [CommonModule, FormsModule, CoachingTeacherStudentDetailComponent, StaffPendingInvitationsComponent],
  templateUrl: './coaching-teacher-students.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './coaching-teacher-students.component.scss'
})
export class CoachingTeacherStudentsComponent implements OnInit {
  /** E3 #14: "10. sınıf", "Lise mezunu", "Üniversite öğrencisi" … */
  readonly educationLabel = educationLabel;
  @ViewChild(CoachingTeacherStudentDetailComponent) private detail?: CoachingTeacherStudentDetailComponent;
  async canLeavePage(): Promise<boolean> { return await this.detail?.canLeavePage() ?? true; }
  private readonly studentsService = inject(CoachingTeacherStudentsService);
  private requestVersion = 0;

  readonly students = signal<CoachingTeacherStudent[]>([]);
  readonly isLoading = signal(true);
  readonly errorMessage = signal<string | null>(null);
  readonly pageNumber = signal(1);
  readonly totalPages = signal(1);
  readonly totalCount = signal(0);
  readonly searchTerm = signal('');
  readonly gradeLevelFilter = signal<number | null>(null);
  readonly selectedStudent = signal<CoachingTeacherStudent | null>(null);
  readonly isInvitationSending = signal(false);
  readonly invitationErrorMessage = signal<string | null>(null);
  readonly invitationSuccessMessage = signal<string | null>(null);
  readonly pendingInvitationsVisible = signal(false);
  readonly invitationRefreshKey = signal(0);
  readonly removingId = signal<string | null>(null);
  private readonly toaster = coachingToaster();

  /** Roadmap O12: an independent teacher removes a student after confirming; the student is told. */
  async removeStudent(student: CoachingTeacherStudent): Promise<void> {
    if (student.institutionId || this.removingId()) return;
    if (!await this.toaster.confirm(`${student.fullName} öğrencisiyle koçluk bağlantınız sona erecek. Öğrenci bilgilendirilir; geçmiş kayıtlar korunur. Devam edilsin mi?`)) return;
    this.removingId.set(student.userId); this.errorMessage.set(null);
    try {
      await firstValueFrom(this.studentsService.removeStudent(student.userId));
      if (this.selectedStudent()?.userId === student.userId) this.selectedStudent.set(null);
      this.load();
    } catch (error) {
      const body = (error as HttpErrorResponse)?.error as { message?: string } | null;
      this.errorMessage.set(body?.message ?? 'Öğrenci listeden çıkarılamadı. Lütfen tekrar deneyin.');
    } finally { this.removingId.set(null); }
  }
  studentInviteEmail = '';
  searchInput = '';

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    const requestVersion = ++this.requestVersion;
    this.isLoading.set(true);
    this.errorMessage.set(null);
    this.studentsService.getMyStudents(
      this.pageNumber(),
      25,
      this.searchTerm() || undefined,
      undefined,
      this.gradeLevelFilter() ?? undefined
    ).subscribe({
      next: page => {
        if (requestVersion !== this.requestVersion) return;
        this.students.set(page.items);
        this.totalCount.set(page.totalCount);
        this.totalPages.set(Math.max(1, page.totalPages ?? Math.ceil(page.totalCount / Math.max(1, page.pageSize))));
      },
      error: () => {
        if (requestVersion !== this.requestVersion) return;
        this.errorMessage.set('Öğrenci listesi yüklenemedi. Lütfen tekrar deneyin.');
        this.isLoading.set(false);
      },
      complete: () => {
        if (requestVersion === this.requestVersion) this.isLoading.set(false);
      }
    });
  }

  setSearchTerm(value: string): void {
    const search = value.trim();
    if (search === this.searchTerm()) return;
    this.searchTerm.set(search);
    this.pageNumber.set(1);
    this.load();
  }

  setGradeLevel(value: number | null): void {
    if (value === this.gradeLevelFilter()) return;
    this.gradeLevelFilter.set(value);
    this.pageNumber.set(1);
    this.load();
  }

  clearFilters(): void {
    if (!this.searchTerm() && this.gradeLevelFilter() === null) return;
    this.searchInput = '';
    this.searchTerm.set('');
    this.gradeLevelFilter.set(null);
    this.pageNumber.set(1);
    this.load();
  }

  sendStudentInvitation(): void {
    const email = this.studentInviteEmail.trim();
    if (!email || this.isInvitationSending()) return;
    this.isInvitationSending.set(true);
    this.invitationErrorMessage.set(null);
    this.invitationSuccessMessage.set(null);
    this.studentsService.inviteStudent(email).subscribe({
      next: () => {
        if (this.studentInviteEmail.trim() === email) this.studentInviteEmail = '';
        this.invitationSuccessMessage.set('Koçluk öğrenci daveti gönderildi. Öğrenci e-postadaki bağlantıyı kabul edince listenizde görünür.');
        this.invitationRefreshKey.update(value => value + 1);
      },
      error: error => {
        this.invitationErrorMessage.set(this.getInvitationError(error, 'Koçluk öğrenci daveti gönderilemedi. E-posta adresini ve öğretmen yetkinizi kontrol edip yeniden deneyin.'));
        this.isInvitationSending.set(false);
      },
      complete: () => this.isInvitationSending.set(false)
    });
  }

  openReport(student: CoachingTeacherStudent): void {
    this.selectedStudent.set(student);
  }

  togglePendingInvitations(): void {
    this.pendingInvitationsVisible.update(visible => !visible);
  }

  backToStudents(): void {
    this.selectedStudent.set(null);
  }

  previousPage(): void {
    if (this.pageNumber() <= 1) return;
    this.pageNumber.update(page => page - 1);
    this.load();
  }

  nextPage(): void {
    if (this.pageNumber() >= this.totalPages()) return;
    this.pageNumber.update(page => page + 1);
    this.load();
  }

  formatAssignmentDate(value: string): string {
    const date = new Date(value);
    if (!value || Number.isNaN(date.getTime())) return '—';
    return new Intl.DateTimeFormat('tr-TR', {
      day: 'numeric',
      month: 'short',
      year: 'numeric'
    }).format(date);
  }

  trackById(_: number, student: CoachingTeacherStudent): string {
    return student.userId;
  }

  private getInvitationError(error: unknown, fallback: string): string {
    if (!(error instanceof HttpErrorResponse) || !error.error || typeof error.error !== 'object') return fallback;
    const body = error.error as Record<string, unknown>;
    for (const candidate of [body, body['error'], body['Error']]) {
      if (!candidate || typeof candidate !== 'object') continue;
      const payload = candidate as Record<string, unknown>;
      for (const key of ['message', 'description', 'Message', 'Description']) {
        if (typeof payload[key] === 'string') return payload[key] as string;
      }
    }
    return fallback;
  }

  private readonly errorMessageFeedback = coachingFeedback(undefined, this.errorMessage);
  private readonly invitationErrorMessageFeedback = coachingFeedback(undefined, this.invitationErrorMessage);
  private readonly invitationSuccessMessageFeedback = coachingFeedback(this.invitationSuccessMessage);
}
