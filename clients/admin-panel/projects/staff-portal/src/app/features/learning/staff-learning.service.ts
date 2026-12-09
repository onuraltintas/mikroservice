import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

// ADR-004 L2.3: maxöğren classes and assignments for teachers, kurs and kurum staff (learning-service, api/learning/v1/teacher).
export type AssignmentStatus = 'Draft' | 'Published' | 'Closed';
export type RecipientStatus = 'Assigned' | 'Submitted' | 'Graded';

export interface LearningClassView { id: string; name: string; code: string; memberCount: number; createdAt: string; archivedAt: string | null }
export interface LearningMember { studentId: string; displayName: string; joinedAt: string }
export interface LearningLessonInfo { id: string; name: string; examCode: string | null; grade: number | null; isActive: boolean }
export interface TeacherTopicItem { id: string; contentId: string; contentType: string; title: string; role: string; roleName: string }
export interface TeacherTopic { id: string; name: string; unitName: string; items: TeacherTopicItem[] }
export interface TeacherLesson { lesson: LearningLessonInfo; topics: TeacherTopic[] }
export interface AssignmentItemView { id: string; order: number; packageItemId: string; topicId: string; contentId: string; contentType: string; title: string; role: string; roleName: string; isTest: boolean }
export interface AssignmentView {
  id: string; classId: string; className: string; title: string; instructions: string | null; availableFrom: string | null; dueAt: string;
  allowLate: boolean; allMembers: boolean; status: AssignmentStatus; createdAt: string; publishedAt: string | null; items: AssignmentItemView[];
  recipients: number; submitted: number; needsGrading: number;
}
export interface AssignmentRequest {
  classId: string; title: string; instructions: string | null; availableFrom: string | null; dueAt: string; allowLate: boolean;
  packageItemIds: string[]; studentIds: string[] | null;
}
export interface RecipientRow {
  studentId: string; displayName: string; status: RecipientStatus; submittedAt: string | null; late: boolean; score: number | null; max: number | null;
  percent: number | null; needsGrading: boolean; teacherNote: string | null; itemsDone: number;
}
export interface AssignmentReport { assignment: AssignmentView; students: RecipientRow[]; averagePercent: number | null }
export interface GradingAnswer { sessionId: string; index: number; contentId: string; versionNo: number; outcome: string; score: number; max: number; responseJson: string | null }
export interface StudentWork { student: RecipientRow; answers: GradingAnswer[] }

/** ADR-004 L3.3: the teacher's (or kurum's) maxöğren seats; required is false where billing is off. */
export interface SeatStudent { studentId: string; name: string; hasSeat: boolean; covered: boolean; holdsPlaceUntil: string | null }
export interface TeacherSeats { required: boolean; owner: string | null; planName: string | null; endsAt: string | null; capacity: number; used: number; waiting: number; students: SeatStudent[] }
export interface SeatChange { done: boolean; code: string; message: string; seats: TeacherSeats }
export interface ClassSeatsResult { given: number; alreadyHad: number; refused: number; message: string; seats: TeacherSeats }

export interface InstitutionAiSetting { institutionId: string; name: string; studentTextToCloud: boolean; updatedAt: string | null }
export interface InstitutionAiSettings { enabled: boolean; institutions: InstitutionAiSetting[] }

@Injectable({ providedIn: 'root' })
export class StaffLearningService {
  private readonly http = inject(HttpClient);
  private readonly root = `${environment.apiUrl}/learning/v1/teacher`;

  /** ADR-005 A4: where the students' text goes, per kurum the user administers (read only). */
  aiSetting(): Observable<InstitutionAiSettings> { return this.http.get<InstitutionAiSettings>(`${this.root}/ai-setting`); }
  seats(): Observable<TeacherSeats> { return this.http.get<TeacherSeats>(`${this.root}/seats`); }
  giveSeat(studentId: string): Observable<SeatChange> { return this.http.post<SeatChange>(`${this.root}/seats/${studentId}`, null); }
  takeSeat(studentId: string): Observable<SeatChange> { return this.http.delete<SeatChange>(`${this.root}/seats/${studentId}`); }
  seatClass(classId: string): Observable<ClassSeatsResult> { return this.http.post<ClassSeatsResult>(`${this.root}/classes/${classId}/seats`, null); }
  classes(): Observable<LearningClassView[]> { return this.http.get<LearningClassView[]>(`${this.root}/classes`); }
  createClass(name: string): Observable<LearningClassView> { return this.http.post<LearningClassView>(`${this.root}/classes`, { name }); }
  newCode(id: string): Observable<LearningClassView> { return this.http.post<LearningClassView>(`${this.root}/classes/${id}/code`, null); }
  archive(id: string): Observable<void> { return this.http.delete<void>(`${this.root}/classes/${id}`); }
  members(id: string): Observable<LearningMember[]> { return this.http.get<LearningMember[]>(`${this.root}/classes/${id}/members`); }
  removeMember(id: string, studentId: string): Observable<void> { return this.http.delete<void>(`${this.root}/classes/${id}/members/${studentId}`); }
  lessons(): Observable<LearningLessonInfo[]> { return this.http.get<LearningLessonInfo[]>(`${this.root}/lessons`); }
  lesson(id: string): Observable<TeacherLesson> { return this.http.get<TeacherLesson>(`${this.root}/lessons/${id}`); }
  assignments(classId: string): Observable<AssignmentView[]> {
    return this.http.get<AssignmentView[]>(`${this.root}/assignments`, { params: new HttpParams().set('classId', classId) });
  }
  create(request: AssignmentRequest): Observable<AssignmentView> { return this.http.post<AssignmentView>(`${this.root}/assignments`, request); }
  publish(id: string): Observable<AssignmentView> { return this.http.post<AssignmentView>(`${this.root}/assignments/${id}/publish`, null); }
  close(id: string): Observable<AssignmentView> { return this.http.post<AssignmentView>(`${this.root}/assignments/${id}/close`, null); }
  report(id: string): Observable<AssignmentReport> { return this.http.get<AssignmentReport>(`${this.root}/assignments/${id}/report`); }
  work(id: string, studentId: string): Observable<StudentWork> { return this.http.get<StudentWork>(`${this.root}/assignments/${id}/students/${studentId}`); }
  grade(id: string, studentId: string, answers: { sessionId: string; index: number; score: number }[], note: string | null): Observable<RecipientRow> {
    return this.http.post<RecipientRow>(`${this.root}/assignments/${id}/students/${studentId}/grade`, { answers, note });
  }
}

/** Whether the signed-in staff token may give maxöğren assignments (Permissions.Learning.Teach, or the system admin). */
export function canTeachLearning(token: string): boolean {
  try {
    const binary = atob(token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/'));
    const claims = JSON.parse(new TextDecoder().decode(Uint8Array.from(binary, c => c.charCodeAt(0)))) as Record<string, unknown>;
    const list = (value: unknown) => ([] as unknown[]).concat(value ?? []);
    return list(claims['permission']).includes('Permissions.Learning.Teach') || list(claims['role']).includes('SystemAdmin');
  } catch {
    return false;
  }
}
