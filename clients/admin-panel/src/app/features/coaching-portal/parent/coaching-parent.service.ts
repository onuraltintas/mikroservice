import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from '../../../../environments/environment';
import { CoachingSubscriptionAccess } from '../../../core/services/coaching-management.service';
import { CoachingSession, ExamResult, StudentAssignment, StudentProgressSummary } from '../../../core/services/coaching-portal.service';
import { ParentAdherenceWeek, ParentCoachingWeek, ParentLearningOverview, ParentLinkProduct, ParentSpeedReadingOverview, ParentWeeklyReview, ParentPlanWeek } from './parent-model';

export type ParentRelationship = 'Mother' | 'Father' | 'Guardian';

/** A parent–student link as both sides see it (roadmap Y7). */
export interface ParentLink {
  id: string;
  parentUserId: string;
  parentName: string;
  studentUserId: string;
  studentName: string;
  relationship: ParentRelationship | 'Other';
  status: 'Pending' | 'Verified';
  requestedAt: string;
  verifiedAt?: string | null;
  /** Identity V1: always Coaching then SpeedReading. Missing on an older Identity. */
  products?: ParentLinkProduct[];
}

/** The weekly summary e-mail choice (notification category `ParentSummary`). */
export interface ParentWeeklyEmail { inApp: boolean; email: boolean; sms: boolean; whatsApp: boolean }

/** A notice about the child's assignments (notification categories ParentAssignment…): new, graded or overdue. */
export interface ParentAssignmentAlert { category: string; label: string; inApp: boolean; email: boolean }

export interface ParentLinkCode { code: string; expiresAt: string }
/** E4 #21: an unused, unexpired code; only its dates (the code itself is shown only when it is created). */
export interface ParentLinkCodeStatus { createdAt: string; expiresAt: string;
  /** E4 review: the newest unused code's week is over (missing on an older API: open). */
  expired?: boolean }

export interface ParentChildPage<T> { items: T[]; totalCount?: number }

export interface ParentFeeAccount {
  totalAmount?: number; paidAmount?: number; balance: number; overdueAmount: number;
  agreements: { id: string; title: string; totalAmount: number; balance?: number; status?: string }[];
}

/** Parent panel and the student's parent-link screen. The API decides who may read what. */
@Injectable({ providedIn: 'root' })
export class CoachingParentService {
  private readonly http = inject(HttpClient);
  private readonly api = environment.apiUrl;
  private readonly links = `${environment.apiUrl}/users/me/parent-links`;

  getLinks(): Observable<ParentLink[]> { return this.http.get<ParentLink[]>(this.links); }
  requestLink(code: string, relationship: ParentRelationship): Observable<ParentLink> {
    return this.http.post<ParentLink>(this.links, { code: code.trim().toUpperCase(), relationship });
  }
  approveLink(id: string): Observable<void> { return this.http.post<void>(`${this.links}/${encodeURIComponent(id)}/approve`, {}); }
  revokeLink(id: string): Observable<void> { return this.http.post<void>(`${this.links}/${encodeURIComponent(id)}/revoke`, {}); }
  createCode(): Observable<ParentLinkCode> { return this.http.post<ParentLinkCode>(`${this.api}/users/me/parent-link-codes`, {}); }
  /** E4 #21: the active code (204 → null); a new code replaces it. */
  getActiveCode(): Observable<ParentLinkCodeStatus | null> {
    return this.http.get<ParentLinkCodeStatus | null>(`${this.api}/users/me/parent-link-codes/active`).pipe(map(r => r ?? null));
  }

  getProgress(studentId: string): Observable<StudentProgressSummary> {
    return this.http.get<StudentProgressSummary>(`${this.api}/reports/student/${encodeURIComponent(studentId)}/progress`);
  }
  getExams(studentId: string): Observable<ParentChildPage<ExamResult>> { return this.page<ExamResult>(`exams/student/${encodeURIComponent(studentId)}`); }
  getAssignments(studentId: string, page = 1): Observable<ParentChildPage<StudentAssignment>> { return this.page<StudentAssignment>(`assignments/student/${encodeURIComponent(studentId)}`, page); }
  getSessions(studentId: string, page = 1): Observable<ParentChildPage<CoachingSession>> { return this.page<CoachingSession>(`sessions/student/${encodeURIComponent(studentId)}`, page); }

  // V4: parent-only reads. Coaching V3 adds these three under api/coaching/parents/me/children/{id}; the envelope may be
  // bare or { data }, so both are accepted. getWeeklyReview is a proposed endpoint — rewire here if V3 names it differently.
  getCoachingWeek(studentId: string): Observable<ParentCoachingWeek> { return this.http.get<unknown>(`${this.parentChild(studentId)}/week`).pipe(map(unwrap<ParentCoachingWeek>)); }
  /** The child's active plan in one week (a Monday, else this week); read-only (live test 16.11.2026, #49). */
  getPlanWeek(studentId: string, weekStart?: string): Observable<ParentPlanWeek> {
    return this.http.get<unknown>(`${this.parentChild(studentId)}/plan`, { params: weekStart ? new HttpParams().set('weekStart', weekStart) : new HttpParams() })
      .pipe(map(unwrap<ParentPlanWeek>));
  }
  getAdherence(studentId: string, weeks = 8): Observable<ParentAdherenceWeek[]> {
    return this.http.get<unknown>(`${this.parentChild(studentId)}/adherence`, { params: new HttpParams().set('weeks', weeks) }).pipe(map(r => unwrap<ParentAdherenceWeek[]>(r) ?? []));
  }
  getWeeklyReview(studentId: string): Observable<ParentWeeklyReview | null> {
    return this.http.get<unknown>(`${this.parentChild(studentId)}/weekly-review`).pipe(map(r => unwrap<ParentWeeklyReview | null>(r) ?? null));
  }
  /** Speed reading V2: one overview per child; Identity decides on every call whether the parent may read it. */
  getSpeedReadingOverview(studentId: string): Observable<ParentSpeedReadingOverview> {
    return this.http.get<unknown>(`${this.api}/speed-reading/parents/me/children/${encodeURIComponent(studentId)}/overview`).pipe(map(unwrap<ParentSpeedReadingOverview>));
  }

