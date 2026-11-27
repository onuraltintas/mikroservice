import { HttpClient, HttpInterceptorFn } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';

export interface AuthSessionResponse {
  accessToken: string;
  tokenType: string;
  expiresInMinutes: number;
}

export interface RegistrationOutcome {
  userId: string;
  verificationEmail: 'sent' | 'notRequired';
  newProductAccess?: boolean;
}

export interface UserProfile {
  identityUserId: string;
  fullName: string;
  email?: string | null;
  phoneNumber?: string | null;
  preferredTheme: string;
  isProfileCompleted: boolean;
  kvkkAcceptedAtUtc?: string | null;
  pendingInvitationCount: number;
}

export interface PublicInvitationPreview {
  isValid: boolean;
  error?: string | null;
  propertyName?: string | null;
  maskedEmail?: string | null;
  role?: number | null;
  expiresAtUtc?: string | null;
}

export interface PropertyDirectoryItem {
  id: string;
  name: string;
  city?: string | null;
  district?: string | null;
  joinCode: string;
  propertyType: number;
  blockNames: string[];
}

export interface PropertyJoinRequestItem {
  id: string;
  propertyId: string;
  propertyName: string;
  requesterIdentityUserId: string;
  fullName: string;
  email?: string | null;
  phoneNumber?: string | null;
  requestedRole: number;
  blockName?: string | null;
  unitNumber: string;
  unitId?: string | null;
  note?: string | null;
  status: number; // 1 Pending, 2 Approved, 3 Rejected
  rejectionReason?: string | null;
  createdAtUtc: string;
  reviewedAtUtc?: string | null;
}

export interface MyOnboardingState {
  profile: UserProfile;
  activeMemberships: Array<{ propertyId: string; propertyName: string; joinCode: string; role: number }>;
  pendingJoinRequests: PropertyJoinRequestItem[];
}

const TOKEN_KEY = 'sm_access_token';

@Injectable({ providedIn: 'root' })
export class SiteAuthService {
  private readonly http = inject(HttpClient);
  readonly accessToken = signal<string | null>(this.readToken());
  readonly profile = signal<UserProfile | null>(null);

  login(email: string, password: string, rememberMe = true): Observable<AuthSessionResponse> {
    return this.http.post<AuthSessionResponse>('/api/auth/site-management/login', { email, password, rememberMe }).pipe(
      tap(res => this.setToken(res.accessToken))
    );
  }

  register(payload: {
    email: string;
    password: string;
    firstName: string;
    lastName: string;
    phone?: string;
    inviteToken?: string | null;
    acceptKvkk: boolean;
  }): Observable<RegistrationOutcome> {
    return this.http.post<RegistrationOutcome>('/api/auth/site-management/register', payload);
  }

  confirmEmail(token: string): Observable<{ status: string }> {
    return this.http.post<{ status: string }>('/api/auth/site-management/confirm-email', { token });
  }

  resendVerificationEmail(email: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>('/api/auth/site-management/resend-verification-email', { email });
  }

  forgotPassword(email: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>('/api/auth/site-management/forgot-password', { email });
  }

  resetPassword(email: string, token: string, newPassword: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>('/api/auth/site-management/reset-password', { email, token, newPassword });
  }

  loadMyProfile(): Observable<UserProfile> {
    return this.http.get<UserProfile>('/api/site-management/v1/me/profile').pipe(
      tap(p => this.profile.set(p))
    );
  }

  getMyOnboardingState(): Observable<MyOnboardingState> {
    return this.http.get<MyOnboardingState>('/api/site-management/v1/me/onboarding-state').pipe(
      tap(s => this.profile.set(s.profile))
    );
  }

  completeProfile(payload: {
    fullName: string;
    phoneNumber?: string;
    preferredTheme?: string;
    acceptKvkk: boolean;
    autoAcceptPendingInvitations?: boolean;
  }): Observable<UserProfile> {
    return this.http.put<UserProfile>('/api/site-management/v1/me/profile', payload).pipe(
      tap(p => this.profile.set(p))
    );
  }

  previewInvitation(token: string): Observable<PublicInvitationPreview> {
    return this.http.get<PublicInvitationPreview>(`/api/site-management/v1/public/invitations/${encodeURIComponent(token)}/preview`);
  }

  acceptInvitation(token: string): Observable<{ propertyId: string; role: number }> {
    return this.http.post<{ propertyId: string; role: number }>(`/api/site-management/v1/invitations/${encodeURIComponent(token)}/accept`, {});
  }

  searchPropertiesDirectory(query?: string, joinCode?: string): Observable<PropertyDirectoryItem[]> {
    const params = new URLSearchParams();
    if (query?.trim()) params.set('q', query.trim());
    if (joinCode?.trim()) params.set('joinCode', joinCode.trim());
    const qs = params.toString();
    return this.http.get<PropertyDirectoryItem[]>(`/api/site-management/v1/properties/directory${qs ? '?' + qs : ''}`);
  }

  createJoinRequest(payload: {
    propertyId?: string | null;
    joinCode?: string | null;
    requestedRole: number;
    blockName?: string | null;
    unitNumber: string;
    note?: string | null;
  }): Observable<PropertyJoinRequestItem> {
    return this.http.post<PropertyJoinRequestItem>('/api/site-management/v1/join-requests', payload);
  }

  getPropertyJoinRequests(propertyId: string): Observable<PropertyJoinRequestItem[]> {
    return this.http.get<PropertyJoinRequestItem[]>(`/api/site-management/v1/properties/${propertyId}/join-requests`);
  }

  reviewJoinRequest(propertyId: string, requestId: string, payload: { approve: boolean; rejectionReason?: string }): Observable<PropertyJoinRequestItem> {
    return this.http.post<PropertyJoinRequestItem>(`/api/site-management/v1/properties/${propertyId}/join-requests/${requestId}/review`, payload);
  }

  logout(): void {
    this.setToken(null);
    this.profile.set(null);
    this.http.post('/api/auth/site-management/revoke-token', {}).subscribe({ error: () => {} });
  }

  private readToken(): string | null {
    try { return sessionStorage.getItem(TOKEN_KEY); } catch { return null; }
  }

  private setToken(token: string | null): void {
    this.accessToken.set(token);
    try {
      if (token) sessionStorage.setItem(TOKEN_KEY, token);
      else sessionStorage.removeItem(TOKEN_KEY);
    } catch { /* ignore */ }
  }
}

export const siteAuthInterceptor: HttpInterceptorFn = (req, next) => {
  const token = inject(SiteAuthService).accessToken();
  if (token && req.url.startsWith('/api/site-management/')) {
    return next(req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }));
  }
  return next(req);
};
