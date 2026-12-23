import { registerLocaleData } from '@angular/common';
import { provideHttpClient, withFetch, withInterceptors } from '@angular/common/http';
import localeTr from '@angular/common/locales/tr';
import { ApplicationConfig, LOCALE_ID, inject, provideZonelessChangeDetection } from '@angular/core';
import { provideRouter, withComponentInputBinding, withInMemoryScrolling, withRouterConfig } from '@angular/router';
import { GoogleLoginProvider, SOCIAL_AUTH_CONFIG, SocialAuthServiceConfig } from '@abacritt/angularx-social-login';
import { environment } from '../environments/environment';
import { routes } from './app.routes';
import { LearningSession, learningAuthInterceptor } from './session';
import { SITE_ANALYTICS_CONFIG } from '../../../../src/app/core/services/site-analytics.service';
import { maxogrenAnalyticsConfig } from './analytics';

registerLocaleData(localeTr);

export const appConfig: ApplicationConfig = {
  providers: [
    provideZonelessChangeDetection(),
    { provide: SITE_ANALYTICS_CONFIG, useFactory: () => maxogrenAnalyticsConfig(inject(LearningSession)) },
    { provide: LOCALE_ID, useValue: 'tr' },
    // Angular 22 defaults to 'always'; keep the pre-22 parameter inheritance.
    provideRouter(routes, withComponentInputBinding(), withInMemoryScrolling({ scrollPositionRestoration: 'enabled' }),
      withRouterConfig({ paramsInheritanceStrategy: 'emptyOnly' })),
    provideHttpClient(withFetch(), withInterceptors([learningAuthInterceptor])),
    // 11.12.2026: "Google ile devam et" on sign-in and sign-up, as on maxkampüs (no One Tap).
    {
      provide: SOCIAL_AUTH_CONFIG,
      useValue: {
        autoLogin: false,
        lang: 'tr',
        providers: [{ id: GoogleLoginProvider.PROVIDER_ID, provider: new GoogleLoginProvider(environment.googleClientId, { oneTapEnabled: false }) }],
        onError: error => console.warn('Google sign-in could not start.', error)
      } as SocialAuthServiceConfig
    }
  ]
};
