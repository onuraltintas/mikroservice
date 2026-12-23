import { provideHttpClient, withInterceptors, withXhr } from '@angular/common/http';
import { ApplicationConfig, inject, provideAppInitializer, provideZonelessChangeDetection } from '@angular/core';
import { provideRouter, withComponentInputBinding, withInMemoryScrolling, withRouterConfig, withViewTransitions } from '@angular/router';
import { APP_ROUTES } from './app.routes';
import { offlineWhenPrerendering } from './core/prerender';
import { SessionService, authInterceptor } from './core/session.service';
import { ThemeService } from './core/theme.service';
import { provideIcons } from './icons';

export const appConfig: ApplicationConfig = {
  providers: [
    provideZonelessChangeDetection(),
    provideRouter(APP_ROUTES, withComponentInputBinding(), withViewTransitions({ skipInitialTransition: true }),
      withInMemoryScrolling({ scrollPositionRestoration: 'top', anchorScrolling: 'enabled' }),
      // Angular 22 defaults to 'always'; keep the pre-22 parameter inheritance.
      withRouterConfig({ paramsInheritanceStrategy: 'emptyOnly' })),
    provideHttpClient(withXhr(), withInterceptors([offlineWhenPrerendering, authInterceptor])),
    provideIcons(),
    provideAppInitializer(() => { inject(ThemeService); return inject(SessionService).init(); })
  ]
};
