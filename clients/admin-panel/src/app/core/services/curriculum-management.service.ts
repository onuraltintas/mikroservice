import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, forkJoin, map } from 'rxjs';
import { environment } from '../../../environments/environment';

/**
 * ADR-003 A4b (08.12.2026): "Müfredat Yönetimi" reads and writes the curriculum only in the curriculum service
 * (api/curriculum/v1/management). Koçluk keeps no editable copy any more: nothing is applied or synchronised from here.
 * Nodes are never deleted (they are deactivated), links are rejected, duration estimates are withdrawn.
 */
export type CurriculumKind = 'exams' | 'programs' | 'programTopics' | 'lessons' | 'units' | 'topics' | 'outcomes';
export interface CurriculumMapping { topicId: string; path: string; status: string; evidence: string }
export interface CurriculumSession { id: string; date: string; label: string; applicationStart: string | null; applicationEnd: string | null }
export interface CurriculumShare { topicId: string; topicPath: string; learningMinutes: number; practiceMinutes: number; checkMinutes: number; scopeDescription: string }
export interface CurriculumEstimate {
  id: string; number: number; learningMinutes: number; practiceMinutes: number; checkMinutes: number; method: string; confidence: string;
  evidence: string; reviewedAt: string | null; isPublished: boolean; shares: CurriculumShare[];
}
export interface CurriculumNodeView {
  kind: CurriculumKind; id: string; name: string; parentId: string | null; parentKind: CurriculumKind | null; isActive: boolean; path: string; fingerprint: string;
  displayOrder?: number | null; gradeNumber?: number | null; examCode?: string | null; code?: string | null; officialTopicId?: string | null; parentOutcomeId?: string | null;
  sourcePage?: number | null; notes?: string | null; sourceKind?: string | null; sourceUrl?: string | null; curriculumVersionId?: string | null;
  academicYearStart?: number | null; academicYearEnd?: number | null; documentSha256?: string | null; scopeEvidenceUrl?: string | null; outcomeCount?: number | null;
  lessonPeriods?: number | null; pendingLinkCount?: number | null; estimatedMinutes?: number | null; yieldWeight?: number | null;
  mappings: CurriculumMapping[]; sourceIds?: { source: string; sourceId: string }[]; changeSet?: number | null;
  /** Filled by {@link CurriculumManagementService.node}: an exam's sittings and an outcome's duration estimates. */
  sessions?: CurriculumSession[]; estimates?: CurriculumEstimate[];
}
export interface CurriculumNodePage { items: CurriculumNodeView[]; total: number; page: number; pageSize: number }
export interface CurriculumSkip { id: string; otherId: string | null; reason: string }
export interface CurriculumBatch { changed: number; skipped: CurriculumSkip[]; changeSet: number | null }
export interface CurriculumSourceView { outcomeId: string; sourceKind: string; sourceUrl: string | null; sourceIds: { source: string; sourceId: string }[] }
export interface CurriculumYksScope { scoreType: string; testCode: string; examCode: string; foreignLanguage: string | null; excludedOutcomeIds: string[] }
export interface CurriculumYksTestCode { code: string; examCode: string; label: string }
export interface CurriculumOutcomeTopic { topicId: string; topicPath: string; status: string; isActive: boolean }
export interface CurriculumLinkRow {
  topicId: string; topicPath: string; lessonName: string; examCode: string | null; outcomeId: string; outcomeCode: string; outcomeText: string;
  evidence: string; source: string; status: string; reviewedAt: string | null;
}
export interface CurriculumLinkQuery { status?: string; examCode?: string; lessonId?: string; source?: string; search?: string; page?: number; pageSize?: number }
export interface CurriculumVersionView {
  id: string; code: string; name: string; versionLabel: string; validFromYear: number; validToYear: number; source: string; sourceUrl: string | null;
  isPublished: boolean; lessonCount: number; fingerprint: string;
}
export interface CurriculumQualityReport {
  counts: Record<string, number>; lessons: { lessonId: string; lessonName: string; examCode: string | null; counts: Record<string, number> }[];
  items: { topicId: string; topicPath: string; issue: string }[]; totalCount: number;
}
export interface CurriculumQualityQuery { examCode?: string; lessonId?: string; issue?: string; page?: number; pageSize?: number }
export interface CurriculumTopicStudy { id: string; expectedMinutes: number | null; expectedYieldWeight: number; estimatedMinutes: number | null; yieldWeight: number }
export interface CurriculumEstimateRequest {
  learningMinutes: number; practiceMinutes: number; checkMinutes: number; confidence: string; evidence: string; reason: string;
  topicShares?: { topicId: string; learningMinutes: number; practiceMinutes: number; checkMinutes: number; scopeDescription: string }[];
}
export interface CurriculumEstimates { outcomeId: string; estimates: CurriculumEstimate[]; changeSet?: number | null }

