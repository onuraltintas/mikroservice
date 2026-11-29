import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { vi } from 'vitest';
import { AuthRecaptchaService } from '../../core/auth/auth-recaptcha.service';
import { SiteContactFormComponent } from './site-contact-form.component';
import { linkToken, safeMapUrl, siteFieldErrors, siteProblemText, telHref } from './site-forms';
import { SiteContactDetailsComponent } from './site-contact-details.component';
import { SiteNewsletterFormComponent } from './site-newsletter-form.component';
import { SiteNewsletterResultComponent } from './site-newsletter-result.component';

/** The shared contact form and newsletter of the four sites (28.11.2026). */
describe('site forms', () => {
  const recaptcha = { createToken: vi.fn(async () => 'robot-token') };

  let http: HttpTestingController | null = null;

  function setup(query: Record<string, string> = {}) {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: AuthRecaptchaService, useValue: recaptcha },
        { provide: ActivatedRoute, useValue: { queryParamMap: new BehaviorSubject(convertToParamMap(query)) } }
      ]
    });
    http = TestBed.inject(HttpTestingController);
    return http;
  }

  afterEach(() => { http?.verify(); http = null; });

  it('reads the link token of new (token) and old maxkampüs (t) e-mails, and refuses broken ones', () => {
    expect(linkToken(convertToParamMap({ token: 'Abc_def-0123456789abcdef' }))).toBe('Abc_def-0123456789abcdef');
    expect(linkToken(convertToParamMap({ t: 'a'.repeat(64) }))).toBe('a'.repeat(64));
    expect(linkToken(convertToParamMap({ token: 'kısa' }))).toBeNull();
    expect(linkToken(convertToParamMap({ token: '<script>alert(1)</script>xxxxxxxx' }))).toBeNull();
  });

  it('shows the service’s own words and field errors', () => {
    const error = new HttpErrorResponse({ status: 400, error: { detail: 'Düzeltin.', errors: { Email: ['Geçerli bir e-posta adresi yazın.'] } } });
    expect(siteProblemText(error, 'yedek')).toBe('Düzeltin.');
    expect(siteFieldErrors(error)).toEqual({ email: 'Geçerli bir e-posta adresi yazın.' });
    expect(siteProblemText(new HttpErrorResponse({ status: 0 }), 'yedek')).toContain('Bağlantı kurulamadı');
  });

  it('sends a contact message with the robot test, consent and the hidden field', async () => {
    const http = setup();
    const fixture = TestBed.createComponent(SiteContactFormComponent);
    fixture.componentRef.setInput('site', 'maxkoc');
    fixture.detectChanges();
    const form = fixture.componentInstance;

    await form.send();
    expect(form.errors()).toEqual(expect.objectContaining({ name: expect.any(String), email: expect.any(String), message: expect.any(String), consent: expect.any(String) }));

    Object.assign(form, { name: 'TEST Kişi', email: 'test@example.com', message: 'TEST: bir sorum var, yanıtlar mısınız?', consent: true });
    const sending = form.send();
    const request = await vi.waitFor(() => http.expectOne('/api/site/sites/maxkoc/contact'));
    expect(request.request.body).toEqual(expect.objectContaining({ name: 'TEST Kişi', consent: true, captchaToken: 'robot-token', website: '', phone: null }));
    expect(recaptcha.createToken).toHaveBeenCalledWith('site_contact');
    request.flush(null, { status: 202, statusText: 'Accepted' });
    await sending;
    expect(form.sent()).toBe(true);
  });

  it('opens the newsletter form only when the consent texts are published, and sends their versions', async () => {
    const http = setup();
    const fixture = TestBed.createComponent(SiteNewsletterFormComponent);
    fixture.componentRef.setInput('site', 'eduivme');
    fixture.detectChanges();
    http.expectOne('/api/site/sites/eduivme/newsletter/terms').flush({ available: true, privacyVersion: 3, consentVersion: 1, consentSlug: 'eduivme-newsletter-consent' });
    await fixture.whenStable();
    fixture.detectChanges();
    const consentLink = fixture.nativeElement.querySelector('a[href="/legal/eduivme-newsletter-consent"]');
    expect(consentLink).not.toBeNull();

    const form = fixture.componentInstance;
    Object.assign(form, { email: 'test@example.com', consent: true });
    const sending = form.submit();
    const request = await vi.waitFor(() => http.expectOne('/api/site/sites/eduivme/newsletter'));
    expect(request.request.body).toEqual(expect.objectContaining({ privacyVersion: 3, consentVersion: 1, captchaToken: 'robot-token', consent: true }));
    request.flush(null, { status: 202, statusText: 'Accepted' });
    await sending;
    expect(form.sent()).toBe(true);
  });

  it('says the newsletter is closed while a consent text is unpublished', async () => {
    const http = setup();
    const fixture = TestBed.createComponent(SiteNewsletterFormComponent);
    fixture.componentRef.setInput('site', 'maxkampus');
    fixture.detectChanges();
    http.expectOne('/api/site/sites/maxkampus/newsletter/terms').flush({ available: false, privacyVersion: 3, consentVersion: null, consentSlug: 'maxkampus-newsletter-consent' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Bülten aboneliği şu an kapalı');
    expect(fixture.nativeElement.querySelector('form')).toBeNull();
  });

  it('confirms or leaves only when the reader presses the button', async () => {
    const http = setup({ token: 'Abc_def-0123456789abcdef' });
    const fixture = TestBed.createComponent(SiteNewsletterResultComponent);
    fixture.componentRef.setInput('site', 'masterhizliokuma');
    fixture.componentRef.setInput('mode', 'leave');
    fixture.detectChanges();
    http.expectNone('/api/site/sites/masterhizliokuma/newsletter/unsubscribe');
    expect(fixture.nativeElement.textContent).toContain('Master Hızlı Okuma bülteninden ayrılmak');

    const leaving = fixture.componentInstance.run();
    const request = http.expectOne('/api/site/sites/masterhizliokuma/newsletter/unsubscribe');
    expect(request.request.body).toEqual({ token: 'Abc_def-0123456789abcdef' });
    request.flush(null, { status: 204, statusText: 'No Content' });
    await leaving;
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Bültenden ayrıldınız');
  });

  it('shows the contact details as links and nothing when there are none', async () => {
    const controller = setup();
    const fixture = TestBed.createComponent(SiteContactDetailsComponent);
    fixture.componentRef.setInput('site', 'maxkoc');
    fixture.detectChanges();
    controller.expectOne('/api/site/sites/maxkoc/contact-details').flush({
      email: 'bilgi@example.com', phone: '+90 (212) 000 00 00', address: 'Örnek Mah.\nİstanbul', workingHours: null, mapUrl: 'https://maps.app.goo.gl/ornek'
    });
    await new Promise(resolve => setTimeout(resolve));
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('a[href="mailto:bilgi@example.com"]')).not.toBeNull();
    expect(root.querySelector('a[href="tel:+902120000000"]')).not.toBeNull();
    const map = root.querySelector('a[target="_blank"]') as HTMLAnchorElement;
    expect(map.getAttribute('href')).toBe('https://maps.app.goo.gl/ornek');
    expect(map.rel).toContain('noopener');
    expect(root.textContent).not.toContain('Çalışma saatleri');

    const empty = TestBed.createComponent(SiteContactDetailsComponent);
    empty.componentRef.setInput('site', 'eduivme');
    empty.detectChanges();
    controller.expectOne('/api/site/sites/eduivme/contact-details').flush({ email: null, phone: null, address: null, workingHours: null, mapUrl: 'javascript:alert(1)' });
    await new Promise(resolve => setTimeout(resolve));
    empty.detectChanges();
    expect((empty.nativeElement as HTMLElement).querySelector('[data-testid="site-contact-details"]')).toBeNull();
    expect(safeMapUrl('http://maps.google.com')).toBeNull();
    expect(telHref('0 850 000 00 00')).toBe('tel:08500000000');
  });
});
