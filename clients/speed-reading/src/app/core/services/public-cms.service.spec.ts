import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { LanguageService } from './language.service';
import { PublicCmsService } from './public-cms.service';

describe('PublicCmsService newsletter', () => {
  let service: PublicCmsService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        PublicCmsService,
        { provide: LanguageService, useValue: { currentLanguage: () => 'tr' } },
        provideHttpClient(withXhr()),
        provideHttpClientTesting()
      ]
    });
    service = TestBed.inject(PublicCmsService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  // 28.11.2026: the contact form and the newsletter are the shared ones of the four sites (site-service).
  it('sends explicit consent, the shared privacy version and bot signals to the shared newsletter', () => {
    const payload = {
      email: 'reader@example.com',
      consentGiven: true,
      privacyPolicyVersion: 4,
      newsletterConsentVersion: 2,
      honeypot: '',
      recaptchaToken: 'captcha-token'
    };

    service.subscribeNewsletter(payload).subscribe();

    const request = http.expectOne('/api/site/sites/masterhizliokuma/newsletter');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      email: 'reader@example.com', consent: true, captchaToken: 'captcha-token', source: 'site',
      privacyVersion: 4, consentVersion: 2, website: ''
    });
    request.flush(null, { status: 202, statusText: 'Accepted' });
  });

  it('confirms an email address only through the explicit confirmation endpoint', () => {
    service.confirmNewsletterSubscription('opaque-token').subscribe();

    const request = http.expectOne('/api/site/sites/masterhizliokuma/newsletter/confirm');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ token: 'opaque-token' });
    request.flush(null, { status: 204, statusText: 'No Content' });
  });

  it('unsubscribes only through the explicit unsubscribe endpoint', () => {
    service.unsubscribeNewsletter('opaque-token').subscribe();

    const request = http.expectOne('/api/site/sites/masterhizliokuma/newsletter/unsubscribe');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ token: 'opaque-token' });
    request.flush(null, { status: 204, statusText: 'No Content' });
  });

  it('sends a contact message to the shared contact form', () => {
    service.submitContact({ name: 'TEST', email: 'test@example.com', phone: null, message: 'TEST mesajı yazıyorum.', consent: true, captchaToken: 't', website: '' }).subscribe();

    const request = http.expectOne('/api/site/sites/masterhizliokuma/contact');
    expect(request.request.body).toEqual(jasmine.objectContaining({ consent: true, organization: null, captchaToken: 't' }));
    request.flush(null, { status: 202, statusText: 'Accepted' });
  });
});
