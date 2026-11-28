import { DOCUMENT, isPlatformBrowser } from '@angular/common';
import { HttpBackend, HttpClient } from '@angular/common/http';
import { Injectable, PLATFORM_ID, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

interface Config { enabled: boolean; siteKey: string | null; }
interface RecaptchaWindow extends Window { grecaptcha?: { ready(cb: () => void): void; execute(siteKey: string, o: { action: string }): Promise<string> }; }

/**
 * 28.11.2026: the invisible reCAPTCHA v3 check of the contact form. The site key comes from Identity's public
 * configuration (the platform's one key); Google's script loads only when the form is sent, not on every page.
 * When the platform has the check switched off, no token is sent and the service lets the message through.
 */
@Injectable({ providedIn: 'root' })
export class RecaptchaService {
  private readonly document = inject(DOCUMENT);
  private readonly browser = isPlatformBrowser(inject(PLATFORM_ID));
  private readonly http = new HttpClient(inject(HttpBackend));
  private config?: Promise<Config>;
  private script?: Promise<void>;

  async token(action: string): Promise<string | null> {
    if (!this.browser) return null;
    this.config ??= firstValueFrom(this.http.get<Config>('/api/auth/captcha-config')).catch(e => { this.config = undefined; throw e; });
    const config = await this.config;
    if (!config.enabled) return null;
    if (!config.siteKey) throw new Error('Güvenlik doğrulaması yapılandırılmamış.');
    await this.load(config.siteKey);
    const token = await (window as RecaptchaWindow).grecaptcha?.execute(config.siteKey, { action });
    if (!token) throw new Error('Güvenlik doğrulaması tamamlanamadı.');
    return token;
  }

  private load(siteKey: string): Promise<void> {
    const w = window as RecaptchaWindow;
    this.script ??= new Promise<void>((resolve, reject) => {
      const ready = () => (w.grecaptcha ? w.grecaptcha.ready(resolve) : reject(new Error('Güvenlik doğrulaması başlatılamadı.')));
      if (w.grecaptcha) return ready();
      const s = this.document.createElement('script');
      s.src = `https://www.google.com/recaptcha/api.js?render=${encodeURIComponent(siteKey)}&hl=tr`;
      s.async = true;
      s.onload = ready;
      s.onerror = () => { this.script = undefined; reject(new Error('Güvenlik doğrulaması yüklenemedi.')); };
      this.document.head.appendChild(s);
    });
    return this.script;
  }
}
