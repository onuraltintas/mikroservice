import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

export interface SiteManagementAdminOverview {
  propertyCount: number;
  apartmentCount: number;
  complexCount: number;
  activeUnitCount: number;
  activeMembershipCount: number;
  publishedCmsSectionCount: number;
  pendingInquiryCount: number;
}

export interface AdminPropertyItem {
  id: string;
  name: string;
  propertyType: number;
  status: number;
  city?: string | null;
  district?: string | null;
  blockCount: number;
  activeUnitCount: number;
  unitCapacityLimit: number;
  planName?: string | null;
  monthlyLateFeePercent: number;
  createdAtUtc: string;
  trialEndsAtUtc?: string | null;
  planEndsAtUtc?: string | null;
  billingOwnerUserId?: string | null;
  /** SMS a month through the OnAl Netgsm account (0 = no SMS) and this month's use. */
  smsMonthlyLimit?: number;
  smsUsedThisMonth?: number;
}

/** The platform SMS account (notification-service). The password is never returned, only whether it is set. */
export interface TextMessagingSettings {
  enabled: boolean; provider: string; userCode: string; senderName: string; passwordSet: boolean; updatedAt?: string | null;
  /** TextMessaging:Enabled on the server; without it nothing is sent whatever is saved here. */
  sendingSwitchedOn: boolean; products: string[];
}
export interface TextMessagingStats { days: number; sent: number; waiting: number; failed: number; suppressed: number; recentFailures: { createdAt: string; recipient: string; error?: string | null }[]; }

/** OnAl Site Takip company details shown on the site, e-mails and receipts. */
export interface SiteCompanyProfile {
  brandName: string; legalName: string; domain: string; companyWebsite?: string | null; phone?: string | null; secondaryPhone?: string | null;
  whatsApp?: string | null; email?: string | null; supportEmail?: string | null; address?: string | null; city?: string | null;
  taxOffice?: string | null; taxNumber?: string | null; mersisNumber?: string | null; kepAddress?: string | null; logoUrl?: string | null;
  logoDarkUrl?: string | null; faviconUrl?: string | null; instagram?: string | null; linkedIn?: string | null; x?: string | null;
  youTube?: string | null; facebook?: string | null; workingHours?: string | null; updatedAtUtc?: string;
}

export interface AdminCmsSection {
  id: string;
  sectionKey: string;
  title: string;
  subtitle?: string | null;
  payloadJson: string;
  isPublished: boolean;
  displayOrder: number;
  updatedAtUtc: string;
}

export interface ContactInquiryItem {
  id: string;
  fullName: string;
  email: string;
  phoneNumber?: string | null;
  propertyName?: string | null;
  estimatedUnitCount?: number | null;
  message: string;
  isReviewed: boolean;
  createdAtUtc: string;
}

export interface PushProviderConfig {
  providerKey: string;
  isEnabled: boolean;
  projectId?: string | null;
  clientEmail?: string | null;
  hasPrivateKey: boolean;
  activeDeviceCount: number;
  updatedAtUtc?: string | null;
}

export interface PushDispatchResult {
  succeeded: boolean;
  sentCount: number;
  failedCount: number;
  statusMessage: string;
}

@Injectable({ providedIn: 'root' })
export class SiteManagementAdminService {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/site-management/v1/admin';

  getOverview(): Observable<SiteManagementAdminOverview> {
    return this.http.get<SiteManagementAdminOverview>(`${this.base}/overview`);
  }

  getProperties(): Observable<AdminPropertyItem[]> {
    return this.http.get<AdminPropertyItem[]>(`${this.base}/properties`);
  }

  updatePropertyPlan(
    propertyId: string,
    payload: { planName?: string | null; unitCapacityLimit: number; status: number; monthlyLateFeePercent: number;
      planEndsAtUtc: string | null; trialEndsAtUtc: string | null; billingOwnerUserId?: string | null; smsMonthlyLimit?: number | null }
  ): Observable<AdminPropertyItem> {
    return this.http.put<AdminPropertyItem>(`${this.base}/properties/${propertyId}/plan`, payload);
  }

  getCompany(): Observable<SiteCompanyProfile> {
    return this.http.get<SiteCompanyProfile>(`${this.base}/company`);
  }

  saveCompany(payload: SiteCompanyProfile): Observable<SiteCompanyProfile> {
    return this.http.put<SiteCompanyProfile>(`${this.base}/company`, payload);
  }

  getCmsSections(): Observable<AdminCmsSection[]> {
    return this.http.get<AdminCmsSection[]>(`${this.base}/cms/sections`);
  }

  upsertCmsSection(payload: {
    sectionKey: string;
    title: string;
    subtitle?: string | null;
    payloadJson: string;
    isPublished: boolean;
    displayOrder: number;
  }): Observable<AdminCmsSection> {
    return this.http.put<AdminCmsSection>(`${this.base}/cms/sections`, payload);
  }

  getInquiries(): Observable<ContactInquiryItem[]> {
    return this.http.get<ContactInquiryItem[]>(`${this.base}/cms/inquiries`);
  }

  markInquiryReviewed(inquiryId: string): Observable<void> {
    return this.http.post<void>(`${this.base}/cms/inquiries/${inquiryId}/review`, {});
  }

  getPushConfig(): Observable<PushProviderConfig> {
    return this.http.get<PushProviderConfig>(`${this.base}/push-config`);
  }

  upsertPushConfig(payload: {
    isEnabled: boolean;
    serviceAccountJson?: string | null;
    projectId?: string | null;
    clientEmail?: string | null;
    privateKey?: string | null;
  }): Observable<PushProviderConfig> {
    return this.http.put<PushProviderConfig>(`${this.base}/push-config`, payload);
  }

  sendTestPush(payload: { targetToken?: string | null; title?: string | null; body?: string | null }): Observable<PushDispatchResult> {
    return this.http.post<PushDispatchResult>(`${this.base}/push-config/test`, payload);
  }

  // ---- SMS (Netgsm), notification-service ----
  private readonly sms = '/api/notifications/text-messaging';

  getTextMessaging(): Observable<TextMessagingSettings> { return this.http.get<TextMessagingSettings>(this.sms); }

  saveTextMessaging(payload: { enabled: boolean; userCode: string; senderName: string; password?: string | null }): Observable<TextMessagingSettings> {
    return this.http.put<TextMessagingSettings>(this.sms, payload);
  }

  sendTestText(phone: string): Observable<{ sent: boolean; providerMessageId?: string }> {
    return this.http.post<{ sent: boolean; providerMessageId?: string }>(`${this.sms}/test`, { phone });
  }

  getTextMessagingStats(): Observable<TextMessagingStats> { return this.http.get<TextMessagingStats>(`${this.sms}/stats`); }
}
