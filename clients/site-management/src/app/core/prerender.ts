import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { PLATFORM_ID, inject } from '@angular/core';
import { isPlatformServer } from '@angular/common';
import { throwError } from 'rxjs';

/**
 * 28.11.2026: the public pages are prerendered at build time for search engines and link previews. There is no API
 * then: every request fails at once (as when offline), so pages render their built-in text and the browser loads
 * the live data (company details, sign-in) after start.
 */
export const offlineWhenPrerendering: HttpInterceptorFn = (request, next) =>
  isPlatformServer(inject(PLATFORM_ID))
    ? throwError(() => new HttpErrorResponse({ status: 0, statusText: 'Prerendering', url: request.url }))
    : next(request);
