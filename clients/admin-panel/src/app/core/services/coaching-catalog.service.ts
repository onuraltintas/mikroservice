import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from '../../../environments/environment';

export type CoachingCatalogKind = 'schools';
export interface CoachingCatalogRow {
  curriculumVersionId?: string | null;
  id: string;
  name: string;
  source: string;
  sourceId: string;
  isActive: boolean;
  gradeNumber?: number | null;
  examCode?: string | null;
  lessonId?: string | null;
  unitId?: string | null;
  parentId?: string | null;
  displayOrder?: number | null;
  estimatedMinutes?: number | null;
  minimumScore?: number | null;
  scoreYear?: number | null;
  city?: string | null;
  district?: string | null;
  provinceId?: string | null;
  districtId?: string | null;
}
export interface CoachingCatalogPage {
  items: CoachingCatalogRow[];
  totalCount: number;
  pageNumber: number;
  pageSize: number;
}
export interface CoachingCatalogFilter {
  pageNumber: number;
  pageSize: number;
  search?: string;
  source?: string;
  isActive?: boolean;
  gradeNumber?: number;
  examCode?: string;
  scoreYear?: number;
  lessonId?: string;
  unitId?: string;
  parentId?: string;
  hasParent?: boolean;
  provinceId?: string;
  districtId?: string;
}

export type CoachingCatalogSaveRequest = Partial<Pick<CoachingCatalogRow, 'gradeNumber' | 'examCode' | 'lessonId' | 'unitId' | 'parentId' | 'displayOrder' | 'estimatedMinutes' | 'minimumScore' | 'scoreYear' | 'provinceId' | 'districtId'>> & { name: string; reason: string; fingerprint?: string };
export interface CoachingCatalogEditDocument { fingerprint: string; data: CoachingCatalogRow; }

/** The curriculum service's school (ADR-003 B2 target catalog). */
interface TargetSchool {
  id: string; source: string; sourceId: string; name: string; city: string; district: string; provinceId: string | null; districtId: string | null;
  minimumScore: number | null; scoreYear: number | null; isActive: boolean;
}
const row = (x: TargetSchool): CoachingCatalogRow => ({ id: x.id, name: x.name, source: x.source, sourceId: x.sourceId, isActive: x.isActive,
  minimumScore: x.minimumScore, scoreYear: x.scoreYear, city: x.city, district: x.district, provinceId: x.provinceId, districtId: x.districtId });
const edit = (x: { fingerprint: string; data: TargetSchool }): CoachingCatalogEditDocument => ({ fingerprint: x.fingerprint, data: row(x.data) });

/**
 * "Hedef kataloğu > LGS okulları" (ADR-003 A4b): schools are the curriculum service's target catalog. They are switched off,
 * never deleted: students' goals in Koçluk keep their ids. Only the kind "schools" is served here.
 */
@Injectable({ providedIn: 'root' })
export class CoachingCatalogService {
  private readonly http = inject(HttpClient);
  private readonly schools = `${environment.apiUrl}/curriculum/v1/management/targets/schools`;

  get(_kind: 'schools', id: string) {
    return this.http.get<{ fingerprint: string; data: TargetSchool }>(`${this.schools}/${encodeURIComponent(id)}`).pipe(map(edit));
  }
  create(_kind: 'schools', request: CoachingCatalogSaveRequest) {
    return this.http.post<{ fingerprint: string; data: TargetSchool }>(this.schools, request).pipe(map(edit));
  }
  update(_kind: 'schools', id: string, request: CoachingCatalogSaveRequest) {
    return this.http.put<{ fingerprint: string; data: TargetSchool }>(`${this.schools}/${encodeURIComponent(id)}`, request).pipe(map(edit));
  }
  setActive(_kind: 'schools', id: string, request: { fingerprint: string; isActive: boolean; reason: string }) {
    return this.http.patch<{ fingerprint: string; data: TargetSchool }>(`${this.schools}/${encodeURIComponent(id)}/status`, request).pipe(map(edit));
  }
  list(_kind: 'schools', filter: CoachingCatalogFilter): Observable<CoachingCatalogPage> {
    const values = { search: filter.search, active: filter.isActive, provinceId: filter.provinceId, districtId: filter.districtId,
      page: filter.pageNumber, pageSize: filter.pageSize };
    let params = new HttpParams();
    for (const [key, value] of Object.entries(values)) if (value !== undefined && value !== null && value !== '') params = params.set(key, String(value));
    return this.http.get<{ items: TargetSchool[]; total: number; page: number; pageSize: number }>(this.schools, { params })
      .pipe(map(r => ({ items: r.items.map(row), totalCount: r.total, pageNumber: r.page, pageSize: r.pageSize })));
  }
}
