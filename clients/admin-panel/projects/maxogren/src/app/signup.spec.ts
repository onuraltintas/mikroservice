import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { SocialAuthService } from '@abacritt/angularx-social-login';
import { Subject } from 'rxjs';
import { GoogleSignup } from './account/google';
import { LegalConsentComponent, consentText } from './account/legal-consent';
import { GoogleFinishPage, RegisterPage, VerifyEmailPage } from './pages/account.pages';

const tick = () => new Promise(resolve => setTimeout(resolve));

// 11.12.2026: maxöğren sign-up, as on maxkoç, Hızlı Okuma and maxkampüs: a three-step wizard, Google, verification.
describe('maxöğren kayıt', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([]),
      { provide: SocialAuthService, useValue: { authState: new Subject(), initState: new Subject() } }] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const legal = () => {
    for (const [slug, title, version] of [['kvkk', 'KVKK Aydınlatma Metni', 3], ['privacy', 'Gizlilik Politikası', 2], ['learning-terms', 'maxöğren Kullanım Koşulları', 1]] as const)
      http.expectOne(`/api/platform/legal-pages/${slug}`).flush({ data: { slug, title, content: 'Metin', version } });
  };
  const acceptances = [{ slug: 'kvkk', version: 3 }, { slug: 'privacy', version: 2 }, { slug: 'learning-terms', version: 1 }];

  it('goes step by step: name and e-mail, the password twice, then the texts; then asks to verify the e-mail', async () => {
    const fixture = TestBed.createComponent(RegisterPage);
    fixture.detectChanges();
    const page = fixture.componentInstance;
    await page.next();
    expect(page.errors()['stage']).toContain('seç');
    page.stage = 'lgs';
    await page.next();
    expect(page.step()).toBe(1);
    expect(localStorage.getItem('maxogren.goal')).toBe('lgs');
    await page.next();
    expect(page.step()).toBe(1);
    expect(page.errors()['firstName']).toContain('Adını');
    Object.assign(page, { firstName: 'Deneme', lastName: 'Öğrenci', email: 'ogrenci@example.test' });
    await page.next();
    expect(page.step()).toBe(2);
    Object.assign(page, { password: 'Sifre!123', again: 'Sifre!124' });
    await page.next();
    expect(page.errors()['again']).toContain('aynı değil');
    page.again = 'Sifre!123';
    await page.next();
    expect(page.step()).toBe(3);
    fixture.detectChanges();
    legal();
    await tick(); fixture.detectChanges();
    await page.next();
    expect(page.errors()['legal']).toContain('onayla');

    const consent = fixture.debugElement.query(el => el.componentInstance instanceof LegalConsentComponent).componentInstance as LegalConsentComponent;
    for (const p of consent.pages()) consent.toggle(p, true);
    expect(page.legal()).toEqual(acceptances);
    const sending = page.next();
    await tick();
    http.expectOne('/api/auth/captcha-config').flush({ enabled: false, siteKey: null });
    await tick();
    const request = http.expectOne('/api/auth/learning/register/student');
    expect(request.request.body).toEqual({ firstName: 'Deneme', lastName: 'Öğrenci', email: 'ogrenci@example.test', password: 'Sifre!123', phone: null, legalAcceptances: acceptances });
    request.flush({ userId: 'u1', verificationEmail: 'sent' });
    await sending; fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('E-postanı doğrula');
  });

  it('asks the existing account\'s code when it has two-step sign-in', async () => {
    const fixture = TestBed.createComponent(RegisterPage);
    const page = fixture.componentInstance;
    Object.assign(page, { firstName: 'A', lastName: 'B', email: 'a@example.test', password: 'Eski-Sifre1', again: 'Eski-Sifre1' });
    page.step.set(3); page.legal.set(acceptances);
    const sending = page.next();
    await tick();
    http.expectOne('/api/auth/captcha-config').flush({ enabled: false, siteKey: null });
    await tick();
    http.expectOne('/api/auth/learning/register/student').flush({ code: 'Auth.ExistingAccountMfaRequired', detail: 'Mevcut hesabının altı haneli kodunu yaz.' }, { status: 400, statusText: 'Bad Request' });
    await sending;
    fixture.detectChanges(); await tick();
    for (const r of http.match(req => req.url.startsWith('/api/platform/legal-pages/'))) r.flush({ data: { slug: 'x', title: 'x', content: 'x', version: 1 } });
    expect(page.needsCode()).toBe(true);
    expect(page.error()).toContain('altı haneli');
  });

  it('writes the texts without "metni metnini"', () => {
    expect('KVKK Aydınlatma Metni' + consentText('KVKK Aydınlatma Metni', false)).toBe("KVKK Aydınlatma Metni'ni okudum.");
    expect('Gizlilik Politikası' + consentText('Gizlilik Politikası', false)).toBe('Gizlilik Politikası metnini okudum.');
    expect('maxöğren Kullanım Koşulları' + consentText('maxöğren Kullanım Koşulları', true)).toBe('maxöğren Kullanım Koşulları metnini kabul ediyorum.');
  });

  it('closes the texts step when a text is not published', async () => {
    const fixture = TestBed.createComponent(LegalConsentComponent);
    fixture.detectChanges();
    http.expectOne('/api/platform/legal-pages/kvkk').flush({ data: { slug: 'kvkk', title: 'KVKK', content: 'x', version: 1 } });
    http.expectOne('/api/platform/legal-pages/privacy').flush({ data: { slug: 'privacy', title: 'Gizlilik', content: 'x', version: 1 } });
    http.expectOne('/api/platform/legal-pages/learning-terms').flush({}, { status: 404, statusText: 'Not Found' });
    await tick(); fixture.detectChanges();
    expect(fixture.componentInstance.error()).toContain('kayıt kapalı');
  });

  it('finishes a Google sign-up with the texts and signs in', async () => {
    TestBed.inject(GoogleSignup).start('reg-token');
    const router = TestBed.inject(Router);
    const navigate = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    const fixture = TestBed.createComponent(GoogleFinishPage);
    fixture.detectChanges();
    legal();
    const page = fixture.componentInstance;
    page.legal.set(acceptances);
    const sending = page.submit();
    await tick();
    http.expectOne('/api/auth/captcha-config').flush({ enabled: false, siteKey: null });
    await tick();
    const request = http.expectOne('/api/auth/learning/google-register-complete');
    expect(request.request.body).toEqual({ registrationToken: 'reg-token', legalAcceptances: acceptances });
    request.flush({ requiresMfa: true, mfaChallengeToken: 'c' });
    await sending;
    expect(navigate).toHaveBeenCalledWith('/giris');
    expect(TestBed.inject(GoogleSignup).token()).toBeNull();
  });

  it('confirms the e-mail from the link, then offers sign-in', async () => {
    const fixture = TestBed.createComponent(VerifyEmailPage);
    fixture.componentRef.setInput('userId', 'u1');
    fixture.componentRef.setInput('token', 't1');
    fixture.detectChanges();
    const confirm = http.expectOne('/api/auth/confirm-email');
    expect(confirm.request.body).toEqual({ userId: 'u1', token: 't1', product: 'learning' });
    confirm.flush({ status: 'confirmed' });
    await tick(); fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('doğrulandı');
    expect(el.querySelector('a.ds-btn[href="/giris"]')?.textContent).toContain('Giriş yap');
  });

  it('sends a new link when the verification link has expired', async () => {
    const fixture = TestBed.createComponent(VerifyEmailPage);
    fixture.componentRef.setInput('userId', 'u1');
    fixture.componentRef.setInput('token', 't1');
    fixture.detectChanges();
    http.expectOne('/api/auth/confirm-email').flush({ code: 'User.TokenExpired' }, { status: 400, statusText: 'Bad Request' });
    await tick(); fixture.detectChanges();
    const page = fixture.componentInstance;
    expect(page.message()).toContain('süresi dolmuş');
    page.email = 'a@example.test';
    const sending = page.resend();
    await tick();
    http.expectOne('/api/auth/captcha-config').flush({ enabled: false, siteKey: null });
    await tick();
    const resend = http.expectOne('/api/auth/resend-verification-email');
    expect(resend.request.body).toEqual({ email: 'a@example.test', product: 'learning' });
    resend.flush(null);
    await sending;
    expect(page.resent()).toBe(true);
  });
});
