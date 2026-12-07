import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, catchError, map, of, switchMap, tap } from 'rxjs';
import { environment } from '../../../environments/environment';

/**
 * ADR-003, step 4c (07.12.2026): who edits the curriculum. Once Koçluk applies the curriculum service's change feed
 * (enabled and started), "Müfredat Yönetimi" writes curriculum fields to the curriculum service and Koçluk's own fields
 * (topic minutes and yield weight, exam sessions, duration estimates) to Koçluk; Koçluk's curriculum endpoints answer 409.
 * Reads stay on Koçluk's copy: after each curriculum write the waiting change sets are applied at once, so the screen shows
 * the edit without waiting for the 30-second feed.
 */
export interface CurriculumBatch { changed: number; skipped: { id: string; otherId: string | null; reason: string }[]; changeSet: number | null }
export interface CurriculumNodeRef { kind: string; id: string; fingerprint: string; changeSet?: number | null }
export interface CurriculumSourceView { outcomeId: string; sourceKind: string; sourceUrl: string | null; sourceIds: { source: string; sourceId: string }[] }
export interface CurriculumYksScope { scoreType: string; testCode: string; examCode: string; foreignLanguage: string | null; excludedOutcomeIds: string[] }

@Injectable({ providedIn: 'root' })
export class CoachingCurriculumOwnerService {
  private readonly http = inject(HttpClient);
  private readonly sync = `${environment.apiUrl}/coaching-admin/curriculum-sync`;
  private readonly management = `${environment.apiUrl}/curriculum/v1/management`;
  /** True when the curriculum service owns the curriculum (Koçluk's curriculum endpoints answer 409). */
  readonly owned = signal(false);

  /** Asks Koçluk whether the feed is on and started; a failure keeps the Koçluk-only mode (its endpoints decide anyway). */
  load(): Observable<boolean> {
    return this.http.get<{ data: { enabled: boolean; appliedSequence: number | null } }>(this.sync).pipe(
      map(r => !!r.data?.enabled && r.data.appliedSequence !== null && r.data.appliedSequence !== undefined),
      catchError(() => of(false)),
      tap(owned => this.owned.set(owned)));
  }

  /** After a curriculum write: Koçluk applies the waiting change sets now (the result of the write is passed on). */
  applied<T>(source: Observable<T>): Observable<T> {
    return source.pipe(switchMap(value => this.http.post(`${this.sync}/apply`, {}).pipe(map(() => value), catchError(() => of(value)))));
  }

  node(kind: string, id: string) { return this.http.get<CurriculumNodeRef>(`${this.management}/${kind}/${id}`); }

  save(kind: string, id: string | null, body: object) {
    return id ? this.http.put<CurriculumNodeRef>(`${this.management}/${kind}/${id}`, body) : this.http.post<CurriculumNodeRef>(`${this.management}/${kind}`, body);
  }

  /** Edits a node with the fingerprint the curriculum service shows now (Koçluk's fingerprint describes Koçluk's copy). */
  edit(kind: string, id: string, body: object) {
    return this.node(kind, id).pipe(switchMap(current => this.save(kind, id, { ...body, fingerprint: current.fingerprint })));
  }

  move(kind: string, id: string, body: { destinationId: string; reason: string; sourceTopicId: string | null; copy: boolean }) {
    return this.node(kind, id).pipe(switchMap(current =>
      this.http.post<CurriculumNodeRef>(`${this.management}/${kind}/${id}/move`, { ...body, fingerprint: current.fingerprint })));
  }

  status(kind: string, id: string, isActive: boolean, reason: string) {
    return this.node(kind, id).pipe(switchMap(current =>
      this.http.put<CurriculumNodeRef>(`${this.management}/${kind}/${id}/status`, { fingerprint: current.fingerprint, isActive, reason })));
  }

  /** Link review in Koçluk's shape: skipped rows carry topicId/outcomeId. "Remove" is a rejection (links are never deleted). */
  reviewLinks(items: { topicId: string; outcomeId: string }[], decision: 'approve' | 'unapprove' | 'reject', reason: string) {
    return this.applied(this.http.post<CurriculumBatch>(`${this.management}/links/review`, { items, decision, reason })).pipe(map(r => ({
      changed: r.changed, skipped: r.skipped.map(s => ({ topicId: s.id, outcomeId: s.otherId ?? '', reason: s.reason }))
    })));
  }

  bulkStatus(body: { kind: string; ids: string[]; active: boolean; includeDescendants: boolean; reason: string }) {
    return this.applied(this.http.post<CurriculumBatch>(`${this.management}/bulk/status`, body)).pipe(map(r => ({
      changed: r.changed, skipped: r.skipped.map(s => ({ id: s.id, kind: body.kind, reason: s.reason }))
    })));
  }

  saveOutcomeSource(outcomeId: string, body: { sourceUrl: string | null; sourceIds: { source: string; sourceId: string }[]; reason: string }) {
    return this.applied(this.http.put<CurriculumSourceView>(`${this.management}/outcomes/${outcomeId}/source`, body));
  }

  saveYksScopes(topicId: string, scopes: CurriculumYksScope[], reason: string) {
    return this.applied(this.http.put<{ scopes: CurriculumYksScope[] }>(`${this.management}/topics/${topicId}/yks-scopes`, { scopes, reason }))
      .pipe(map(r => r.scopes));
  }

  /** Curriculum versions ("Müfredat ve program sürümleri") are the curriculum service's too. */
  createVersion(body: object) { return this.applied(this.http.post(`${this.management}/versions`, body)); }

  publishVersion(id: string, isPublished: boolean, reason: string) {
    return this.applied(this.http.get<{ id: string; fingerprint: string }[]>(`${this.management}/versions`).pipe(switchMap(versions => {
      const current = versions.find(x => x.id === id);
      return this.http.put(`${this.management}/versions/${id}/publication`, { fingerprint: current?.fingerprint ?? '', isPublished, reason });
    })));
  }
}
