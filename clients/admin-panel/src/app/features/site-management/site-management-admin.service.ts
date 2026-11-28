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

/** 28.11.2026: one editable text block of onalsitetakip.com (the service holds the built-in text). */
export interface SiteContentSection {
  key: string;
  group: string;
  label: string;
  isCustomized: boolean;
  updatedAtUtc?: string | null;
  content: Record<string, unknown>;
  defaultContent: Record<string, unknown>;
}

export interface ContactInquiryReply { id: string; subject: string; body: string; sentAtUtc: string; }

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
  replies?: ContactInquiryReply[] | null;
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

  replyToInquiry(inquiryId: string, payload: { subject?: string | null; body: string }): Observable<ContactInquiryReply> {
    return this.http.post<ContactInquiryReply>(`${this.base}/cms/inquiries/${inquiryId}/reply`, payload);
  }

  getContent(): Observable<SiteContentSection[]> {
    return this.http.get<SiteContentSection[]>(`${this.base}/content`);
  }

  saveContent(key: string, content: Record<string, unknown>): Observable<SiteContentSection> {
    return this.http.put<SiteContentSection>(`${this.base}/content/${encodeURIComponent(key)}`, { content });
  }

  resetContent(key: string): Observable<SiteContentSection> {
    return this.http.post<SiteContentSection>(`${this.base}/content/${encodeURIComponent(key)}/reset`, {});
  }

  markInquiryReviewed(inquiryId: string): Observable<void> {
    return this.http.post<void>(`${this.base}/cms/inquiries/${inquiryId}/review`, {});
  }

}
