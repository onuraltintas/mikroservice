import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { ApplicationConfig, inject, provideAppInitializer, provideZonelessChangeDetection } from '@angular/core';
import { provideRouter, withComponentInputBinding, withInMemoryScrolling, withViewTransitions } from '@angular/router';
import { APP_ROUTES } from './app.routes';
import { offlineWhenPrerendering } from './core/prerender';
import { SessionService, authInterceptor } from './core/session.service';
import { ThemeService } from './core/theme.service';
import { provideIcons } from './icons';

export const appConfig: ApplicationConfig = {
  providers: [
    provideZonelessChangeDetection(),
    provideRouter(APP_ROUTES, withComponentInputBinding(), withViewTransitions({ skipInitialTransition: true }),
      withInMemoryScrolling({ scrollPositionRestoration: 'top', anchorScrolling: 'enabled' })),
    provideHttpClient(withInterceptors([offlineWhenPrerendering, authInterceptor])),
    provideIcons(),
    provideAppInitializer(() => { inject(ThemeService); return inject(SessionService).init(); })
  ]
};
