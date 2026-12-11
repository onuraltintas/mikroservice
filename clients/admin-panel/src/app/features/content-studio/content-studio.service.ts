import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map, shareReplay } from 'rxjs';
import { environment } from '../../../environments/environment';

/**
 * ADR-002 F1 (09.12.2026): "İçerik Stüdyosu" talks to the content service only (api/content/v1). The curriculum the place
 * picker shows is read through it too (authors are not curriculum admins).
 */
export type ContentType = 'Question' | 'Stimulus' | 'Document' | string;
export type ContentStatus = 'Draft' | 'InReview' | 'Approved' | 'Published' | 'Retired';
export type JsonDoc = { type: 'doc'; content?: unknown[] };
export interface ContentMe { canAuthor: boolean; canReview: boolean; canPublish: boolean; canManageLibraries: boolean; allowSelfApproval?: boolean }
/** 11.12.2026: studio settings; the system admin changes them. */
export interface StudioSettings { allowSelfApproval: boolean; forcedByServer: boolean; updatedAt: string | null }
export interface ContentLibrary { id: string; code: string; name: string; ownerType: string; isActive: boolean }
export interface BodyIssue { level: 'Structure' | 'Completeness'; path: string; code: string; message: string }
export interface VersionInfo {
  versionNo: number; schemaVersion: number; status: ContentStatus; contentHash: string; createdBy: string; createdAt: string; updatedAt: string | null;
  publishedAt: string | null; publishedBy: string | null; lastEditedBy: string | null; submittedBy: string | null; submittedAt: string | null;
  reviewedBy: string | null; reviewedAt: string | null; reviewNote: string | null;
}
export interface CurriculumNodeView { id: string; kind: string; code: string | null; name: string; isActive: boolean; path: string }
export interface Classification {
  examCodes: string[]; grade: number | null; lessonId: string | null; unitId: string | null; topicId: string | null;
  outcomes: { nodeId: string; role: 'Primary' | 'Secondary' }[]; difficulty: number | null; bloom: string | null; purpose: string | null;
  sourceExam: string | null; sourceYear: number | null; estimatedSeconds: number | null; keywords: string[];
}
export interface ClassificationView {
  classification: Classification; lesson: CurriculumNodeView | null; unit: CurriculumNodeView | null; topic: CurriculumNodeView | null;
  outcomes: { id: string; role: string; node: CurriculumNodeView | null }[]; curriculumUnavailable: boolean;
}
export interface ContentItem {
  id: string; libraryId: string; type: ContentType; title: string; sourceKind: string; sourceUrl: string | null; license: string; createdBy: string;
  createdAt: string; updatedAt: string | null; revision: number; publishedVersionNo: number | null; isRetired: boolean; versions: VersionInfo[];
  working: { contentItemId: string; version: VersionInfo; body: Record<string, unknown> }; classification: ClassificationView; reviewIssues: BodyIssue[];
}
export interface ContentItemRow {
  id: string; libraryId: string; type: ContentType; title: string; revision: number; latestVersionNo: number; latestStatus: ContentStatus;
  publishedVersionNo: number | null; isRetired: boolean; createdAt: string; updatedAt: string | null; grade: number | null; lessonId: string | null;
  topicId: string | null; primaryOutcomeId: string | null; difficulty: number | null; lessonName: string | null; topicPath: string | null;
  primaryOutcomeCode: string | null;
}
export interface ContentItemPage { items: ContentItemRow[]; total: number; page: number; pageSize: number }
export interface Asset { id: string; libraryId: string; mediaType: string; sizeBytes: number; width: number | null; height: number | null; originalName: string; url: string }
export interface ExamOption { code: string; name: string }
export interface LessonOption { id: string; name: string; grade: number | null; examCode: string | null }
export interface LessonTree {
  lesson: LessonOption; units: { id: string; name: string; order: number | null }[];
  topics: { id: string; unitId: string; parentId: string | null; name: string; order: number | null }[];
  outcomes: { id: string; code: string; name: string; parentOutcomeId: string | null; topicIds: string[] }[];
}
export interface Preview { contentItemId: string; versionNo: number; type: ContentType; title: string; withAnswers: boolean; body: Record<string, unknown>; assets: string[] }
export interface ImportRow { row: number; title: string; type: string; choices: number; outcomeCode: string | null; issues: string[] }
export interface ImportPreview { fingerprint: string; total: number; ready: number; rows: ImportRow[]; canImport: boolean }
export interface TemplateSection { title: string; lessonId: string; questionCount: number; timeLimitMinutes?: number | null }
export interface AssessmentTemplate {
  id: string; code: string; name: string; examCode: string | null; timeLimitMinutes: number | null; wrongPenalty: number;
  sections: TemplateSection[]; questionCount: number; isActive: boolean; createdAt: string; updatedAt: string | null;
}
export type TemplateRequest = Omit<AssessmentTemplate, 'id' | 'questionCount' | 'createdAt' | 'updatedAt'>;
export interface PickSection { key: string; lessonId: string; count: number; topicIds?: string[]; outcomeIds?: string[]; difficulties?: number[]; grade?: number | null }
export interface PickedItem { contentId: string; versionNo: number; title: string; difficulty: number | null; topicId: string | null; primaryOutcomeId: string | null; stimulusId: string | null }
export interface PickResult { seed: number; sections: { key: string; requested: number; items: PickedItem[]; shortage: number; notes: string[] }[] }
export interface Booklet {
  formId: string; formVersionNo: number; title: string; form: Record<string, unknown>; withAnswers: boolean;
  items: { contentId: string; versionNo: number; title: string; body: Record<string, unknown>; stimulusId: string | null }[];
  stimuli: Record<string, { content?: unknown; lineNumbers?: boolean }>; missing: string[];
}
export interface MediaJob {
  assetId: string; status: 'Queued' | 'Running' | 'Done' | 'Failed'; attempts: number; error: string | null; durationSeconds: number | null;
  renditions: string[]; createdAt: string; finishedAt: string | null; hlsUrl: string | null;
}
export interface ItemDiscrimination { contentId: string; answered: number; groupSize: number; upper: number | null; lower: number | null; index: number | null; label: string }
export interface ItemStatistic { versionNo: number; attempts: number; difficulty: number | null; correctCount: number; manualCount: number;
  meanSeconds: number | null; choiceCounts: Record<string, number>; updatedAt: string }