// ---- A4 (09.12.2026): change history, bulk import, Koçluk usage
export interface CurriculumChangeSetSummary {
  sequence: number; publishedAt: string; publishedBy: string | null; summary: string; kind: string;
  upserts: Record<string, number>; deletes: Record<string, number>;
}
export interface CurriculumChangeSetPage { items: CurriculumChangeSetSummary[]; total: number; page: number; pageSize: number }
export interface CurriculumChangeSetRow { list: string; action: 'Upsert' | 'Delete'; key: string; name: string | null; isActive: boolean | null }
export interface CurriculumChangeSetDetail { summary: CurriculumChangeSetSummary; rows: CurriculumChangeSetRow[]; truncated: boolean }
export interface CurriculumImportCount { new: number; changed: number; unchanged: number }
export interface CurriculumImportPreview {
  fingerprint: string; source: string; lessons: CurriculumImportCount; units: CurriculumImportCount; topics: CurriculumImportCount;
  issues: { path: string; message: string }[]; changes: { kind: string; path: string; action: 'New' | 'Changed'; before: string | null; after: string | null }[];
  totalChanges: number; canApply: boolean;
}
export interface CurriculumImportResult { applied: CurriculumImportPreview; changeSet: number | null }
/** Koçluk's count of the students' own records that name a curriculum id (no student is named). */
export interface CurriculumUsage { id: string; students: number; tasks: number; openTasks: number }

export function curriculumParams(values: object): HttpParams {
  let result = new HttpParams();
  for (const [key, value] of Object.entries(values)) if (value !== undefined && value !== null && value !== '') result = result.set(key, String(value));
  return result;
}

@Injectable({ providedIn: 'root' })
export class CurriculumManagementService {
  private readonly http = inject(HttpClient);
  private readonly root = `${environment.apiUrl}/curriculum/v1/management`;

  // ---- tree
  children(params: HttpParams) { return this.http.get<CurriculumNodePage>(`${this.root}/children`, { params }); }

  /** A node with what the editor shows beside it: an exam's sittings, an outcome's duration estimates. */
  node(kind: string, id: string): Observable<CurriculumNodeView> {
    const node = this.http.get<CurriculumNodeView>(`${this.root}/${kind}/${id}`);
    if (kind === 'exams')
      return forkJoin({ node, sessions: this.sessions(id) }).pipe(map(x => ({ ...x.node, sessions: x.sessions })));
    if (kind === 'outcomes')
      return forkJoin({ node, estimates: this.estimates(id) }).pipe(map(x => ({ ...x.node, estimates: x.estimates.estimates })));
    return node;
  }

  save(kind: string, id: string | null, body: object) {
    return id ? this.http.put<CurriculumNodeView>(`${this.root}/${kind}/${id}`, body) : this.http.post<CurriculumNodeView>(`${this.root}/${kind}`, body);
  }

  move(kind: string, id: string, body: { destinationId: string; fingerprint: string; reason: string; sourceTopicId: string | null; copy: boolean }) {
    return this.http.post<CurriculumNodeView>(`${this.root}/${kind}/${id}/move`, body);
  }

  status(kind: string, id: string, fingerprint: string, isActive: boolean, reason: string) {
    return this.http.put<CurriculumNodeView>(`${this.root}/${kind}/${id}/status`, { fingerprint, isActive, reason });
  }

  /** Activates a just-created node with the fingerprint it was created with. */
  activate(node: CurriculumNodeView, reason: string) { return this.status(node.kind, node.id, node.fingerprint, true, reason); }

  bulkStatus(body: { kind: string; ids: string[]; active: boolean; includeDescendants: boolean; reason: string }) {
    return this.http.post<CurriculumBatch>(`${this.root}/bulk/status`, body);
  }

  // ---- exam sittings
  sessions(examId: string) {
    return this.http.get<{ sessions: CurriculumSession[] }>(`${this.root}/exams/${examId}/sessions`).pipe(map(r => r.sessions));
  }
  saveSessions(examId: string, sessions: unknown[], reason: string) {
    return this.http.put<{ sessions: CurriculumSession[] }>(`${this.root}/exams/${examId}/sessions`, { sessions, reason });
  }

