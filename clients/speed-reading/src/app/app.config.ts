import { ApplicationConfig, ErrorHandler, inject, provideAppInitializer, provideBrowserGlobalErrorListeners, provideZoneChangeDetection, LOCALE_ID } from '@angular/core';
import { provideRouter, withRouterConfig } from '@angular/router';
import { provideHttpClient, withInterceptors, withFetch } from '@angular/common/http';
import { provideAnimationsAsync } from '@angular/platform-browser/animations/async';
import { provideCharts, withDefaultRegisterables } from 'ng2-charts';
import { MatPaginatorIntl } from '@angular/material/paginator';
import { MAT_DATE_LOCALE } from '@angular/material/core';
import { registerLocaleData } from '@angular/common';
import localeTr from '@angular/common/locales/tr';

import { routes } from './app.routes';
import { authInterceptor } from './core/interceptors/auth.interceptor';
import { authRecaptchaInterceptor } from './core/interceptors/auth-recaptcha.interceptor';
import { errorInterceptor } from './core/interceptors/error.interceptor';
import { apiResponseInterceptor } from './core/interceptors/api-response.interceptor';
import { GlobalErrorHandler } from './core/handlers/global-error.handler';
import { TurkishPaginatorIntl } from './core/services/turkish-paginator-intl.service';
import { AuthService } from './core/services/auth.service';

// Register Turkish locale globally
registerLocaleData(localeTr);

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideZoneChangeDetection({ eventCoalescing: true }),
    // Angular 22 defaults to 'always'; keep the pre-22 parameter inheritance.
    provideRouter(routes, withRouterConfig({ paramsInheritanceStrategy: 'emptyOnly' })),
    provideAppInitializer(() => inject(AuthService).initializeSession()),
    provideHttpClient(
      withInterceptors([apiResponseInterceptor, authInterceptor, errorInterceptor, authRecaptchaInterceptor]),
      withFetch()
    ),
    provideAnimationsAsync(),
    provideCharts(withDefaultRegisterables()),
    { provide: MatPaginatorIntl, useClass: TurkishPaginatorIntl },
    { provide: MAT_DATE_LOCALE, useValue: 'tr-TR' },
    { provide: LOCALE_ID, useValue: 'tr-TR' },
    { provide: ErrorHandler, useClass: GlobalErrorHandler }
  ]
};
