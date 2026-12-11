import { HttpClient, HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { CanActivateFn, CanMatchFn, Router } from '@angular/router';
import { catchError, firstValueFrom, from, switchMap, throwError } from 'rxjs';
import { environment } from '../environments/environment';

/** What Identity answers on sign-in and refresh. */
export interface SessionAnswer {
  accessToken?: string; requiresMfa?: boolean; mfaEnrollmentRequired?: boolean; mfaChallengeToken?: string; recoveryCodes?: string[];
  /** Google: a new account, or one without maxöğren, finishes on /kayit/google with this token (5 minutes). */
  registrationToken?: string; requiresLegalAcceptance?: boolean;
}

interface Recaptcha { ready(callback: () => void): void; execute(siteKey: string, options: { action: string }): Promise<string> }

const AUTH = `${environment.apiUrl}/auth/`;

/** Reads a token's claims; null when it is not a maxöğren student session that is still valid. */
export function studentClaims(token: string, now = Date.now()): { sub: string; name: string; exp: number } | null {
  try {
    const binary = atob(token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/'));
    const payload = JSON.parse(new TextDecoder().decode(Uint8Array.from(binary, c => c.charCodeAt(0)))) as Record<string, unknown>;
    const roles = ([] as unknown[]).concat(payload['role'] ?? payload['http://schemas.microsoft.com/ws/2008/06/identity/claims/role'] ?? []);
    const exp = Number(payload['exp']);
    if (payload['platform_product'] !== 'learning' || !roles.includes('Student') || typeof payload['sub'] !== 'string'
      || !Number.isFinite(exp) || exp * 1000 <= now) return null;
    const name = [payload['given_name'], payload['family_name']].filter(part => typeof part === 'string' && part).join(' ')
      || (typeof payload['name'] === 'string' ? payload['name'] : '');
    return { sub: payload['sub'] as string, name, exp };
  } catch {
    return null;
  }
}

/**
 * ADR-004 L1.8: the student's maxöğren session. The access token stays in memory; the refresh token is Identity's
 * http-only cookie, so a reload asks for a new token.
 */
@Injectable({ providedIn: 'root' })
export class LearningSession {
  private readonly http = inject(HttpClient);
  private readonly token = signal('');
  private readonly claims = signal<{ sub: string; name: string; exp: number } | null>(null);
  private restoring: Promise<boolean> | null = null;
  readonly signedIn = computed(() => !!this.claims());
  readonly name = computed(() => this.claims()?.name ?? '');

  accessToken(): string {
    const claims = this.claims();
    return claims && claims.exp * 1000 > Date.now() + 15_000 ? this.token() : '';
  }

  async login(email: string, password: string, rememberMe = true): Promise<SessionAnswer> {
    const captcha = await this.captchaToken('auth_login');
    const answer = await firstValueFrom(this.http.post<SessionAnswer>(`${AUTH}learning/login`, { email, password, rememberMe },
      { withCredentials: true, headers: captcha ? { 'X-Auth-Recaptcha-Token': captcha } : {} }));
    if (!answer.requiresMfa) this.apply(answer);
    return answer;
  }

  /** Google's ID token; a new account answers with a registration token instead of a session. */
  async google(idToken: string): Promise<SessionAnswer> {
    const captcha = await this.captchaToken('auth_login');
    const answer = await firstValueFrom(this.http.post<SessionAnswer>(`${AUTH}learning/google`, { idToken },
      { withCredentials: true, headers: captcha ? { 'X-Auth-Recaptcha-Token': captcha } : {} }));
    if (!answer.requiresMfa && !answer.registrationToken) this.apply(answer);
    return answer;
  }

  /** /kayit/google: the texts are accepted, Identity opens the account and signs in. */
  async completeGoogle(registrationToken: string, legalAcceptances: { slug: string; version: number }[]): Promise<SessionAnswer> {
    const captcha = await this.captchaToken('auth_register');
    const answer = await firstValueFrom(this.http.post<SessionAnswer>(`${AUTH}learning/google-register-complete`, { registrationToken, legalAcceptances },
      { withCredentials: true, headers: captcha ? { 'X-Auth-Recaptcha-Token': captcha } : {} }));
    if (!answer.requiresMfa) this.apply(answer);
    return answer;
  }

  /** The six-digit code of the authenticator app, or one recovery code. */
  async verifyMfa(challengeToken: string, code: string | null, recoveryCode: string | null = null): Promise<void> {
    this.apply(await firstValueFrom(this.http.post<SessionAnswer>(`${AUTH}mfa/verify`, { challengeToken, code, recoveryCode }, { withCredentials: true })));
  }

  /** An account whose role requires two-step sign-in sets it up before its first session. */
  startMfaSetup(challengeToken: string): Promise<{ secret: string; otpAuthUri: string; setupToken: string }> {
    return firstValueFrom(this.http.post<{ secret: string; otpAuthUri: string; setupToken: string }>(`${AUTH}mfa/setup`, { challengeToken }));
  }

  /** Turns two-step sign-in on and opens the session; answers the one-time recovery codes. */
  async enableMfa(challengeToken: string, setupToken: string, code: string): Promise<string[]> {
    const answer = await firstValueFrom(this.http.post<SessionAnswer>(`${AUTH}mfa/enable`, { challengeToken, setupToken, code }, { withCredentials: true }));
    this.apply(answer);
    return answer.recoveryCodes ?? [];
  }

  /** One refresh at a time; false when there is no session to renew. */
  refresh(): Promise<boolean> {
    this.restoring ??= firstValueFrom(this.http.post<SessionAnswer>(`${AUTH}refresh-token`, {}, { withCredentials: true }))
      .then(answer => { this.apply(answer); return true; })
      .catch(() => { this.clear(); return false; })
      .finally(() => { this.restoring = null; });
    return this.restoring;
  }

  async logout(): Promise<void> {
    this.clear();
    try { await firstValueFrom(this.http.post<void>(`${AUTH}revoke-token`, {}, { withCredentials: true })); } catch { /* already signed out */ }
  }

  private apply(answer: SessionAnswer): void {
    const claims = answer.accessToken ? studentClaims(answer.accessToken) : null;
    if (!answer.accessToken || !claims) {
      this.clear();
      throw new Error('Bu hesapla maxöğren öğrenci oturumu açılamadı. maxöğren öğrenci hesabınla giriş yap.');
    }
    this.token.set(answer.accessToken);
    this.claims.set(claims);
  }

  private clear(): void { this.token.set(''); this.claims.set(null); }

  /** A reCAPTCHA token for an Identity call, or null where reCAPTCHA is off. */
  async captchaToken(action: string): Promise<string | null> {
    const config = await firstValueFrom(this.http.get<{ enabled: boolean; siteKey: string | null }>(`${AUTH}captcha-config`));
    if (!config.enabled) return null;
    if (!config.siteKey) throw new Error('Güvenlik doğrulaması şu anda başlatılamadı. Biraz sonra yeniden dene.');
    const win = window as Window & { grecaptcha?: Recaptcha };
    if (!win.grecaptcha) {
      await new Promise<void>((resolve, reject) => {
        const script = document.createElement('script');
        script.src = `https://www.google.com/recaptcha/api.js?render=${encodeURIComponent(config.siteKey!)}`;
        script.onload = () => resolve(); script.onerror = () => reject(new Error('Güvenlik doğrulaması yüklenemedi.'));
        document.head.appendChild(script);
      });
    }
    return new Promise<string>((resolve, reject) => win.grecaptcha!.ready(() => win.grecaptcha!.execute(config.siteKey!, { action }).then(resolve, reject)));
  }
}

function isSessionRequest(request: HttpRequest<unknown>): boolean {
  return request.url.startsWith(AUTH);
}

/** The bearer token on every maxöğren API call; one refresh and retry after a 401. */
export const learningAuthInterceptor: HttpInterceptorFn = (request, next) => {
  if (!request.url.startsWith(environment.apiUrl) || isSessionRequest(request)) return next(request);
  const session = inject(LearningSession);
  const withToken = () => session.accessToken() ? request.clone({ setHeaders: { Authorization: `Bearer ${session.accessToken()}` } }) : request;
  return from(session.accessToken() ? Promise.resolve(true) : session.refresh()).pipe(
    switchMap(() => next(withToken())),
    catchError(error => {
      if (!(error instanceof HttpErrorResponse) || error.status !== 401) return throwError(() => error);
      return from(session.refresh()).pipe(switchMap(renewed => renewed ? next(withToken()) : throwError(() => error)));
    })
  );
};

/** Pages behind sign-in: a reload renews the session from the cookie first. */
export const signedInGuard: CanActivateFn = async (_route, state) => {
  const session = inject(LearningSession);
  const router = inject(Router);
  if (session.signedIn() || await session.refresh()) return true;
  return router.createUrlTree(['/giris'], { queryParams: state.url && state.url !== '/' ? { donus: state.url } : {} });
};

/** 11.12.2026: the home address shows the site to a visitor and the panel to a signed-in student. */
export const visitorOnly: CanMatchFn = async () => {
  const session = inject(LearningSession);
  return !(session.signedIn() || await session.refresh());
};

/** A message a student can act on, from any failed call. */
export function problem(error: unknown, fallback = 'Bir şeyler ters gitti. Biraz sonra yeniden dene.'): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 0) return 'Sunucuya ulaşılamadı. Bağlantını denetleyip yeniden dene.';
    if (error.status === 401) return 'Oturumun sona erdi. Yeniden giriş yap.';
    if (error.status === 404) return 'Aradığın içerik bulunamadı ya da paketinde yok.';
    if (error.status === 429) return 'Çok sık deneme yapıldı. Biraz bekleyip yeniden dene.';
    const body = error.error as { detail?: string; message?: string; Message?: string } | null;
    const text = body?.detail ?? body?.message ?? body?.Message;
    if (typeof text === 'string' && text && error.status < 500) return text;
    if (error.status === 503) return 'Hizmet şu anda yanıt vermiyor. Biraz sonra yeniden dene.';
    return fallback;
  }
  return error instanceof Error && error.message ? error.message : fallback;
}
