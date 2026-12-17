import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

/** A mobile app with its own Firebase project (notification-service, 28.11.2026). The private key is never returned. */
export interface PushApp {
  key: string; name: string; enabled: boolean; projectId?: string | null; clientEmail?: string | null; privateKeySet: boolean;
  activeDevices: number; sentLast7Days: number; failedLast7Days: number; updatedAt?: string | null;
  minimumAndroidVersion?: string | null; minimumIosVersion?: string | null;
}
export interface PushAppUpdate { name: string; enabled: boolean; serviceAccountJson?: string | null; projectId?: string | null; clientEmail?: string | null; privateKey?: string | null;
  /** Empty text removes the limit. */
  minimumAndroidVersion?: string; minimumIosVersion?: string; }

/** The platform SMS account (one OnAl Netgsm account). The password is never returned, only whether it is set. */
export interface TextMessagingSettings {
  enabled: boolean; provider: string; userCode: string; senderName: string; passwordSet: boolean; updatedAt?: string | null;
  /** TextMessaging:Enabled on the server; without it nothing is sent whatever is saved here. */
  sendingSwitchedOn: boolean; products: string[];
}
export interface TextMessagingStats { days: number; sent: number; waiting: number; failed: number; suppressed: number; recentFailures: { createdAt: string; recipient: string; error?: string | null }[]; }

/** Push and SMS settings of the shared notification service, used by every product. */
@Injectable({ providedIn: 'root' })
export class NotificationChannelsService {
  private readonly http = inject(HttpClient);
  private readonly push = '/api/notifications/push';
  private readonly sms = '/api/notifications/text-messaging';

  pushApps(): Observable<PushApp[]> { return this.http.get<PushApp[]>(`${this.push}/apps`); }
  savePushApp(key: string, body: PushAppUpdate): Observable<PushApp> { return this.http.put<PushApp>(`${this.push}/apps/${encodeURIComponent(key)}`, body); }
  testPush(key: string, token: string | null): Observable<{ sent: number; failed: number }> {
    return this.http.post<{ sent: number; failed: number }>(`${this.push}/apps/${encodeURIComponent(key)}/test`, { token });
  }

  textMessaging(): Observable<TextMessagingSettings> { return this.http.get<TextMessagingSettings>(this.sms); }
  saveTextMessaging(body: { enabled: boolean; userCode: string; senderName: string; password?: string | null }): Observable<TextMessagingSettings> {
    return this.http.put<TextMessagingSettings>(this.sms, body);
  }
  testText(phone: string): Observable<{ sent: boolean; providerMessageId?: string }> {
    return this.http.post<{ sent: boolean; providerMessageId?: string }>(`${this.sms}/test`, { phone });
  }
  textStats(): Observable<TextMessagingStats> { return this.http.get<TextMessagingStats>(`${this.sms}/stats`); }
}