export type ItemAction = 'submit' | 'request-changes' | 'approve' | 'publish' | 'new-draft' | 'retire';

/** The Turkish names the studio shows. */
export const STATUS_LABELS: Record<ContentStatus, string> = {
  Draft: 'Taslak', InReview: 'İncelemede', Approved: 'Onaylandı', Published: 'Yayımlandı', Retired: 'Emekli'
};
export const BLOOM_LABELS: Record<string, string> = {
  Remember: 'Hatırlama', Understand: 'Anlama', Apply: 'Uygulama', Analyze: 'Analiz', Evaluate: 'Değerlendirme', Create: 'Yaratma'
};
export const PURPOSE_LABELS: Record<string, string> = {
  Readiness: 'Hazır bulunuşluk', Practice: 'Alıştırma', Monitoring: 'İzleme', Assessment: 'Değerlendirme', MockExam: 'Deneme', PastExam: 'Çıkmış soru'
};

export function emptyClassification(): Classification {
  return { examCodes: [], grade: null, lessonId: null, unitId: null, topicId: null, outcomes: [], difficulty: null, bloom: null, purpose: null,
    sourceExam: null, sourceYear: null, estimatedSeconds: null, keywords: [] };
}

@Injectable({ providedIn: 'root' })
export class ContentStudioService {
  private readonly http = inject(HttpClient);
  readonly root = `${environment.apiUrl}/content/v1`;
  private me$?: Observable<ContentMe>;
  private readonly objectUrls = new Map<string, Observable<string>>();