  // ---- links, sources, YKS scopes
  links(query: CurriculumLinkQuery) {
    return this.http.get<{ items: CurriculumLinkRow[]; totalCount: number }>(`${this.root}/links`, { params: curriculumParams(query) });
  }
  linkSources() { return this.http.get<string[]>(`${this.root}/links/sources`); }
  /** "Remove" is a rejection: links are kept for the history. */
  reviewLinks(items: { topicId: string; outcomeId: string }[], decision: 'approve' | 'unapprove' | 'reject', reason: string) {
    return this.http.post<CurriculumBatch>(`${this.root}/links/review`, { items, decision, reason });
  }
  outcomeTopics(outcomeId: string) { return this.http.get<CurriculumOutcomeTopic[]>(`${this.root}/outcomes/${outcomeId}/topics`); }
  outcomeSource(outcomeId: string) { return this.http.get<CurriculumSourceView>(`${this.root}/outcomes/${outcomeId}/source`); }
  saveOutcomeSource(outcomeId: string, body: { sourceUrl: string | null; sourceIds: { source: string; sourceId: string }[]; reason: string }) {
    return this.http.put<CurriculumSourceView>(`${this.root}/outcomes/${outcomeId}/source`, body);
  }
  yksTestCodes() { return this.http.get<CurriculumYksTestCode[]>(`${this.root}/yks-test-codes`); }
  yksScopes(topicId: string) { return this.http.get<{ scopes: CurriculumYksScope[] }>(`${this.root}/topics/${topicId}/yks-scopes`).pipe(map(r => r.scopes)); }
  saveYksScopes(topicId: string, scopes: CurriculumYksScope[], reason: string) {
    return this.http.put<{ scopes: CurriculumYksScope[] }>(`${this.root}/topics/${topicId}/yks-scopes`, { scopes, reason }).pipe(map(r => r.scopes));
  }

  // ---- duration estimates (A4a)
  estimates(outcomeId: string) { return this.http.get<CurriculumEstimates>(`${this.root}/outcomes/${outcomeId}/estimates`); }
  createEstimate(outcomeId: string, body: CurriculumEstimateRequest) {
    return this.http.post<CurriculumEstimates>(`${this.root}/outcomes/${outcomeId}/estimates`, body);
  }
  setEstimatePublished(outcomeId: string, estimateId: string, isPublished: boolean, reason: string) {
    return this.http.put<CurriculumEstimates>(`${this.root}/outcomes/${outcomeId}/estimates/${estimateId}/publication`, { isPublished, reason });
  }

  // ---- change history and bulk import (A4, 09.12.2026)
  changeSets(query: { search?: string; list?: string; page?: number; pageSize?: number }) {
    return this.http.get<CurriculumChangeSetPage>(`${this.root}/change-sets`, { params: curriculumParams(query) });
  }
  changeSet(sequence: number) { return this.http.get<CurriculumChangeSetDetail>(`${this.root}/change-sets/${sequence}`); }
  importTemplate() { return this.http.get<unknown>(`${this.root}/imports/template`); }
  previewImport(pkg: unknown) { return this.http.post<CurriculumImportPreview>(`${this.root}/imports/preview`, pkg); }
  applyImport(pkg: unknown, fingerprint: string, reason: string) {
    return this.http.post<CurriculumImportResult>(`${this.root}/imports/apply`, { package: pkg, fingerprint, reason });
  }
  /** Koçluk's student data that uses these records (the curriculum service does not know the students). */
  usage(ids: string[]) {
    return this.http.post<{ success: boolean; data: CurriculumUsage[] }>(`${environment.apiUrl}/coaching-admin/curriculum-usage`, { ids }).pipe(map(r => Array.isArray(r?.data) ? r.data : []));
  }

  // ---- topic minutes and yield weight, quality report (A4a)
  patchTopics(items: CurriculumTopicStudy[], reason: string) { return this.http.post<CurriculumBatch>(`${this.root}/topics/study`, { items, reason }); }
  quality(query: CurriculumQualityQuery) { return this.http.get<CurriculumQualityReport>(`${this.root}/quality`, { params: curriculumParams(query) }); }
  qualityCsv(query: CurriculumQualityQuery) {
    return this.http.get(`${this.root}/quality/export.csv`, { params: curriculumParams({ ...query, page: undefined, pageSize: undefined }), responseType: 'blob' });
  }

  // ---- curriculum versions ("Müfredat ve program sürümleri")
  versions() { return this.http.get<CurriculumVersionView[]>(`${this.root}/versions`); }
  createVersion(body: object) { return this.http.post<CurriculumVersionView>(`${this.root}/versions`, body); }
  publishVersion(version: CurriculumVersionView, isPublished: boolean, reason: string) {
    return this.http.put<CurriculumVersionView>(`${this.root}/versions/${version.id}/publication`, { fingerprint: version.fingerprint, isPublished, reason });
  }

  /** Every exam with its id (active and passive), for filters and parent choices. */
  exams() {
    return this.children(curriculumParams({ kind: 'exams', all: true, page: 1, pageSize: 200 }))
      .pipe(map(r => r.items.map(x => ({ id: x.id, code: x.code ?? '', name: x.name, isActive: x.isActive }))));
  }

}
