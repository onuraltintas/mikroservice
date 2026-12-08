import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { CurriculumManagementService } from './curriculum-management.service';
import { environment } from '../../../environments/environment';

/** KM7 (01.11.2026): typed client for the catalog administration; since ADR-003 A4b every call goes to the curriculum service. */
export type LinkStatus = 'pending' | 'approved' | 'rejected';
export type LinkDecision = 'approve' | 'unapprove' | 'reject';
export interface BulkSkip { id: string; kind: string; reason: string }
export interface MappingRow {
  topicId: string; topicPath: string; lessonName: string; examCode: string | null; outcomeId: string; outcomeCode: string;
  outcomeText: string; evidence: string; source: string; status: LinkStatus; reviewedAt: string | null;
}
export interface MappingPage { items: MappingRow[]; totalCount: number }
export interface MappingKey { topicId: string; outcomeId: string }
export interface MappingSkip { topicId: string; outcomeId: string; reason: string }
export interface MappingFilter { status?: LinkStatus | 'all'; examCode?: string; lessonId?: string; source?: string; search?: string; page?: number; pageSize?: number }
export interface YksScope { scoreType: string; testCode: string; examCode: string; foreignLanguage: string | null; excludedOutcomeIds: string[] }
export interface YksTestCode { code: string; examCode: string; label: string }
export interface OutcomeSourceId { source: string; sourceId: string }
export interface OutcomeSource { outcomeId: string; sourceKind: string; sourceUrl: string | null; sourceIds: OutcomeSourceId[] }
export interface OutcomeTopic { topicId: string; topicPath: string; status: LinkStatus; isActive: boolean }
export interface UniversityProgram {
  id: string; universityName: string; name: string; programCode: string | null; facultyName: string | null; programType: string | null;
  scoreType: string | null; city: string | null; quota: number | null; placed: number | null; minimumScore: number | null; maximumScore: number | null;
  rank: number | null; year: number | null; catalogYear: number | null; isActive: boolean; source: string; sourceUrl: string | null; updatedAt: string | null;
}
export interface UniversityProgramDocument { fingerprint: string; data: UniversityProgram }
interface CurriculumProgram extends Omit<UniversityProgram, 'year' | 'updatedAt'> { scoreYear: number | null }
interface CurriculumPage { items: CurriculumProgram[]; total: number; page: number; pageSize: number }
interface CurriculumDocument { fingerprint: string; data: CurriculumProgram }
const program = (x: CurriculumProgram): UniversityProgram => ({ ...x, year: x.scoreYear, updatedAt: null });
const document = (x: CurriculumDocument): UniversityProgramDocument => ({ fingerprint: x.fingerprint, data: program(x.data) });
export interface UniversityProgramFilter { search?: string; scoreType?: string; city?: string; year?: number | null; active?: boolean | null; page?: number; pageSize?: number }
export interface UniversityProgramSave {
  reason: string; fingerprint?: string; name?: string; facultyName?: string | null; minimumScore?: number | null; maximumScore?: number | null;
  rank?: number | null; quota?: number | null; placed?: number | null; year?: number | null; isActive?: boolean;
  universityName?: string; programCode?: string | null; programType?: string | null; scoreType?: string; city?: string | null;
}
export interface Page<T> { items: T[]; totalCount: number; pageNumber: number; pageSize: number }

@Injectable({ providedIn: 'root' })
export class CoachingCatalogAdminService {
  private readonly http = inject(HttpClient);
  /** ADR-003 A4b: the curriculum is read and written only in the curriculum service. */
  private readonly curriculum = inject(CurriculumManagementService);