  me() { return this.me$ ??= this.http.get<ContentMe>(`${this.root}/me`).pipe(shareReplay(1)); }
  settings() { return this.http.get<StudioSettings>(`${this.root}/settings`); }
  /** Saves the settings and forgets the cached "me", whose allowSelfApproval follows them. */
  saveSettings(body: { allowSelfApproval: boolean }) { this.me$ = undefined; return this.http.put<StudioSettings>(`${this.root}/settings`, body); }
  libraries() { return this.http.get<ContentLibrary[]>(`${this.root}/libraries`); }

  items(query: Record<string, string | number | null | undefined>) {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(query)) if (value !== null && value !== undefined && value !== '') params = params.set(key, String(value));
    return this.http.get<ContentItemPage>(`${this.root}/items`, { params });
  }
  item(id: string) { return this.http.get<ContentItem>(`${this.root}/items/${id}`); }
  version(id: string, versionNo: number) { return this.http.get<{ version: VersionInfo; body: Record<string, unknown> }>(`${this.root}/items/${id}/versions/${versionNo}`); }
  create(body: { libraryId: string; type: ContentType; title: string; schemaVersion: number; body: unknown; classification: Classification }) {
    return this.http.post<ContentItem>(`${this.root}/items`, body);
  }
  saveDraft(id: string, revision: number, body: unknown) {
    return this.http.put<ContentItem>(`${this.root}/items/${id}/draft`, { revision, schemaVersion: 1, body });
  }
  saveDetails(id: string, revision: number, details: { title: string; sourceKind: string; sourceUrl: string | null; license: string | null }) {
    return this.http.put<ContentItem>(`${this.root}/items/${id}/details`, { revision, ...details });
  }
  classify(id: string, revision: number, classification: Classification) {
    return this.http.put<ContentItem>(`${this.root}/items/${id}/classification`, { revision, classification });
  }
  act(id: string, action: ItemAction, revision: number, note?: string) {
    return this.http.post<ContentItem>(`${this.root}/items/${id}/actions/${action}`, { revision, note: note || null });
  }
  preview(id: string, withAnswers: boolean, versionNo?: number) {
    return this.http.get<Preview>(`${this.root}/items/${id}/preview`, { params: new HttpParams({ fromObject: { withAnswers, ...(versionNo ? { versionNo } : {}) } }) });
  }

  upload(libraryId: string, file: File) {
    const form = new FormData(); form.append('file', file); form.append('libraryId', libraryId);
    return this.http.post<Asset>(`${this.root}/assets`, form);
  }
  /** An asset as an object URL: the file address needs the session's token, which an img tag cannot send. */
  assetUrl(id: string): Observable<string> {
    let url = this.objectUrls.get(id);
    if (!url) {
      url = this.http.get(`${this.root}/assets/${id}/file`, { responseType: 'blob' }).pipe(map(blob => URL.createObjectURL(blob)), shareReplay(1));
      this.objectUrls.set(id, url);
    }
    return url;
  }

  exams() { return this.http.get<ExamOption[]>(`${this.root}/curriculum/exams`); }
  lessons(exam: string | null, grade: number | null) {
    return this.http.get<LessonOption[]>(`${this.root}/curriculum/lessons`, { params: new HttpParams({ fromObject: { ...(exam ? { exam } : {}), ...(grade ? { grade } : {}) } }) });
  }
  tree(lessonId: string) { return this.http.get<LessonTree>(`${this.root}/curriculum/lessons/${lessonId}/tree`); }

  importTemplate() { return this.http.get(`${this.root}/imports/questions/template`, { responseType: 'blob' }); }
  previewImport(form: FormData) { return this.http.post<ImportPreview>(`${this.root}/imports/questions/preview`, form); }
  import(form: FormData) { return this.http.post<{ created: number; itemIds: string[] }>(`${this.root}/imports/questions`, form); }

  templates(all = false) { return this.http.get<AssessmentTemplate[]>(`${this.root}/templates`, { params: all ? { all: true } : {} }); }
  createTemplate(body: TemplateRequest) { return this.http.post<AssessmentTemplate>(`${this.root}/templates`, body); }
  updateTemplate(id: string, body: TemplateRequest) { return this.http.put<AssessmentTemplate>(`${this.root}/templates/${id}`, body); }
  pick(body: { sections: PickSection[]; excludeIds?: string[]; libraryId?: string | null; seed?: number | null }) {
    return this.http.post<PickResult>(`${this.root}/assemblies/pick`, body);
  }
  booklet(id: string, withAnswers: boolean, versionNo?: number) {
    return this.http.get<Booklet>(`${this.root}/items/${id}/booklet`, { params: new HttpParams({ fromObject: { withAnswers, ...(versionNo ? { versionNo } : {}) } }) });
  }

  package(assetId: string) { return this.http.get<{ assetId: string; kind: 'Html5' | 'H5P'; entryFile: string; fileCount: number; totalBytes: number; mainLibrary: string | null; title: string | null }>(`${this.root}/assets/${assetId}/package`); }
  sandboxUrl(assetId: string) { return this.http.post<{ url: string; expiresAt: string; kind: string }>(`${this.root}/assets/${assetId}/sandbox-url`, {}); }
  qti(id: string) { return this.http.get(`${this.root}/items/${id}/qti`, { responseType: 'blob' }); }
  importQti(form: FormData) { return this.http.post<{ created: number; itemIds: string[]; skipped: { title: string; problem: string }[] }>(`${this.root}/imports/qti`, form); }
  aiStatus() { return this.http.get<{ enabled: boolean }>(`${this.root}/ai/status`); }
  aiEstimate(route: string | null) {
    return this.http.get<{ queueAhead: number; seconds: number | null; cost: number | null; model: string | null; hosting: string | null }>(
      `${this.root}/ai/question-drafts/estimate`, { params: route ? { route } : {} });
  }
  aiDrafts(body: { lessonId: string; topicId: string | null; outcomeIds: string[]; type: string; count: number; difficulty: number | null; grade: number | null; notes: string;
    route?: string | null }) {
    return this.http.post<{ model: string; hosting?: string | null; cost?: number | null; drafts: { title: string; body: Record<string, unknown>; issues: string[] }[] }>(`${this.root}/ai/question-drafts`, body);
  }
  /** ADR-004 L5.3: the upper–lower group discrimination index from maxöğren's tests (needs Learning.Manage). */
  discrimination(id: string) { return this.http.get<ItemDiscrimination>(`${environment.apiUrl}/learning/v1/editor/items/${id}/discrimination`); }
  statistics(id: string) { return this.http.get<ItemStatistic[]>(`${this.root}/items/${id}/statistics`); }
  mediaJob(assetId: string) { return this.http.get<MediaJob>(`${this.root}/assets/${assetId}/media-job`); }
  retryMedia(assetId: string) { return this.http.post<MediaJob>(`${this.root}/assets/${assetId}/media-job/retry`, {}); }
  /** The HLS master playlist of a video (the player adds the session's token to each request). */
  hlsUrl(assetId: string) { return `${this.root}/assets/${assetId}/hls/master.m3u8`; }

  /** Unsaved editor state kept in the browser (decision 07.12.2026: saving only with "Kaydet", nothing lost on a reload). */
  readonly drafts = {
    key: (id: string) => `content-studio:draft:${id}`,
    read(id: string): { revision: number; body: unknown; savedAt: string } | null {
      try { const text = localStorage.getItem(this.key(id)); return text ? JSON.parse(text) : null; } catch { return null; }
    },
    write(id: string, revision: number, body: unknown) {
      try { localStorage.setItem(this.key(id), JSON.stringify({ revision, body, savedAt: new Date().toISOString() })); } catch { /* storage full or blocked */ }
    },
    clear(id: string) { try { localStorage.removeItem(this.key(id)); } catch { /* blocked */ } }
  };
}
