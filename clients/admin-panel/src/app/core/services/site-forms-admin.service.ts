import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { environment } from '../../../environments/environment';
import { FormSite } from '../../shared/site-forms/site-forms';

/** The four sites' contact messages, newsletter addresses and newsletters, in one admin screen (28.11.2026). */
export interface FormMessage {
  id: string; name: string; organization: string | null; email: string; phone: string | null; message: string;
  createdAt: string; answeredAt: string | null; reply: string | null; repliedAt: string | null;
}
export type FormSubscriberStatus = 'Pending' | 'Confirmed' | 'Unsubscribed';
export interface FormSubscriber {
  id: string; email: string; status: FormSubscriberStatus; source: string | null; createdAt: string; confirmedAt: string | null;
  unsubscribedAt: string | null; privacyVersion: number | null; consentVersion: number | null;
}
export type CampaignStatus = 'Draft' | 'Sending' | 'Sent';
export interface FormCampaign {
  id: string; site: FormSite; subject: string; body: string; status: CampaignStatus; createdAt: string; updatedAt: string;
  sentAt: string | null; recipientCount: number; queuedCount: number; delivery: { sent: number; failed: number; pending: number } | null;
}
export interface FormPage<T> { total: number; items: T[] }

/** 29.11.2026: what a contact page shows; "shared" is used by every site unless the site fills or hides a field. */
export type ContactDetailsKey = 'shared' | FormSite;
export type ContactField = 'email' | 'phone' | 'address' | 'workingHours' | 'mapUrl';
export type ContactDetailsShown = Record<ContactField, string | null>;
export interface ContactDetailsRow extends ContactDetailsShown {
  key: ContactDetailsKey; hideEmail: boolean; hidePhone: boolean; hideAddress: boolean; hideWorkingHours: boolean; hideMapUrl: boolean;
  updatedAt: string | null;
}
export type ContactDetailsRequest = Omit<ContactDetailsRow, 'key' | 'updatedAt'>;
export interface ContactDetailsAdmin { shared: ContactDetailsRow; sites: { site: FormSite; own: ContactDetailsRow; shown: ContactDetailsShown }[] }

@Injectable({ providedIn: 'root' })
export class SiteFormsAdminService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/site-admin/sites`;

  messages(site: FormSite, status: 'open' | 'answered' | null, search: string, skip = 0, take = 50) {
    let params = new HttpParams().set('skip', skip).set('take', take);
    if (status) params = params.set('status', status);
    if (search.trim()) params = params.set('q', search.trim());
    return this.http.get<FormPage<FormMessage>>(`${this.url}/${site}/messages`, { params });
  }
  reply(site: FormSite, id: string, text: string) { return this.http.post<FormMessage>(`${this.url}/${site}/messages/${id}/reply`, { text }); }
  markAnswered(site: FormSite, id: string, answered: boolean) { return this.http.put<void>(`${this.url}/${site}/messages/${id}/answered`, { answered }); }
  deleteMessage(site: FormSite, id: string) { return this.http.delete<void>(`${this.url}/${site}/messages/${id}`); }

  subscribers(site: FormSite, status: FormSubscriberStatus | null, search: string, skip = 0, take = 100) {
    let params = new HttpParams().set('skip', skip).set('take', take);
    if (status) params = params.set('status', status);
    if (search.trim()) params = params.set('q', search.trim());
    return this.http.get<FormPage<FormSubscriber>>(`${this.url}/${site}/subscribers`, { params });
  }
  deleteSubscriber(site: FormSite, id: string) { return this.http.delete<void>(`${this.url}/${site}/subscribers/${id}`); }
  exportSubscribers(site: FormSite) { return this.http.get(`${this.url}/${site}/subscribers.csv`, { responseType: 'blob' }); }

  campaigns(site: FormSite) { return this.http.get<FormCampaign[]>(`${this.url}/${site}/campaigns`); }
  campaign(site: FormSite, id: string) { return this.http.get<FormCampaign>(`${this.url}/${site}/campaigns/${id}`); }
  createCampaign(site: FormSite, subject: string, body: string) { return this.http.post<FormCampaign>(`${this.url}/${site}/campaigns`, { subject, body }); }
  updateCampaign(site: FormSite, id: string, subject: string, body: string) { return this.http.put<FormCampaign>(`${this.url}/${site}/campaigns/${id}`, { subject, body }); }
  deleteCampaign(site: FormSite, id: string) { return this.http.delete<void>(`${this.url}/${site}/campaigns/${id}`); }
  testCampaign(site: FormSite, id: string) { return this.http.post<void>(`${this.url}/${site}/campaigns/${id}/test`, null); }
  sendCampaign(site: FormSite, id: string) { return this.http.post<FormCampaign>(`${this.url}/${site}/campaigns/${id}/send`, null); }

  contactDetails() { return this.http.get<ContactDetailsAdmin>(`${environment.apiUrl}/site-admin/contact-details`); }
  saveContactDetails(key: ContactDetailsKey, request: ContactDetailsRequest) {
    return this.http.put<ContactDetailsAdmin>(`${environment.apiUrl}/site-admin/contact-details/${key}`, request);
  }
}