  bulkStatus(body: { kind: string; ids: string[]; active: boolean; includeDescendants: boolean; reason: string }): Observable<{ changed: number; skipped: BulkSkip[] }> {
    return this.curriculum.bulkStatus(body).pipe(map(r => ({ changed: r.changed, skipped: r.skipped.map(s => ({ id: s.id, kind: body.kind, reason: s.reason })) })));
  }
  mappings(filter: MappingFilter): Observable<MappingPage> {
    return this.curriculum.links(filter).pipe(map(r => ({ items: r.items.map(x => ({ ...x, status: x.status as LinkStatus })), totalCount: r.totalCount })));
  }
  mappingSources() { return this.curriculum.linkSources(); }
  reviewMappings(items: MappingKey[], decision: LinkDecision, reason: string): Observable<{ changed: number; skipped: MappingSkip[] }> {
    return this.curriculum.reviewLinks(items, decision, reason).pipe(map(r => ({
      changed: r.changed, skipped: r.skipped.map(s => ({ topicId: s.id, outcomeId: s.otherId ?? '', reason: s.reason }))
    })));
  }
  /** Links are never deleted: "remove" rejects the link (kept for the history, never used in planning). */
  deleteMapping(topicId: string, outcomeId: string, reason: string): Observable<{ deleted: boolean }> {
    return this.reviewMappings([{ topicId, outcomeId }], 'reject', reason).pipe(map(r => ({ deleted: r.changed > 0 })));
  }
  outcomeTopics(outcomeId: string): Observable<OutcomeTopic[]> {
    return this.curriculum.outcomeTopics(outcomeId).pipe(map(rows => rows.map(x => ({ ...x, status: x.status as LinkStatus }))));
  }
  outcomeSource(outcomeId: string): Observable<OutcomeSource> { return this.curriculum.outcomeSource(outcomeId); }
  saveOutcomeSource(outcomeId: string, body: { sourceUrl: string | null; sourceIds: OutcomeSourceId[]; reason: string }): Observable<OutcomeSource> {
    return this.curriculum.saveOutcomeSource(outcomeId, body);
  }
  yksTestCodes(): Observable<YksTestCode[]> { return this.curriculum.yksTestCodes(); }
  yksScopes(topicId: string): Observable<YksScope[]> { return this.curriculum.yksScopes(topicId); }
  saveYksScopes(topicId: string, scopes: YksScope[], reason: string): Observable<YksScope[]> { return this.curriculum.saveYksScopes(topicId, scopes, reason); }
  // ADR-003 B3.2b: university programmes are managed in the curriculum service ("Müfredat > Hedefler ve puan modelleri").
  // Programmes are switched off, never deleted: students' goals keep their ids.
  private readonly targets = `${environment.apiUrl}/curriculum/v1/management/targets/programs`;
  programs(filter: UniversityProgramFilter) {
    const { year, ...rest } = filter;
    return this.http.get<CurriculumPage>(this.targets, { params: params({ ...rest, scoreYear: year, active: filter.active ?? '', openToEveryone: false }) })
      .pipe(map(r => ({ items: r.items.map(program), totalCount: r.total, pageNumber: r.page, pageSize: r.pageSize })));
  }
  program(id: string) { return this.http.get<CurriculumDocument>(`${this.targets}/${id}`).pipe(map(document)); }
  createProgram(body: UniversityProgramSave) { return this.http.post<CurriculumDocument>(this.targets, body).pipe(map(document)); }
  updateProgram(id: string, body: UniversityProgramSave) { return this.http.put<CurriculumDocument>(`${this.targets}/${id}`, body).pipe(map(document)); }
  setProgramActive(id: string, body: { fingerprint: string; isActive: boolean; reason: string }) {
    return this.http.patch<CurriculumDocument>(`${this.targets}/${id}/status`, body).pipe(map(document));
  }

}

function params(values: object): HttpParams {
  let result = new HttpParams();
  for (const [key, value] of Object.entries(values)) if (value !== undefined && value !== null && value !== '') result = result.set(key, String(value));
  return result;
}

/** The Turkish message of an API error (never a raw status text). */
export function adminErrorMessage(error: unknown, fallback = 'İşlem tamamlanamadı. Yeniden deneyin.'): string {
  if (error instanceof HttpErrorResponse) {
    const body = error.error as { message?: string; detail?: string } | null;
    if (body && typeof body === 'object' && (body.message || body.detail)) return (body.message || body.detail)!;
    if (error.status === 403) return 'Bu işlem için yetkiniz yok.';
    if (error.status === 0) return 'Sunucuya ulaşılamadı. Bağlantınızı kontrol edin.';
  }
  return fallback;
}
