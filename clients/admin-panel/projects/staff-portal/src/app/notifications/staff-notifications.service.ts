import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { map, Observable } from 'rxjs';
import { StaffProduct } from '../auth/staff-auth.models';

export interface StaffNotification {
  id: string;
  title: string;
  message: string;
  type?: string | number;
  createdAt?: string;
  isRead: boolean;
  actionUrl?: string;
  relatedEntityId?: string | null;
}

export interface SpeedReadingNotificationPreference {
  id: string;
  notificationType: number;
  enableInApp: boolean;
  enableEmail: boolean;
  enablePush: boolean;
  preferredTime?: string;
}

/** Veli planı Aşama 6: one maxkampüs notification category and where it arrives (panel, e-mail, phone). */
export interface CourseNotificationPreference {
  category: string; label: string; audience: string[]; inApp: boolean; email: boolean; pushAvailable: boolean; push: boolean;
}

@Injectable({ providedIn: 'root' })
export class StaffNotificationsService {
  private readonly http = inject(HttpClient);
  private readonly coachingUrl = '/api/notifications';
  private readonly speedReadingUrl = '/api/speed-reading/notifications';
  private readonly courseManagementUrl = '/api/course-management/notifications';

  getNotifications(product: StaffProduct): Observable<StaffNotification[]> {
    const url = this.urlFor(product);
    return this.http.get<StaffNotification[] | { items?: StaffNotification[] }>(
      `${url}?pageNumber=1&pageSize=100`
    ).pipe(map(response => Array.isArray(response) ? response : response.items ?? []));
  }

  markAsRead(product: StaffProduct, id: string): Observable<unknown> {
    const url = this.urlFor(product);
    const method = product === 'speed-reading' ? 'put' : 'post';
    return method === 'put'
      ? this.http.put(`${url}/${encodeURIComponent(id)}/mark-read`, {})
      : this.http.post(`${url}/${encodeURIComponent(id)}/mark-as-read`, {});
  }

  markAllAsRead(product: StaffProduct): Observable<unknown> {
    const url = this.urlFor(product);
    const method = product === 'speed-reading' ? 'put' : 'post';
    return method === 'put'
      ? this.http.put(`${url}/mark-all-read`, {})
      : this.http.post(`${url}/mark-all-as-read`, {});
  }

  deleteNotification(product: StaffProduct, id: string): Observable<unknown> {
    const url = this.urlFor(product);
    return this.http.delete(`${url}/${encodeURIComponent(id)}`);
  }

  getSpeedReadingPreferences(): Observable<SpeedReadingNotificationPreference[]> {
    return this.http.get<SpeedReadingNotificationPreference[]>(`${this.speedReadingUrl}/preferences`);
  }

  saveSpeedReadingPreferences(preferences: SpeedReadingNotificationPreference[]): Observable<unknown> {
    return this.http.put(`${this.speedReadingUrl}/preferences`, preferences);
  }

  /** The staff's own categories only: guardian-only kinds are left out. */
  getCoursePreferences(): Observable<CourseNotificationPreference[]> {
    return this.http.get<{ data: CourseNotificationPreference[] }>(`${this.courseManagementUrl}/preferences`)
      .pipe(map(answer => answer.data.filter(item => item.audience.includes('Staff'))));
  }

  saveCoursePreferences(preferences: CourseNotificationPreference[]): Observable<unknown> {
    return this.http.put(`${this.courseManagementUrl}/preferences`, {
      preferences: preferences.map(item => ({ category: item.category, inApp: item.inApp, email: item.email, push: item.push }))
    });
  }

  private urlFor(product: StaffProduct): string {
    if (product === 'speed-reading') return this.speedReadingUrl;
    return product === 'course-management' ? this.courseManagementUrl : this.coachingUrl;
  }
}
