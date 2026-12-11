import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { environment } from '../environments/environment';
import { LearningSession } from './session';

const AUTH = `${environment.apiUrl}/auth`;

/** 11.12.2026: the texts a maxöğren sign-up accepts, each at its current published version (Identity's policy). */
export const LEARNING_LEGAL_SLUGS = ['kvkk', 'privacy', 'learning-terms'] as const;

export interface LegalPage { slug: string; title: string; content: string; version: number }
export interface LegalAcceptance { slug: string; version: number }
/** "sent": a verification e-mail went out; "notRequired": an existing, verified account joined maxöğren. */
export interface RegistrationOutcome { userId: string; verificationEmail: 'sent' | 'notRequired' }
export interface StudentSignUp {
  firstName: string; lastName: string; email: string; password: string; legalAcceptances: LegalAcceptance[]; mfaCode?: string | null;
}

export const PASSWORD_RULE = 'En az 8 karakter; büyük ve küçük harf, rakam ve bir işaret (örnek: !).';
export function passwordLooksValid(value: string): boolean {
  return value.length >= 8 && value.length <= 128 && /[A-Z]/.test(value) && /[a-z]/.test(value) && /\d/.test(value) && /[^A-Za-z0-9]/.test(value);
}

/** Identity's error code ({ code } or { error: { code } }), when there is one. */
export function problemCode(error: unknown): string | null {
  if (!(error instanceof HttpErrorResponse)) return null;
  const body = error.error as { code?: unknown; error?: { code?: unknown } } | null;
  const code = body?.code ?? body?.error?.code;
  return typeof code === 'string' ? code : null;
}

/**
 * 11.12.2026: a student opens a maxöğren account here, as on maxkoç and Hızlı Okuma: a new account gets a verification
 * e-mail; an account of another product joins maxöğren with its own password (and its code when it has two-step sign-in).
 */
@Injectable({ providedIn: 'root' })
export class SignUpApi {
  private readonly http = inject(HttpClient);
  private readonly session = inject(LearningSession);

  async legal(slug: string): Promise<LegalPage> {
    return (await firstValueFrom(this.http.get<{ data: LegalPage }>(`${environment.apiUrl}/platform/legal-pages/${encodeURIComponent(slug)}`))).data;
  }

  async register(request: StudentSignUp): Promise<RegistrationOutcome> {
    const headers = await this.captcha('auth_register');
    const { mfaCode, ...account } = request;
    // An existing account with two-step sign-in joins with its code (Identity's join; a plain sign-up has no code field).
    return firstValueFrom(mfaCode
      ? this.http.post<RegistrationOutcome>(`${AUTH}/learning/register/join`,
        { email: account.email, password: account.password, account: 'student', mfaCode, legalAcceptances: account.legalAcceptances }, { headers })
      : this.http.post<RegistrationOutcome>(`${AUTH}/learning/register/student`, { ...account, phone: null }, { headers }));
  }

  async resendVerification(email: string): Promise<void> {
    await firstValueFrom(this.http.post<void>(`${AUTH}/resend-verification-email`, { email, product: 'learning' }, { headers: await this.captcha('auth_recovery') }));
  }

  async forgotPassword(email: string): Promise<void> {
    await firstValueFrom(this.http.post<void>(`${AUTH}/forgot-password`, { email, product: 'learning' }, { headers: await this.captcha('auth_recovery') }));
  }

  resetPassword(email: string, token: string, newPassword: string): Promise<void> {
    return firstValueFrom(this.http.post<void>(`${AUTH}/reset-password`, { email, token, newPassword }));
  }

  confirmEmail(userId: string, token: string): Promise<{ status: 'confirmed' | 'alreadyConfirmed' }> {
    return firstValueFrom(this.http.post<{ status: 'confirmed' | 'alreadyConfirmed' }>(`${AUTH}/confirm-email`, { userId, token, product: 'learning' }));
  }

  private async captcha(action: string): Promise<Record<string, string>> {
    const token = await this.session.captchaToken(action);
    return token ? { 'X-Auth-Recaptcha-Token': token } : {};
  }
}
