import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { CookieConsentComponent } from '../../shared/components/cookie-consent/cookie-consent.component';
import { SPEED_READING_TRACKED_PATH, SiteAnalyticsService } from './site-analytics.service';

describe('SiteAnalyticsService (GA4, 18.12.2026)', () => {
  beforeEach(() => { localStorage.clear(); TestBed.resetTestingModule(); TestBed.configureTestingModule({ providers: [provideRouter([])] }); });

  it('measures the public site and never a panel or token link', () => {
    for (const path of ['/', '/hakkimizda', '/fiyatlandirma', '/sss', '/blog', '/blog/hizli-okuma', '/legal/cookies', '/auth/register', '/hizli-okuma-nedir'])
      expect(SPEED_READING_TRACKED_PATH.test(path)).withContext(path).toBe(true);
    for (const path of ['/student', '/student/dashboard', '/teacher', '/admin', '/parent/dashboard', '/auth/reset-password', '/newsletter/confirm', '/veli-baglantisi', '/odeme'])
      expect(SPEED_READING_TRACKED_PATH.test(path)).withContext(path).toBe(false);
  });

  it('shows no banner and loads nothing off masterhizliokuma.com', () => {
    const analytics = TestBed.inject(SiteAnalyticsService);
    expect(analytics.measurementId()).toBeNull();
    expect(analytics.needsChoice()).toBe(false);
    const fixture = TestBed.createComponent(CookieConsentComponent);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="cookie-consent"]')).toBeNull();
    expect(document.querySelector('script[src*="googletagmanager"]')).toBeNull();
  });

  it('asks on the site address and remembers a refusal', () => {
    const analytics = TestBed.inject(SiteAnalyticsService);
    analytics.measurementId.set('G-DJ9PNDMXL5');
    const fixture = TestBed.createComponent(CookieConsentComponent);
    fixture.detectChanges();
    const banner = fixture.nativeElement.querySelector('[data-testid="cookie-consent"]') as HTMLElement;
    expect(banner.textContent).toContain('Google Analytics');
    (banner.querySelector('[data-testid="consent-deny"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="cookie-consent"]')).toBeNull();
    expect(JSON.parse(localStorage.getItem('eduivme.cookie-consent.v1')!).analytics).toBe(false);
    expect(document.querySelector('script[src*="googletagmanager"]')).toBeNull();
  });
});
