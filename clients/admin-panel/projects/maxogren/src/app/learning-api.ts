import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from '../environments/environment';

// ADR-004 L1.4–L1.6: what the maxöğren student app reads and writes (learning-service, api/learning/v1).
export type PackageRole = 'Lecture' | 'Summary' | 'AudioSummary' | 'Activity' | 'Game' | 'Practice' | 'TopicTest' | 'PastQuestions' | 'Document';
export type TopicStatus = 'NotStarted' | 'InProgress' | 'Completed';
export type AnswerOutcome = 'Empty' | 'Correct' | 'Wrong' | 'Partial' | 'Manual';

export type MasteryLevel = 'Mastered' | 'Developing' | 'Gap' | 'TooFew';
export interface OutcomeMastery { outcomeId: string; code: string; name: string; topicId: string | null; topicName: string; lessonName: string; answered: number; percent: number; level: MasteryLevel; lastAnsweredAt: string }
export interface TeacherAnswerCheck { score: number; max: number; needsManual: boolean; correct: boolean }
/** The student's own latest answer to a teacher's question, and the teacher's grade of an open-ended one. */
export interface MyTeacherAnswer {
  response: { parts?: Record<string, unknown> }; needsManual: boolean; correct: boolean; attempts: number; answeredAt: string;
  gradePercent: number | null; gradeNote: string | null; gradedAt: string | null;
}
export interface TeacherItem { contentId: string; versionNo: number; type: string; title: string; className: string }
export const REPORT_REASONS = ['Hatalı bilgi', 'Yanlış cevap anahtarı', 'Uygunsuz içerik', 'Açılmıyor', 'Diğer'] as const;
export interface Lesson { id: string; name: string; examCode: string | null; grade: number | null; topicCount: number }
export interface Catalog { hasAccess: boolean; exams: string[]; grades: number[]; lessons: Lesson[] }
export interface Topic { id: string; name: string; order: number; itemCount: number; estimatedMinutes: number | null }
export interface Unit { id: string; name: string; order: number; topics: Topic[] }
export interface LessonPage { lesson: Lesson; units: Unit[] }
export interface TopicItem {
  id: string; contentId: string; contentType: string; title: string; role: PackageRole; roleName: string; sortOrder: number;
  requiredForCompletion: boolean; estimatedMinutes: number | null;
}
export interface TopicSection { role: PackageRole; name: string; items: TopicItem[] }
export interface TopicPage { topicId: string; name: string; lessonId: string; lessonName: string; unitName: string; sections: TopicSection[] }
export interface MediaLink { assetId: string; kind: 'file' | 'hls' | 'sandbox'; url: string; mediaType: string; expiresAt: string }
export interface Delivery { contentId: string; versionNo: number; type: string; title: string; body: Record<string, unknown> }
export interface ItemDelivery { itemId: string; topicId: string; content: Delivery; media: MediaLink[]; answer?: MyTeacherAnswer | null }
export interface StudyRecord { itemId: string; positionSeconds: number | null; secondsSpent: number; completedAt: string | null }
export interface TopicProgress {
  topicId: string; status: TopicStatus; completedAt: string | null; bestScorePercent: number | null; lastScorePercent: number | null;
  itemsCompleted: number; itemsTotal: number; items: StudyRecord[];
}
export interface LessonProgressRow { topicId: string; status: TopicStatus; bestScorePercent: number | null }
export interface TestQuestion {
  index: number; contentId: string; versionNo: number; points: number | null; body: Record<string, unknown>; media: MediaLink[];
  response: { parts?: Record<string, unknown> } | null; flagged: boolean;
}
export interface TestSession {
  id: string; topicId: string; packageItemId: string; kind: string; status: 'InProgress' | 'Submitted'; startedAt: string;
  deadlineAt: string | null; questions: TestQuestion[];
}
export interface ResultQuestion {
  index: number; contentId: string; versionNo: number; outcome: AnswerOutcome; score: number; max: number;
  response: { parts?: Record<string, unknown> } | null; solution: Record<string, unknown> | null; flagged: boolean;
  /** 11.12.2026: the question's images, as in the test. */
  media?: MediaLink[];
}
export interface TestResult {
  id: string; topicId: string; kind: string; startedAt: string; submittedAt: string; score: number; max: number; percent: number;
  correct: number; wrong: number; empty: number; net: number; needsManual: boolean; questions: ResultQuestion[];
}
export interface TestHistoryRow { id: string; topicId: string; lessonId: string; kind: string; submittedAt: string; percent: number; correct: number; wrong: number; empty: number }
export interface LessonReport { lessonId: string; lessonName: string; topicsCompleted: number; topicsStarted: number; tests: number; averagePercent: number | null; studyMinutes: number }
export interface RecentTopic { topicId: string; lessonId: string; lastActivityAt: string }
export interface Report {
  topicsCompleted: number; topicsStarted: number; studyMinutes: number; tests: number; averagePercent: number | null;
  correct: number; wrong: number; empty: number; lessons: LessonReport[]; recentTests: TestHistoryRow[];
  /** 11.12.2026: topics in progress, last studied first. */
  recentTopics?: RecentTopic[];
}
export interface Favorite { id: string; kind: 'Topic' | 'Item'; targetId: string; createdAt: string }
export interface Note { id: string; itemId: string; topicId: string; text: string; atSeconds: number | null; createdAt: string; updatedAt: string | null }
export interface FlaggedQuestion { sessionId: string; index: number; contentId: string; versionNo: number; topicId: string; outcome: AnswerOutcome; answeredAt: string | null }

