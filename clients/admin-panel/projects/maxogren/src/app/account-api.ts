import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';
import { environment } from '../environments/environment';

// ADR-004 L2.4: the student's notifications (notification-service inbox, app "maxogren") and parent links (Identity,
// shared by every product; the student decides per product what a parent sees).
export const INBOX_APP = 'maxogren';

export interface InboxItem { id: string; category: string; title: string; body: string; link: string | null; createdAtUtc: string; isRead: boolean }
export interface Inbox { unreadCount: number; items: InboxItem[] }

export type LinkProduct = 'Coaching' | 'SpeedReading' | 'Learning';
export interface ParentLink {
  id: string; parentName: string; relationship: string; status: 'Pending' | 'Verified' | string; requestedAt: string; verifiedAt: string | null;
  products?: { product: LinkProduct; studentHasAccess: boolean; visibleToParent: boolean }[];
}
export interface ParentLinkCode { code: string; expiresAt: string }

/** A product is visible unless the link says otherwise (all start visible). */
export function visibleTo(link: ParentLink, product: LinkProduct): boolean {
  return link.products?.find(item => item.product === product)?.visibleToParent ?? true;
}

@Injectable({ providedIn: 'root' })
export class AccountApi {
  private readonly http = inject(HttpClient);
  private readonly inboxUrl = `${environment.apiUrl}/notifications/inbox`;
  private readonly me = `${environment.apiUrl}/users/me`;
  private readonly unreadCount = signal(0);
  /** Unread notifications, for the badge in the menu. */
  readonly unread = computed(() => this.unreadCount());

  inbox(): Observable<Inbox> {
    return this.http.get<Inbox>(this.inboxUrl, { params: { app: INBOX_APP } }).pipe(tap(inbox => this.unreadCount.set(inbox.unreadCount)));
  }
  /** One item, or every item when id is null. */
  markRead(id: string | null): Observable<void> {
    return this.http.post<void>(`${this.inboxUrl}/read`, { app: INBOX_APP, id }).pipe(tap(() =>
      this.unreadCount.update(count => id === null ? 0 : Math.max(0, count - 1))));
  }

  parentLinks(): Observable<ParentLink[]> { return this.http.get<ParentLink[]>(`${this.me}/parent-links`); }
  createParentCode(): Observable<ParentLinkCode> { return this.http.post<ParentLinkCode>(`${this.me}/parent-link-codes`, {}); }
  approveParent(id: string): Observable<void> { return this.http.post<void>(`${this.me}/parent-links/${encodeURIComponent(id)}/approve`, {}); }
  removeParent(id: string): Observable<void> { return this.http.post<void>(`${this.me}/parent-links/${encodeURIComponent(id)}/revoke`, {}); }
  /** Only maxöğren changes here; the other products keep what the student chose in them. */
  setLearningVisible(link: ParentLink, visible: boolean): Observable<void> {
    return this.http.put<void>(`${this.me}/parent-links/${encodeURIComponent(link.id)}/products`,
      { coaching: visibleTo(link, 'Coaching'), speedReading: visibleTo(link, 'SpeedReading'), learning: visible });
  }
}
