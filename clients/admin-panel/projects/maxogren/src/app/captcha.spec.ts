import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { LearningSession } from './session';
import { SignUpApi } from './signup-api';

const tick = () => new Promise(resolve => setTimeout(resolve));
const account = { firstName: 'A', lastName: 'B', email: 'a@example.test', password: 'Sifre!123', legalAcceptances: [] };

// Identity answers 403 on these paths when the token is missing or made for another action.
describe('maxöğren reCAPTCHA', () => {
  const win = window as unknown as { grecaptcha?: unknown };
  let http: HttpTestingController;
  beforeEach(() => {
    win.grecaptcha = { ready: (run: () => void) => run(), execute: async (key: string, { action }: { action: string }) => `${key}:${action}` };
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { delete win.grecaptcha; http.verify(); });

  const session = () => TestBed.inject(LearningSession);
  const signUp = () => TestBed.inject(SignUpApi);
  const calls: [string, string, () => Promise<unknown>][] = [
    ['learning/login', 'auth_login', () => session().login('a@example.test', 'Sifre!123')],
    ['learning/google', 'auth_login', () => session().google('id-token')],
    ['learning/google-register-complete', 'auth_register', () => session().completeGoogle('reg-token', [])],
    ['learning/register/student', 'auth_register', () => signUp().register(account)],
    ['learning/register/join', 'auth_register', () => signUp().register({ ...account, mfaCode: '123456' })]
  ];

  for (const [path, action, call] of calls) {
    it(`sends a ${action} token to ${path}`, async () => {
      const sending = call();
      http.expectOne('/api/auth/captcha-config').flush({ enabled: true, siteKey: 'site' });
      await tick();
      const request = http.expectOne(`/api/auth/${path}`);
      expect(request.request.headers.get('X-Auth-Recaptcha-Token')).toBe(`site:${action}`);
      request.flush({ requiresMfa: true, mfaChallengeToken: 'c' });
      await sending;
    });
  }
});
