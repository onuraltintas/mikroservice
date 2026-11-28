import { HttpClient, HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, catchError, firstValueFrom, finalize, map, of, shareReplay, switchMap, tap, throwError } from 'rxjs';
import { PlanInfo, PropertyRole, PropertySummary, UserProfile } from './models';

const TOKEN_KEY = 'ost_token';
const PROPERTY_KEY = 'ost_property';
const AUTH = '/api/auth/site-management';

interface TokenResponse { accessToken: string; expiresInMinutes?: number; }

function decode(token: string | null): Record<string, unknown> | null {
  if (!token) return null;
  try {
    const part = token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/');
    return JSON.parse(decodeURIComponent(escape(atob(part.padEnd(part.length + (4 - part.length % 4) % 4, '=')))));
  } catch { return null; }
}

/**
 * Who is signed in, which site is active and what they may do there. Roles come from the server
 * (GET /properties → userRoles); the menus follow them, and the API checks them again.
 */
@Injectable({ providedIn: 'root' })
export class SessionService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);

  readonly token = signal<string | null>(this.read(TOKEN_KEY, () => sessionStorage));
  readonly profile = signal<UserProfile | null>(null);
  readonly properties = signal<PropertySummary[]>([]);
  readonly propertyId = signal<string | null>(this.read(PROPERTY_KEY, () => localStorage));
  readonly plan = signal<PlanInfo | null>(null);
  readonly ready = signal(false);

  readonly claims = computed(() => decode(this.token()));
  readonly signedIn = computed(() => !!this.token());
  readonly isAdmin = computed(() => {
    const role = this.claims()?.['role'] ?? this.claims()?.['http://schemas.microsoft.com/ws/2008/06/identity/claims/role'];
    return Array.isArray(role) ? role.includes('SystemAdmin') : role === 'SystemAdmin';
  });
  readonly property = computed(() => this.properties().find(p => p.id === this.propertyId()) ?? null);
  readonly roles = computed<PropertyRole[]>(() => this.isAdmin() && this.property()
    ? [PropertyRole.Manager] : this.property()?.userRoles ?? []);
  readonly isManager = computed(() => this.has(PropertyRole.Manager));
  readonly isOversight = computed(() => this.has(PropertyRole.Manager, PropertyRole.Board, PropertyRole.Auditor));
  readonly isAuditorOnly = computed(() => this.has(PropertyRole.Auditor) && !this.has(PropertyRole.Manager, PropertyRole.Board));
  readonly isResident = computed(() => this.has(PropertyRole.Owner, PropertyRole.Tenant));
  readonly isStaff = computed(() => this.has(PropertyRole.Staff));
  readonly firstName = computed(() => (this.profile()?.fullName ?? '').split(' ')[0] || 'Hoş geldiniz');

  private refreshing$: Observable<string | null> | null = null;

  has(...roles: PropertyRole[]): boolean { return this.roles().some(r => roles.includes(r)); }

  /** Runs once at start: a refresh cookie may still sign the user in after the tab was closed. */
  async init(): Promise<void> {
    try {
      if (!this.token()) await firstValueFrom(this.refresh());
      if (this.token()) await firstValueFrom(this.loadAll());
    } catch { /* signed out */ }
    this.ready.set(true);
  }

  login(email: string, password: string): Observable<void> {
    return this.http.post<TokenResponse>(`${AUTH}/login`, { email, password, rememberMe: true }).pipe(
      tap(r => this.setToken(r.accessToken)), switchMap(() => this.loadAll()));
  }

  register(body: { email: string; password: string; firstName: string; lastName: string; phone?: string; inviteToken?: string | null; acceptKvkk: boolean }) {
    return this.http.post<{ userId: string; verificationEmail: 'sent' | 'notRequired' }>(`${AUTH}/register`, body);
  }
  confirmEmail(userId: string, token: string) { return this.http.post<{ status: string }>(`${AUTH}/confirm-email`, { userId, token }); }
  resendVerification(email: string) { return this.http.post(`${AUTH}/resend-verification-email`, { email }); }
  forgotPassword(email: string) { return this.http.post(`${AUTH}/forgot-password`, { email }); }
  resetPassword(email: string, token: string, newPassword: string) { return this.http.post(`${AUTH}/reset-password`, { email, token, newPassword }); }

  loadAll(): Observable<void> {
    return this.http.get<UserProfile>('/api/site-management/v1/me/profile').pipe(
      tap(p => this.profile.set(p)),
      switchMap(() => this.loadProperties()),
      map(() => void 0));
  }

  loadProperties(): Observable<PropertySummary[]> {
    return this.http.get<PropertySummary[]>('/api/site-management/v1/properties').pipe(tap(list => {
      this.properties.set(list);
      if (!list.some(p => p.id === this.propertyId())) this.select(list[0]?.id ?? null);
      else this.loadPlan();
    }));
  }

  select(id: string | null): void {
    this.propertyId.set(id);
    this.plan.set(null);
    try { id ? localStorage.setItem(PROPERTY_KEY, id) : localStorage.removeItem(PROPERTY_KEY); } catch { /* storage off */ }
    this.loadPlan();
  }

  loadPlan(): void {
    const id = this.propertyId();
    if (!id || !this.isOversight()) { this.plan.set(null); return; }
    this.http.get<PlanInfo>(`/api/site-management/v1/properties/${id}/plan`).subscribe({ next: p => this.plan.set(p), error: () => this.plan.set(null) });
  }

  completeProfile(body: { fullName: string; phoneNumber?: string | null; preferredTheme?: string; acceptKvkk: boolean; autoAcceptPendingInvitations?: boolean }) {
    return this.http.put<UserProfile>('/api/site-management/v1/me/profile', body).pipe(tap(p => this.profile.set(p)));
  }

  refresh(): Observable<string | null> {
    this.refreshing$ ??= this.http.post<TokenResponse>(`${AUTH}/refresh-token`, {}, { withCredentials: true }).pipe(
      map(r => { this.setToken(r.accessToken); return r.accessToken; }),
      catchError(() => { this.setToken(null); return of(null); }),
      finalize(() => (this.refreshing$ = null)),
      shareReplay(1));
    return this.refreshing$;
  }

  logout(): void {
    this.http.post(`${AUTH}/revoke-token`, {}, { withCredentials: true }).subscribe({ error: () => {} });
    this.setToken(null);
    this.profile.set(null);
    this.properties.set([]);
    this.plan.set(null);
    this.router.navigateByUrl('/giris');
  }

  private setToken(token: string | null): void {
    this.token.set(token);
    try { token ? sessionStorage.setItem(TOKEN_KEY, token) : sessionStorage.removeItem(TOKEN_KEY); } catch { /* storage off */ }
  }

  // The store is looked up inside try: prerendering (no browser storage) reads nothing instead of failing.
  private read(key: string, store: () => Storage): string | null { try { return store().getItem(key); } catch { return null; } }
}

