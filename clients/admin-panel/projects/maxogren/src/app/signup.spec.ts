import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { RegisterPage, VerifyEmailPage } from './pages/account.pages';

const tick = () => new Promise(resolve => setTimeout(resolve));

// 11.12.2026: maxöğren sign-up, as on maxkoç and Hızlı Okuma.
describe('maxöğren kayıt', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const legal = () => {
    for (const [slug, version] of [['kvkk', 3], ['privacy', 2], ['learning-terms', 1]] as const)
      http.expectOne(`/api/platform/legal-pages/${slug}`).flush({ data: { slug, title: slug, content: 'Metin', version } });
  };

  it('needs the three texts, then opens a maxöğren student account and asks to verify the e-mail', async () => {
    const fixture = TestBed.createComponent(RegisterPage);
    fixture.detectChanges();
    legal();
    await tick(); fixture.detectChanges();
    const page = fixture.componentInstance;
    Object.assign(page, { firstName: 'Deneme', lastName: 'Öğrenci', email: 'ogrenci@example.test', password: 'Sifre!123', again: 'Sifre!123' });
    await page.submit();
    expect(page.errors()['legal']).toContain('onayla');

    for (const p of page.pages()) page.toggle(p, true);
    const sending = page.submit();
    await tick();
    http.expectOne('/api/auth/captcha-config').flush({ enabled: false, siteKey: null });
    await tick();
    const request = http.expectOne('/api/auth/learning/register/student');
    expect(request.request.body).toEqual({ firstName: 'Deneme', lastName: 'Öğrenci', email: 'ogrenci@example.test', password: 'Sifre!123', phone: null,
      legalAcceptances: [{ slug: 'kvkk', version: 3 }, { slug: 'privacy', version: 2 }, { slug: 'learning-terms', version: 1 }] });
    request.flush({ userId: 'u1', verificationEmail: 'sent' });
    await sending; fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('E-postanı doğrula');
  });

  it('closes the form when a text is not published', async () => {
    const fixture = TestBed.createComponent(RegisterPage);
    fixture.detectChanges();
    http.expectOne('/api/platform/legal-pages/kvkk').flush({ data: { slug: 'kvkk', title: 'KVKK', content: 'x', version: 1 } });
    http.expectOne('/api/platform/legal-pages/privacy').flush({ data: { slug: 'privacy', title: 'Gizlilik', content: 'x', version: 1 } });
    http.expectOne('/api/platform/legal-pages/learning-terms').flush({}, { status: 404, statusText: 'Not Found' });
    await tick(); fixture.detectChanges();
    expect(fixture.componentInstance.legalError()).toContain('kayıt kapalı');
    expect((fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>('button[type=submit]')!.disabled).toBe(true);
  });

  it('confirms the e-mail from the link', async () => {
    const fixture = TestBed.createComponent(VerifyEmailPage);
    fixture.componentRef.setInput('userId', 'u1');
    fixture.componentRef.setInput('token', 't1');
    fixture.detectChanges();
    const confirm = http.expectOne('/api/auth/confirm-email');
    expect(confirm.request.body).toEqual({ userId: 'u1', token: 't1', product: 'learning' });
    confirm.flush({ status: 'confirmed' });
    await tick(); fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('doğrulandı');
  });
});
