import type { SiteAnalyticsConfig } from '../../../../src/app/core/services/site-analytics.service';

/** GA4 sees the visitor's landing page and the sign-in, sign-up and legal pages; the student's own panel never (18.12.2026). */
export const MAXOGREN_TRACKED_PATH = /^\/(?:giris$|kayit$|yasal\/[a-z0-9-]+$)/;

/** "/" is the landing page for a visitor and the student's home once signed in, so it is measured only for a visitor. */
export function maxogrenAnalyticsConfig(session: { signedIn(): boolean }): SiteAnalyticsConfig {
  return { isTracked: path => path === '/' ? !session.signedIn() : MAXOGREN_TRACKED_PATH.test(path), cookiePolicyLink: '/yasal/cookies' };
}