export type RecipientStatus = 'Assigned' | 'Submitted' | 'Graded';
export interface StudentClass { id: string; name: string; joinedAt: string }
export interface MyAssignmentRow {
  id: string; title: string; className: string; availableFrom: string | null; dueAt: string; allowLate: boolean; status: RecipientStatus;
  submittedAt: string | null; late: boolean; percent: number | null; needsGrading: boolean; items: number; itemsDone: number; isOpen: boolean;
}
export interface MyAssignmentItem {
  id: string; packageItemId: string; topicId: string; contentType: string; title: string; role: PackageRole; roleName: string; isTest: boolean;
  done: boolean; sessionId: string | null; percent: number | null;
}
export interface MyAssignment { assignment: MyAssignmentRow; instructions: string | null; teacherNote: string | null; items: MyAssignmentItem[] }

@Injectable({ providedIn: 'root' })
export class LearningApi {
  private readonly http = inject(HttpClient);
  private readonly root = `${environment.apiUrl}/learning/v1`;

  // ADR-004 L5.2: "Bana göre soru çöz".
  adaptiveTest(topicId: string): Observable<TestSession> { return this.http.post<TestSession>(`${this.root}/topics/${topicId}/adaptive-test`, null); }
  // ADR-004 L5.1: outcome mastery and "Eksiklerim".
  mastery(): Observable<OutcomeMastery[]> { return this.http.get<OutcomeMastery[]>(`${this.root}/mastery`); }
  // ADR-004 L4.3: "Öğretmeninden" and "Bildir".
  teacherItems(topicId: string): Observable<TeacherItem[]> { return this.http.get<TeacherItem[]>(`${this.root}/topics/${topicId}/teacher-items`); }
  teacherItem(topicId: string, contentId: string): Observable<ItemDelivery> {
    return this.http.get<{ topicId: string; content: Delivery; media: MediaLink[]; answer?: MyTeacherAnswer | null }>(`${this.root}/topics/${topicId}/teacher-items/${contentId}`)
      .pipe(map(r => ({ itemId: r.content.contentId, topicId: r.topicId, content: r.content, media: r.media, answer: r.answer ?? null })));
  }
  /** Checks an answer to a teacher's question (scored on the server; the teacher sees it, mastery does not count it). */
  checkTeacherAnswer(topicId: string, contentId: string, parts: Record<string, unknown>): Observable<TeacherAnswerCheck> {
    return this.http.post<TeacherAnswerCheck>(`${this.root}/topics/${topicId}/teacher-items/${contentId}/check`, { response: { parts } });
  }
  reportContent(contentId: string, versionNo: number, reason: string, note: string): Observable<{ id: string }> {
    return this.http.post<{ id: string }>(`${this.root}/reports`, { contentId, versionNo, reason, note: note || null });
  }
  catalog(): Observable<Catalog> { return this.http.get<Catalog>(`${this.root}/catalog`); }
  lesson(id: string): Observable<LessonPage> { return this.http.get<LessonPage>(`${this.root}/lessons/${id}`); }
  lessonProgress(id: string): Observable<LessonProgressRow[]> { return this.http.get<LessonProgressRow[]>(`${this.root}/lessons/${id}/progress`); }
  topic(id: string): Observable<TopicPage> { return this.http.get<TopicPage>(`${this.root}/topics/${id}`); }
  topicProgress(id: string): Observable<TopicProgress> { return this.http.get<TopicProgress>(`${this.root}/topics/${id}/progress`); }
  item(id: string): Observable<ItemDelivery> { return this.http.get<ItemDelivery>(`${this.root}/items/${id}`); }
  study(id: string, positionSeconds: number | null, secondsSpent: number, completed: boolean): Observable<StudyRecord> {
    return this.http.post<StudyRecord>(`${this.root}/items/${id}/study`, { positionSeconds, secondsSpent, completed });
  }
  rate(id: string, stars: number): Observable<void> { return this.http.put<void>(`${this.root}/items/${id}/rating`, { stars }); }
  startTest(itemId: string): Observable<TestSession> { return this.http.post<TestSession>(`${this.root}/items/${itemId}/tests`, null); }
  test(id: string): Observable<TestSession> { return this.http.get<TestSession>(`${this.root}/tests/${id}`); }
  answer(id: string, index: number, body: { response?: unknown; durationMs?: number | null; flagged?: boolean }): Observable<void> {
    return this.http.put<void>(`${this.root}/tests/${id}/answers/${index}`, body);
  }
  submit(id: string): Observable<TestResult> { return this.http.post<TestResult>(`${this.root}/tests/${id}/submit`, null); }
  result(id: string): Observable<TestResult> { return this.http.get<TestResult>(`${this.root}/tests/${id}/result`); }
  history(topicId?: string): Observable<TestHistoryRow[]> {
    return this.http.get<TestHistoryRow[]>(`${this.root}/tests`, { params: topicId ? new HttpParams().set('topicId', topicId) : undefined });
  }
  report(): Observable<Report> { return this.http.get<Report>(`${this.root}/reports`); }
  /** 11.12.2026: what the student studies for (null until chosen). */
  goal(): Observable<{ stage: string | null }> { return this.http.get<{ stage: string | null }>(`${this.root}/goal`); }
  setGoal(stage: string): Observable<void> { return this.http.put<void>(`${this.root}/goal`, { stage }); }
  favorites(): Observable<Favorite[]> { return this.http.get<Favorite[]>(`${this.root}/favorites`); }
  addFavorite(kind: 'Topic' | 'Item', targetId: string): Observable<Favorite> { return this.http.post<Favorite>(`${this.root}/favorites`, { kind, targetId }); }
  removeFavorite(id: string): Observable<void> { return this.http.delete<void>(`${this.root}/favorites/${id}`); }
  notes(filter: { itemId?: string; topicId?: string } = {}): Observable<Note[]> {
    let params = new HttpParams();
    if (filter.itemId) params = params.set('itemId', filter.itemId);
    if (filter.topicId) params = params.set('topicId', filter.topicId);
    return this.http.get<Note[]>(`${this.root}/notes`, { params });
  }
  addNote(itemId: string, text: string, atSeconds: number | null): Observable<Note> { return this.http.post<Note>(`${this.root}/notes`, { itemId, text, atSeconds }); }
  editNote(id: string, text: string, atSeconds: number | null): Observable<Note> { return this.http.put<Note>(`${this.root}/notes/${id}`, { text, atSeconds }); }
  removeNote(id: string): Observable<void> { return this.http.delete<void>(`${this.root}/notes/${id}`); }
  joinClass(code: string): Observable<StudentClass> { return this.http.post<StudentClass>(`${this.root}/classes/join`, { code }); }
  classes(): Observable<StudentClass[]> { return this.http.get<StudentClass[]>(`${this.root}/classes`); }
  assignments(): Observable<MyAssignmentRow[]> { return this.http.get<MyAssignmentRow[]>(`${this.root}/assignments`); }
  assignment(id: string): Observable<MyAssignment> { return this.http.get<MyAssignment>(`${this.root}/assignments/${id}`); }
  startAssignmentTest(id: string, itemId: string): Observable<TestSession> {
    return this.http.post<TestSession>(`${this.root}/assignments/${id}/items/${itemId}/tests`, null);
  }
  submitAssignment(id: string): Observable<MyAssignmentRow> { return this.http.post<MyAssignmentRow>(`${this.root}/assignments/${id}/submit`, null); }
  exportData(): Observable<Blob> { return this.http.get(`${this.root}/me/export`, { responseType: 'blob' }); }
  flagged(): Observable<FlaggedQuestion[]> { return this.http.get<FlaggedQuestion[]>(`${this.root}/flagged`); }
}