/** Adds the token; on 401 refreshes once from the cookie and retries, else signs out. */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const session = inject(SessionService);
  const api = req.url.startsWith('/api/site-management/');
  const withToken = (r: HttpRequest<unknown>, token: string | null) => token && api ? r.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : r;
  const auth = req.url.startsWith('/api/auth/') ? req.clone({ withCredentials: true }) : req;
  return next(withToken(auth, session.token())).pipe(
    catchError((error: unknown) => {
      if (!(error instanceof HttpErrorResponse) || error.status !== 401 || !api || !session.token()) return throwError(() => error);
      return session.refresh().pipe(switchMap(token => {
        if (!token) { session.logout(); return throwError(() => error); }
        return next(withToken(auth, token));
      }));
    }));
};

/** Turns an API error into a sentence for the user. */
export function errorText(error: unknown, fallback = 'Bir sorun oluştu. Lütfen tekrar deneyin.'): string {
  if (error instanceof HttpErrorResponse) {
    const body = error.error as { message?: string; title?: string; errors?: Record<string, string[]> | string[]; description?: string } | null;
    if (error.status === 0) return 'Sunucuya ulaşılamadı. İnternet bağlantınızı kontrol edin.';
    if (error.status === 402) return body?.message ?? 'Aboneliğinizin süresi doldu; site salt okunur.';
    if (error.status === 404) return body?.message ?? 'Kayıt bulunamadı ya da bu işlem için yetkiniz yok.';
    // A refusal with its own reason (robot check, plan limit…) says it; a bare 403 is a permission problem (28.11.2026).
    if (error.status === 403) return body?.message ?? 'Bu işlem için yetkiniz yok.';
    if (body?.message) return body.message;
    if (body?.description) return body.description;
    if (Array.isArray(body?.errors)) return body.errors.join(' ');
    if (body?.errors) return Object.values(body.errors).flat().join(' ');
    if (body?.title) return body.title;
  }
  return fallback;
}
