import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

/** ADR-004 L1.2: maxöğren's topic packages, kept by the editors (learning-service, api/learning/v1/editor). */
export type PackageRole = 'Lecture' | 'Summary' | 'AudioSummary' | 'Activity' | 'Game' | 'Practice' | 'TopicTest' | 'PastQuestions' | 'Document';
export type PackageStatus = 'Draft' | 'Published';

export interface LearningLesson { id: string; name: string; examCode: string | null; grade: number | null; isActive: boolean }
export interface EditorTopicRow {
  topicId: string; unitId: string; unitName: string; name: string; order: number; isActive: boolean;
  packageStatus: PackageStatus | null; packageItems: number; contentCounts: Record<string, number>;
}
export interface EditorLessonPage { lesson: LearningLesson; topics: EditorTopicRow[]; topicsWithoutContent: number; topicsWithoutPackage: number }
export interface AvailableItem {
  contentId: string; versionNo: number; type: string; title: string; purpose: string | null; difficulty: number | null;
  estimatedSeconds: number | null; primaryOutcomeId: string | null; updatedAt: string;
}
export interface PackageItem {
  id: string; contentId: string; versionNo: number; contentType: string; title: string; role: PackageRole; roleName: string; sortOrder: number;
  requiredForCompletion: boolean; estimatedMinutes: number | null; latestVersionNo: number | null;
}
export interface TopicPackage {
  id: string; topicId: string; lessonId: string; status: PackageStatus; revision: number; updatedAt: string | null; publishedAt: string | null;
  items: PackageItem[];
}
export interface TopicPackagePage { topicId: string; package: TopicPackage | null; available: AvailableItem[] }
export interface PackageItemRequest { contentId: string; role: PackageRole; requiredForCompletion: boolean; estimatedMinutes: number | null }

/** Which roles a content type can take; mirrors Learning.Domain.PackageRules. */
export const ROLE_TYPES: Record<PackageRole, string[]> = {
  Lecture: ['Video', 'Lesson', 'Document', 'Audio'],
  Summary: ['Lesson', 'Document', 'Video'],
  AudioSummary: ['Audio'],
  Activity: ['Html5Activity', 'H5P'],
  Game: ['Game', 'Html5Activity', 'H5P'],
  Practice: ['Question', 'AssessmentForm'],
  TopicTest: ['AssessmentForm', 'Question'],
  PastQuestions: ['Question', 'AssessmentForm'],
  Document: ['Document']
};

export const ROLE_NAMES: Record<PackageRole, string> = {
  Lecture: 'Konu anlatımı', Summary: 'Özet', AudioSummary: 'Sesli özet', Activity: 'Etkinlik', Game: 'Oyun',
  Practice: 'Alıştırma', TopicTest: 'Konu testi', PastQuestions: 'Çıkmış sorular', Document: 'Belge'
};

export const TYPE_NAMES: Record<string, string> = {
  Question: 'Soru', AssessmentForm: 'Test', Video: 'Video', Audio: 'Ses', Document: 'Belge', Lesson: 'Ders sayfası',
  Html5Activity: 'HTML5 etkinlik', H5P: 'H5P etkinlik', Game: 'Oyun', Stimulus: 'Okuma parçası'
};

/** The role an item most likely has on a topic page, from its type (the editor can change it). */
export function defaultRole(type: string): PackageRole | null {
  switch (type) {
    case 'Video': case 'Lesson': return 'Lecture';
    case 'Audio': return 'AudioSummary';
    case 'Document': return 'Document';
    case 'Html5Activity': case 'H5P': return 'Activity';
    case 'Game': return 'Game';
    case 'AssessmentForm': return 'TopicTest';
    case 'Question': return 'Practice';
    default: return null;
  }
}

@Injectable({ providedIn: 'root' })
export class TopicPackagesService {
  private readonly http = inject(HttpClient);
  readonly root = `${environment.apiUrl}/learning/v1/editor`;

  lessons(): Observable<LearningLesson[]> { return this.http.get<LearningLesson[]>(`${this.root}/lessons`); }
  lesson(id: string): Observable<EditorLessonPage> { return this.http.get<EditorLessonPage>(`${this.root}/lessons/${id}`); }
  topic(id: string): Observable<TopicPackagePage> { return this.http.get<TopicPackagePage>(`${this.root}/topics/${id}`); }
  save(topicId: string, lessonId: string, revision: number | null, items: PackageItemRequest[]): Observable<TopicPackage> {
    return this.http.put<TopicPackage>(`${this.root}/topics/${topicId}/package`, { lessonId, revision, items });
  }
  publish(topicId: string, revision: number): Observable<TopicPackage> {
    return this.http.post<TopicPackage>(`${this.root}/topics/${topicId}/package/publish`, { revision });
  }
  unpublish(topicId: string, revision: number): Observable<TopicPackage> {
    return this.http.post<TopicPackage>(`${this.root}/topics/${topicId}/package/unpublish`, { revision });
  }
}