/** "LGS · 8. sınıf" style label of a lesson's exam and grade. */
export function lessonLabel(lesson: { examCode: string | null; grade: number | null }): string {
  return [lesson.examCode, lesson.grade ? `${lesson.grade}. sınıf` : null].filter(Boolean).join(' · ');
}

/** "%86" (the percent sign first, as Turkish writes it). */
export function percentText(value: number | null | undefined): string {
  return value === null || value === undefined ? '—' : `%${Math.round(value).toLocaleString('tr-TR')}`;
}

/** "12 dk" or "1 sa 5 dk". */
export function minutesText(minutes: number | null | undefined): string {
  if (minutes === null || minutes === undefined || Number.isNaN(minutes)) return '—';
  if (minutes <= 0) return '0 dk';
  const hours = Math.floor(minutes / 60);
  return hours ? `${hours} sa${minutes % 60 ? ` ${minutes % 60} dk` : ''}` : `${minutes} dk`;
}

/** The colour family of a lesson's chip and tile (eduivme lesson tags). */
export type LessonTone = 'math' | 'turkish' | 'science' | 'history' | 'violet';
export function lessonTone(name: string): LessonTone {
  const n = name.toLocaleLowerCase('tr-TR');
  if (/matemati|geometri|sayısal/.test(n)) return 'math';
  if (/türkçe|edebiyat|dil |ingilizce|almanca|yds|ydt|yökdil|paragraf/.test(n)) return 'turkish';
  if (/fen|fizik|kimya|biyoloji/.test(n)) return 'science';
  if (/tarih|inkılap|coğrafya|felsefe|din |sosyal/.test(n)) return 'history';
  return 'violet';
}

/** Test roles start a test from the topic page; the others open as content. */
export const TEST_ROLES: readonly PackageRole[] = ['Practice', 'TopicTest', 'PastQuestions'];

/** "Bugün son gün", "Yarın son gün", "3 gün", or "Süresi geçti". */
export function dueText(dueAt: string, now = Date.now()): { text: string; urgent: boolean } {
  const day = 86_400_000;
  const start = new Date(now); start.setHours(0, 0, 0, 0);
  const due = new Date(dueAt); const dueDay = new Date(due); dueDay.setHours(0, 0, 0, 0);
  const days = Math.round((dueDay.getTime() - start.getTime()) / day);
  if (due.getTime() < now) return { text: 'Süresi geçti', urgent: true };
  if (days <= 0) return { text: 'Bugün son gün', urgent: true };
  if (days === 1) return { text: 'Yarın son gün', urgent: true };
  return { text: `${days} gün`, urgent: false };
}
