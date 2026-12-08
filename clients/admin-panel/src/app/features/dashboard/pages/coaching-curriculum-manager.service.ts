import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { CurriculumManagementService } from '../../../core/services/curriculum-management.service';
import { CoachingCatalogAdminService, MappingFilter } from '../../../core/services/coaching-catalog-admin.service';

/** KM7 (01.11.2026): API contract of the single curriculum editor (Müfredat Yönetimi). Since ADR-003 A4b it is the curriculum service's. */
export type BulkKind = 'lessons' | 'units' | 'topics' | 'outcomes' | 'exams';
export type MappingStatus = 'pending' | 'approved' | 'rejected' | 'all';
export type MappingDecision = 'approve' | 'unapprove' | 'reject';
export type QualityIssue = 'noMinutes' | 'noOutcomes' | 'noYksScope' | 'inactiveParent' | 'pendingLinks';
/** Bulk status skips carry {id, kind}; link review skips carry {topicId, outcomeId}. */
export interface Skipped { id?: string; kind?: string; topicId?: string; outcomeId?: string; reason: string }
export interface BulkResult { changed: number; skipped: Skipped[] }
export interface BulkStatusRequest { kind: BulkKind; ids: string[]; active: boolean; includeDescendants: boolean; reason: string }
export interface MappingRow { topicId: string; topicPath: string; lessonName: string; examCode: string; outcomeId: string; outcomeCode: string; outcomeText: string;
  evidence: string; source: string; status: Exclude<MappingStatus, 'all'> | string; reviewedAt: string | null }
export interface MappingQuery { status?: MappingStatus; examCode?: string; lessonId?: string; source?: string; search?: string; page?: number; pageSize?: number }
export interface MappingKey { topicId: string; outcomeId: string }
export interface QualityCounts { [issue: string]: number }
export interface QualityReport { counts: QualityCounts; byLesson: { lessonId: string; lessonName: string; examCode: string; counts: QualityCounts }[];
  items: { topicId: string; topicPath: string; issue: QualityIssue | string }[]; totalCount?: number }
export interface QualityQuery { examCode?: string; lessonId?: string; issue?: QualityIssue | ''; page?: number; pageSize?: number }
/** The values the row showed travel with the new ones: a topic changed meanwhile is skipped, not overwritten. */
export interface TopicPatch { id: string; expectedMinutes: number | null; expectedYieldWeight: number; estimatedMinutes: number | null; yieldWeight: number }
export interface TopicPatchResult { changed: number; conflicts: { id: string; reason: string }[] }
export interface OutcomeTopic { topicId: string; topicPath: string; status?: string; isActive?: boolean }

/** Largest batch the bulk endpoints accept; bigger selections are sent in several requests. */
export const BULK_LIMIT = 500;
export const PATCH_LIMIT = 200;

/**
 * Müfredat Yönetimi's API surface. Link review, bulk status and outcome topics go through KM7a's shared
 * CoachingCatalogAdminService; the quality report and the inline topic edit are the curriculum service's (ADR-003 A4a).
 */
@Injectable({ providedIn: 'root' })
export class CoachingCurriculumManagerService {
  private readonly admin = inject(CoachingCatalogAdminService);
  private readonly curriculum = inject(CurriculumManagementService);

  bulkStatus(request: BulkStatusRequest): Observable<BulkResult> { return this.admin.bulkStatus(request); }
  patchTopics(items: TopicPatch[], reason: string): Observable<TopicPatchResult> {
    return this.curriculum.patchTopics(items, reason).pipe(map(r => ({ changed: r.changed, conflicts: r.skipped.map(x => ({ id: x.id, reason: x.reason })) })));
  }
  quality(query: QualityQuery): Observable<QualityReport> {
    return this.curriculum.quality(query).pipe(map(r => ({ counts: r.counts, byLesson: r.lessons.map(x => ({ ...x, examCode: x.examCode ?? '' })), items: r.items, totalCount: r.totalCount })));
  }
  qualityCsv(query: QualityQuery) { return this.curriculum.qualityCsv(query); }
  mappings(query: MappingQuery) { return this.admin.mappings(query as MappingFilter); }
  pendingCount() { return this.mappings({ status: 'pending', page: 1, pageSize: 1 }).pipe(map(r => r.totalCount)); }
  reviewMappings(items: MappingKey[], decision: MappingDecision, reason: string): Observable<BulkResult> { return this.admin.reviewMappings(items, decision, reason); }
  deleteMapping(key: MappingKey, reason: string) { return this.admin.deleteMapping(key.topicId, key.outcomeId, reason); }
  outcomeTopics(outcomeId: string): Observable<OutcomeTopic[]> { return this.admin.outcomeTopics(outcomeId); }
}

/** Splits a list into request-sized chunks. */
export function chunk<T>(rows: T[], size: number): T[][] {
  const out: T[][] = [];
  for (let i = 0; i < rows.length; i += size) out.push(rows.slice(i, i + size));
  return out;
}
