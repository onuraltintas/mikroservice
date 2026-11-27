import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';

export interface PropertySummary {
  id: string;
  name: string;
  propertyType: number;
  status: number;
  city?: string | null;
  district?: string | null;
  blockCount: number;
  unitCount: number;
  monthlyLateFeePercent: number;
  userRoles: number[];
}

const ACTIVE_PROP_KEY = 'sm_active_property_id';

@Injectable({ providedIn: 'root' })
export class ActivePropertyService {
  private readonly http = inject(HttpClient);
  readonly activePropertyId = signal<string | null>(this.readStoredId());
  readonly activePropertyName = signal<string>('Çınar Park Konutları');
  readonly properties = signal<PropertySummary[]>([]);

  setActive(propertyId: string, name?: string): void {
    this.activePropertyId.set(propertyId);
    if (name) this.activePropertyName.set(name);
    try { localStorage.setItem(ACTIVE_PROP_KEY, propertyId); } catch { /* ignore */ }
  }

  loadMyProperties(): Observable<PropertySummary[]> {
    return this.http.get<PropertySummary[]>('/api/site-management/v1/properties').pipe(
      tap(list => {
        this.properties.set(list);
        if (list.length > 0 && !this.activePropertyId()) {
          this.setActive(list[0].id, list[0].name);
        }
      })
    );
  }

  private readStoredId(): string | null {
    try { return localStorage.getItem(ACTIVE_PROP_KEY); } catch { return null; }
  }
}
