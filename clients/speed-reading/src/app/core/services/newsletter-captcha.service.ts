import { Injectable, inject } from '@angular/core';
import { AuthRecaptchaService } from './auth-recaptcha.service';

/**
 * 28.11.2026: the newsletter is the shared one of the four sites (site-service), which asks Identity to check the robot
 * test. The token comes from Identity's key, with the action site-service expects.
 */
@Injectable({ providedIn: 'root' })
export class NewsletterCaptchaService {
  private readonly recaptcha = inject(AuthRecaptchaService);

  async createToken(): Promise<string | undefined> {
    return (await this.recaptcha.createToken('newsletter_subscribe')) ?? undefined;
  }
}
