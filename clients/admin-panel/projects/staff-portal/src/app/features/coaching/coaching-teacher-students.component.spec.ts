import { ToasterService } from '../../../../../../src/app/core/services/toaster.service';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CoachingTeacherStudentsComponent } from './coaching-teacher-students.component';

describe('CoachingTeacherStudentsComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [CoachingTeacherStudentsComponent],
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting()]
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => { http.match(request => request.url.endsWith('/motivation')); http.verify(); });

  it('lets a Coaching teacher invite a student and reports the product-specific result', () => {
    const fixture = TestBed.createComponent(CoachingTeacherStudentsComponent);
    fixture.detectChanges();
    http.expectOne('/api/coaching/teachers/me/students?pageNumber=1&pageSize=25').flush({
      items: [], pageNumber: 1, pageSize: 25, totalCount: 0, totalPages: 1
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="teacher-student-invite-email"]')).toBeTruthy();

    fixture.nativeElement.querySelector('[data-testid="toggle-pending-invitations"]').click();
    fixture.detectChanges();
    http.expectOne('/api/coaching/invitations/sent-pending').flush([]);

    fixture.componentInstance.studentInviteEmail = 'student@example.test';
    fixture.componentInstance.sendStudentInvitation();
    http.expectOne('/api/coaching/teachers/invite-student').flush({ invitationId: 'coaching-invitation-1' });
    fixture.detectChanges();
    http.expectOne('/api/coaching/invitations/sent-pending').flush([{
      invitationId: 'coaching-invitation-1',
      email: 'student@example.test',
      role: 'StudentToTeacher',
      createdAt: '2026-09-29T10:00:00Z',
      expiresAt: '2026-10-06T10:00:00Z',
    }]);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Koçluk öğrenci daveti gönderildi');
    expect(fixture.nativeElement.textContent).toContain('student@example.test');
  });

  it('shows the teacher-scoped roster with grade and institution context', () => {
    const fixture = TestBed.createComponent(CoachingTeacherStudentsComponent);
    fixture.detectChanges();
    http.expectOne('/api/coaching/teachers/me/students?pageNumber=1&pageSize=25').flush({
      items: [{
        userId: 'student-1',
        firstName: 'Ayşe',
        lastName: 'Yılmaz',
        fullName: 'Ayşe Yılmaz',
        gradeLevel: 8,
        institutionName: 'Atatürk Ortaokulu',
        subject: 'Matematik',
        assignmentStartDate: '2026-09-01T00:00:00Z'
      }],
      pageNumber: 1,
      pageSize: 25,
      totalCount: 1,
      totalPages: 1
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Ayşe Yılmaz');
    expect(fixture.nativeElement.textContent).toContain('Atatürk Ortaokulu');
    expect(fixture.nativeElement.textContent).toContain('8. sınıf');
    expect(fixture.nativeElement.textContent).toContain('1 Eyl 2026');
  });

  it('retries a failed roster request from the visible error state', () => {
    const fixture = TestBed.createComponent(CoachingTeacherStudentsComponent);
    fixture.detectChanges();
    http.expectOne('/api/coaching/teachers/me/students?pageNumber=1&pageSize=25').flush({}, {
      status: 500,
      statusText: 'Server Error'
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Öğrenci listesi yüklenemedi');
    const retryButton = fixture.nativeElement.querySelector('button[data-testid="retry-roster"]') as HTMLButtonElement;
    retryButton.click();
    fixture.detectChanges();
    http.expectOne('/api/coaching/teachers/me/students?pageNumber=1&pageSize=25').flush({
      items: [], pageNumber: 1, pageSize: 25, totalCount: 0, totalPages: 1
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Öğrenci bulunamadı');
  });

  it('refreshes the teacher roster after an invited student accepts', () => {
    const fixture = TestBed.createComponent(CoachingTeacherStudentsComponent);
    fixture.detectChanges();
    http.expectOne('/api/coaching/teachers/me/students?pageNumber=1&pageSize=25').flush({
      items: [], pageNumber: 1, pageSize: 25, totalCount: 0, totalPages: 1
    });
    fixture.detectChanges();

    const refreshButton = fixture.nativeElement.querySelector('[data-testid="refresh-student-roster"]') as HTMLButtonElement | null;
    expect(refreshButton).toBeTruthy();
    if (!refreshButton) return;
    refreshButton.click();
    fixture.detectChanges();
    http.expectOne('/api/coaching/teachers/me/students?pageNumber=1&pageSize=25').flush({
      items: [{
        userId: 'accepted-student',
        firstName: 'Deniz',
        lastName: 'Kaya',
        fullName: 'Deniz Kaya',
        assignmentStartDate: '2026-09-29T00:00:00Z'
      }],
      pageNumber: 1, pageSize: 25, totalCount: 1, totalPages: 1
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Deniz Kaya');
  });

  it('pages through the roster and resets to the first page when searching', () => {
    const fixture = TestBed.createComponent(CoachingTeacherStudentsComponent);
    fixture.detectChanges();
    http.expectOne('/api/coaching/teachers/me/students?pageNumber=1&pageSize=25').flush({
      items: [], pageNumber: 1, pageSize: 25, totalCount: 30, totalPages: 2
    });

    fixture.componentInstance.nextPage();
    http.expectOne('/api/coaching/teachers/me/students?pageNumber=2&pageSize=25').flush({
      items: [], pageNumber: 2, pageSize: 25, totalCount: 30, totalPages: 2
    });
    fixture.componentInstance.setSearchTerm('  Ayşe  ');
    const searchRequest = http.expectOne('/api/coaching/teachers/me/students?pageNumber=1&pageSize=25&searchTerm=Ay%C5%9Fe');
    searchRequest.flush({
      items: [{
        userId: 'student-2',
        firstName: 'Ayşe',
        lastName: 'Demir',
        fullName: 'Ayşe Demir',
        assignmentStartDate: '2026-09-02T00:00:00Z'
      }],
      pageNumber: 1,
      pageSize: 25,
      totalCount: 1,
      totalPages: 1
    });
    fixture.detectChanges();

    expect(fixture.componentInstance.pageNumber()).toBe(1);
    expect(fixture.nativeElement.textContent).toContain('Ayşe Demir');
  });

  it('filters students by grade and returns to the first page', () => {
    const fixture = TestBed.createComponent(CoachingTeacherStudentsComponent);
    fixture.detectChanges();
    http.expectOne('/api/coaching/teachers/me/students?pageNumber=1&pageSize=25').flush({
      items: [], pageNumber: 1, pageSize: 25, totalCount: 30, totalPages: 2
    });

    fixture.componentInstance.nextPage();
    http.expectOne('/api/coaching/teachers/me/students?pageNumber=2&pageSize=25').flush({
      items: [], pageNumber: 2, pageSize: 25, totalCount: 30, totalPages: 2
    });

    fixture.componentInstance.setGradeLevel(8);
    const gradeRequest = http.expectOne('/api/coaching/teachers/me/students?pageNumber=1&pageSize=25&gradeLevel=8');
    gradeRequest.flush({ items: [], pageNumber: 1, pageSize: 25, totalCount: 0, totalPages: 1 });
    fixture.detectChanges();

    expect(fixture.componentInstance.pageNumber()).toBe(1);
    expect(fixture.componentInstance.gradeLevelFilter()).toBe(8);
  });

  it('ignores an older request when a newer search response arrives first', () => {
    const fixture = TestBed.createComponent(CoachingTeacherStudentsComponent);
    fixture.detectChanges();
    const initialRequest = http.expectOne('/api/coaching/teachers/me/students?pageNumber=1&pageSize=25');
    fixture.componentInstance.setSearchTerm('Ayşe');
    const searchRequest = http.expectOne('/api/coaching/teachers/me/students?pageNumber=1&pageSize=25&searchTerm=Ay%C5%9Fe');
    searchRequest.flush({
      items: [{
        userId: 'new-result',
        firstName: 'Ayşe',
        lastName: 'Demir',
        fullName: 'Ayşe Demir',
        assignmentStartDate: '2026-09-02T00:00:00Z'
      }],
      pageNumber: 1, pageSize: 25, totalCount: 1, totalPages: 1
    });
    initialRequest.flush({
      items: [{
        userId: 'old-result',
        firstName: 'Mehmet',
        lastName: 'Kaya',
        fullName: 'Mehmet Kaya',
        assignmentStartDate: '2026-09-01T00:00:00Z'
      }],
      pageNumber: 1, pageSize: 25, totalCount: 1, totalPages: 1
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Ayşe Demir');
    expect(fixture.nativeElement.textContent).not.toContain('Mehmet Kaya');
  });

  it('opens the selected student report and returns to the same roster', async () => {
    const fixture = TestBed.createComponent(CoachingTeacherStudentsComponent);
    fixture.detectChanges();
    http.expectOne('/api/coaching/teachers/me/students?pageNumber=1&pageSize=25').flush({
      items: [{
        userId: 'student-1',
        firstName: 'Ayşe',
        lastName: 'Yılmaz',
        fullName: 'Ayşe Yılmaz',
        assignmentStartDate: '2026-09-01T00:00:00Z'
      }],
      pageNumber: 1, pageSize: 25, totalCount: 1, totalPages: 1
    });
    fixture.detectChanges();

    const openButton = fixture.nativeElement.querySelector('button[data-testid="open-student-report"]') as HTMLButtonElement;
    openButton.click();
    fixture.detectChanges();
    http.expectOne('/api/reports/student/student-1/progress').flush({
      studentId: 'student-1', totalAssignments: 0, submittedAssignments: 0, gradedAssignments: 0,
      totalExams: 0, totalGoals: 0, completedGoals: 0, averageGoalProgress: 0,
      totalSessions: 0, upcomingSessions: 0, attendedSessions: 0
    });
    http.expectOne('/api/reports/student/student-1/history?pageNumber=1&pageSize=10&type=Assignments').flush({
      items: [], pageNumber: 1, pageSize: 10, totalCount: 0, totalPages: 1
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('öğrenci raporu');

    const backButton = fixture.nativeElement.querySelector('button[data-testid="back-to-roster"]') as HTMLButtonElement;
    backButton.click(); await vi.waitFor(()=>expect(fixture.componentInstance.selectedStudent()).toBeNull());
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Öğrencilerim');
    expect(fixture.nativeElement.textContent).toContain('Ayşe Yılmaz');
  });
});

beforeEach(() => { TestBed.overrideProvider(ToasterService, {useValue:{confirm:vi.fn().mockResolvedValue(true),success:vi.fn(),error:vi.fn(),info:vi.fn(),warning:vi.fn()}}); });
