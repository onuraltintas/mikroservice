import type { SiteAnalyticsConfig } from '../../../../src/app/core/services/site-analytics.service';

/** GA4 sees only the public site and the sign-in and sign-up pages, never the panel or token links (18.12.2026). */
export const MAXKAMPUS_TRACKED_PATH = /^\/(?:$|fiyatlar$|ozellikler$|sss$|iletisim$|blog(?:\/[a-z0-9-]+)?$|sayfa\/[a-z0-9-]+$|yasal\/[a-z0-9-]+$|giris$|kayit$)/;

export const MAXKAMPUS_ANALYTICS_CONFIG: SiteAnalyticsConfig = { isTracked: path => MAXKAMPUS_TRACKED_PATH.test(path), cookiePolicyLink: '/yasal/cookies' };
