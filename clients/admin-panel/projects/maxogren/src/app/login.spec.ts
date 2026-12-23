import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { SocialAuthService } from '@abacritt/angularx-social-login';
import { Subject } from 'rxjs';
import { GoogleSignup } from './account/google';
import { LoginPage } from './pages/login.page';

const tick = () => new Promise(resolve => setTimeout(resolve));
const encode = (value: unknown) => btoa(JSON.stringify(value)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
const token = `${encode({ alg: 'HS256' })}.${encode({ sub: 'u1', role: 'Student', platform_product: 'learning', exp: Math.floor(Date.now() / 1000) + 600, given_name: 'Ada' })}.sig`;

// 11.12.2026: the maxöğren sign-in has what the other products' sign-in has.
describe('maxöğren giriş', () => {
  let http: HttpTestingController;
  let navigate: ReturnType<typeof vi.fn>;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([]),
      { provide: SocialAuthService, useValue: { authState: new Subject(), initState: new Subject() } }] });
    http = TestBed.inject(HttpTestingController);
    navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true) as unknown as ReturnType<typeof vi.fn>;
  });
  afterEach(() => http.verify());

  async function open() {
    const fixture = TestBed.createComponent(LoginPage);
    fixture.detectChanges();
    http.expectOne('/api/auth/refresh-token').flush({}, { status: 401, statusText: 'Unauthorized' });
    await tick();
    return fixture;
  }
  async function captcha() { await tick(); http.expectOne('/api/auth/captcha-config').flush({ enabled: false, siteKey: null }); await tick(); }

  it('signs in with "Beni hatırla", then asks the two-step code or a recovery code', async () => {
    const fixture = await open();
    const page = fixture.componentInstance;
    Object.assign(page, { email: 'a@example.test', password: 'Sifre!123', remember: false });
    const signing = page.login();
    await captcha();
    const login = http.expectOne('/api/auth/learning/login');
    expect(login.request.body).toEqual({ email: 'a@example.test', password: 'Sifre!123', rememberMe: false });
    login.flush({ requiresMfa: true, mfaChallengeToken: 'challenge' });
    await signing;
    expect(page.stage()).toBe('verify');

    page.useRecovery.set(true);
    page.recovery = 'ABCD-1234';
    const verifying = page.verify();
    const verify = http.expectOne('/api/auth/mfa/verify');
    expect(verify.request.body).toEqual({ challengeToken: 'challenge', code: null, recoveryCode: 'ABCD-1234' });
    verify.flush({ accessToken: token });
    await verifying;
    expect(navigate).toHaveBeenCalledWith('/');
  });

  it('sets up two-step sign-in when the account needs it and shows the recovery codes', async () => {
    const fixture = await open();
    const page = fixture.componentInstance;
    Object.assign(page, { email: 'a@example.test', password: 'Sifre!123' });
    const signing = page.login();
    await captcha();
    http.expectOne('/api/auth/learning/login').flush({ requiresMfa: true, mfaEnrollmentRequired: true, mfaChallengeToken: 'challenge' });
    await tick();
    http.expectOne('/api/auth/mfa/setup').flush({ secret: 'SECRET', otpAuthUri: 'otpauth://x', setupToken: 'setup' });
    await signing;
    expect(page.stage()).toBe('setup');
    expect(page.secret()).toBe('SECRET');
    page.code = '123456';
    const enabling = page.enable();
    const enable = http.expectOne('/api/auth/mfa/enable');
    expect(enable.request.body).toEqual({ challengeToken: 'challenge', setupToken: 'setup', code: '123456' });
    enable.flush({ accessToken: token, recoveryCodes: ['r1', 'r2'] });
    await enabling;
    expect(page.stage()).toBe('recovery-codes');
    expect(page.recoveryCodes()).toEqual(['r1', 'r2']);
  });

  it('offers a new verification link when the e-mail is not verified', async () => {
    const fixture = await open();
    const page = fixture.componentInstance;
    Object.assign(page, { email: 'a@example.test', password: 'Sifre!123' });
    const signing = page.login();
    await captcha();
    http.expectOne('/api/auth/learning/login').flush({ code: 'Auth.EmailNotConfirmed' }, { status: 400, statusText: 'Bad Request' });
    await signing; fixture.detectChanges();
    expect(page.unverified()).toBe(true);
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Bağlantıyı yeniden gönder');
    const sending = page.resend();
    await captcha();
    http.expectOne('/api/auth/resend-verification-email').flush(null);
    await sending;
    expect(page.resent()).toBe(true);
  });

  it('sends a new Google account on to finish its sign-up', async () => {
    const fixture = await open();
    const signing = fixture.componentInstance.google('id-token');
    await captcha();
    const google = http.expectOne('/api/auth/learning/google');
    expect(google.request.body).toEqual({ idToken: 'id-token' });
    google.flush({ requiresLegalAcceptance: true, registrationToken: 'reg', registrationExpiresAt: '2026-12-11T12:00:00Z' });
    await signing;
    expect(TestBed.inject(GoogleSignup).token()).toBe('reg');
    expect(navigate).toHaveBeenCalledWith('/kayit/google');
  });

  it('says a maxkoç account must join first', async () => {
    const fixture = await open();
    const page = fixture.componentInstance;
    Object.assign(page, { email: 'a@example.test', password: 'Sifre!123' });
    const signing = page.login();
    await captcha();
    http.expectOne('/api/auth/learning/login').flush({ code: 'Auth.NoRoleForProduct' }, { status: 400, statusText: 'Bad Request' });
    await signing;
    expect(page.error()).toContain('maxöğren\'e kayıtlı değil');
  });
});