  /** ADR-004 L2.4: the child's maxöğren; Identity decides on every call whether the parent may read it. */
  getLearningOverview(studentId: string): Observable<ParentLearningOverview> {
    return this.http.get<unknown>(`${this.api}/learning/v1/parents/me/children/${encodeURIComponent(studentId)}/overview`).pipe(map(unwrap<ParentLearningOverview>));
  }

  /** Live test 19.11.2026 (A15): the child's Hızlı Okuma subscription, as the Koçluk tab shows Koçluk's. */
  getSpeedReadingSubscription(studentId: string): Observable<ParentSpeedReadingSubscription> {
    return this.http.get<unknown>(`${this.api}/speed-reading/parents/me/children/${encodeURIComponent(studentId)}/subscription`)
      .pipe(map(unwrap<ParentSpeedReadingSubscription>));
  }

  /** The weekly summary e-mail lives in the notification preferences (category ParentSummary). */
  getWeeklyEmail(): Observable<ParentWeeklyEmail | null> {
    return this.http.get<{ data: (Partial<ParentWeeklyEmail> & { category: string })[] }>(`${this.api}/notifications/preferences`).pipe(map(r => {
      const row = r.data?.find(x => x.category === WEEKLY_SUMMARY);
      return row ? { inApp: !!row.inApp, email: !!row.email, sms: !!row.sms, whatsApp: !!row.whatsApp } : null;
    }));
  }
  setWeeklyEmail(choice: ParentWeeklyEmail): Observable<ParentWeeklyEmail | null> {
    return this.http.put<{ data: (Partial<ParentWeeklyEmail> & { category: string })[] }>(`${this.api}/notifications/preferences`,
      { preferences: [{ category: WEEKLY_SUMMARY, inApp: choice.inApp, email: choice.email, sms: choice.sms, whatsApp: choice.whatsApp }] })
      .pipe(map(r => { const row = r.data?.find(x => x.category === WEEKLY_SUMMARY);
        return row ? { inApp: !!row.inApp, email: !!row.email, sms: !!row.sms, whatsApp: !!row.whatsApp } : null; }));
  }
  /** The assignment notices; empty on an older notification service. */
  getAssignmentAlerts(): Observable<ParentAssignmentAlert[]> {
    return this.http.get<{ data: ParentAssignmentAlert[] }>(`${this.api}/notifications/preferences`).pipe(map(r => assignmentAlerts(r.data)));
  }
  setAssignmentAlert(alert: ParentAssignmentAlert): Observable<ParentAssignmentAlert[]> {
    return this.http.put<{ data: ParentAssignmentAlert[] }>(`${this.api}/notifications/preferences`,
      { preferences: [{ category: alert.category, inApp: alert.inApp, email: alert.email }] }).pipe(map(r => assignmentAlerts(r.data)));
  }
  getFees(studentId: string): Observable<ParentFeeAccount> {
    return this.http.get<{ data: ParentFeeAccount }>(`${this.api}/coaching/finance/children/${encodeURIComponent(studentId)}`).pipe(map(r => r.data));
  }
  getAccess(studentId: string): Observable<CoachingSubscriptionAccess> {
    return this.http.get<{ data: CoachingSubscriptionAccess }>(`${this.child(studentId)}/access`).pipe(map(r => r.data));
  }
  private parentChild(studentId: string): string { return `${this.api}/coaching/parents/me/children/${encodeURIComponent(studentId)}`; }
  private child(studentId: string): string { return `${this.api}/coaching/subscriptions/children/${encodeURIComponent(studentId)}`; }
  private page<T>(path: string, page = 1): Observable<ParentChildPage<T>> {
    return this.http.get<ParentChildPage<T>>(`${this.api}/${path}`, { params: new HttpParams().set('pageNumber', page).set('pageSize', PARENT_PAGE_SIZE) });
  }
}

export const PARENT_PAGE_SIZE = 10;
const WEEKLY_SUMMARY = 'ParentSummary';
function assignmentAlerts(rows: ParentAssignmentAlert[] | null | undefined): ParentAssignmentAlert[] {
  return (rows ?? []).filter(x => x.category.startsWith('ParentAssignment') || x.category === 'ParentAnnouncement')
    .map(x => ({ category: x.category, label: x.label, inApp: !!x.inApp, email: !!x.email }));
}
function unwrap<T>(response: unknown): T {
  return (response && typeof response === 'object' && !Array.isArray(response) && 'data' in response ? (response as { data: T }).data : response) as T;
}

export interface ParentSpeedReadingSubscription {
  requireSubscription: boolean;
  hasAccess: boolean;
  accessUntil: string | null;
  known: boolean;
}
