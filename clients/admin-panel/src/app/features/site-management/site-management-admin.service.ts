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
    payload: { planName?: string | null; unitCapacityLimit: number; status: number; monthlyLateFeePercent: number }
  ): Observable<AdminPropertyItem> {
    return this.http.put<AdminPropertyItem>(`${this.base}/properties/${propertyId}/plan`, payload);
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
}
