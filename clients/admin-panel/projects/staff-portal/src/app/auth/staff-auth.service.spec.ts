import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { StaffAuthService } from './staff-auth.service';

describe('StaffAuthService product-scoped sessions', () => {
  let http: HttpTestingController;
  let service: StaffAuthService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [StaffAuthService, provideHttpClient(withXhr()), provideHttpClientTesting()]
    });
    http = TestBed.inject(HttpTestingController);
    service = TestBed.inject(StaffAuthService);
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  it('logs into the selected product and loads only server-authorized staff products', async () => {
    const login = service.login(null, 'teacher@example.com', 'correct horse battery staple');
    const loginRequest = http.expectOne('/api/auth/staff/login');
    expect(loginRequest.request.withCredentials).toBe(true);
    expect(loginRequest.request.body).toEqual({
      email: 'teacher@example.com',
      password: 'correct horse battery staple',
      rememberMe: false,
      workspace: null,
      preferredProduct: null
    });
    loginRequest.flush({ accessToken: 'coaching-access', expiresInMinutes: 15, tokenType: 'Bearer' });
    await Promise.resolve();

    const productsRequest = http.expectOne('/api/auth/staff-session/products');
    productsRequest.flush([
      { product: 'coaching', roles: ['Teacher'] },
      { product: 'speed-reading', roles: ['InstitutionAdmin'] }
    ]);
    await login;

    expect(service.activeProduct()).toBe('coaching');
    expect(service.products()).toEqual([
      { product: 'coaching', roles: ['Teacher'] },
      { product: 'speed-reading', roles: ['InstitutionAdmin'] }
    ]);
  });

  // User decision 23.11.2026: no product choice; the service opens the product with a role for the address and says which.
  it('signs in without a product and opens the product the service chose for the address', async () => {
    localStorage.setItem('eduplatform_staff_last_product', 'speed-reading');
    const login = service.login(null, 'manager@example.com', 'password', false, 'institution');
    const request = http.expectOne('/api/auth/staff/login');
    expect(request.request.body).toEqual(expect.objectContaining({ workspace: 'institution', preferredProduct: 'speed-reading' }));
    request.flush({ accessToken: 'reading-access', expiresInMinutes: 15, tokenType: 'Bearer', product: 'speed-reading' });
    await Promise.resolve();
    http.expectOne('/api/auth/staff-session/products').flush([{ product: 'speed-reading', roles: ['InstitutionAdmin'] }]);

    const result = await login;

    expect(result.product).toBe('speed-reading');
    expect(service.activeProduct()).toBe('speed-reading');
    expect(localStorage.getItem('eduplatform_staff_last_product')).toBe('speed-reading');
    localStorage.removeItem('eduplatform_staff_last_product');
  });

  it('tells the MFA step which product the service opened', async () => {
    const login = service.login(null, 'manager@example.com', 'password', false, 'institution');
    http.expectOne('/api/auth/staff/login').flush({ requiresMfa: true, mfaChallengeToken: 'challenge', product: 'speed-reading' });

    const result = await login;

    expect(result).toEqual({ requiresMfa: true, mfaEnrollmentRequired: false, mfaChallengeToken: 'challenge', product: 'speed-reading' });
  });

  it('honors an explicit remember-me choice', async () => {
    const login = service.login(null, 'teacher@example.com', 'password', true);
    const request = http.expectOne('/api/auth/staff/login');
    expect(request.request.body.rememberMe).toBe(true);
    request.flush({ accessToken: 'coaching-access', expiresInMinutes: 15, tokenType: 'Bearer' });
    await Promise.resolve();
    http.expectOne('/api/auth/staff-session/products').flush([
      { product: 'coaching', roles: ['Teacher'] }
    ]);
    await login;
  });

  it('exposes the user id from the in-memory access token without persisting it', async () => {
    const payload = btoa(JSON.stringify({
      sub: 'teacher-1',
      exp: Math.floor(Date.now() / 1000) + 900
    }));
    const login = service.login(null, 'teacher@example.com', 'password');
    http.expectOne('/api/auth/staff/login').flush({
      accessToken: `e30.${payload}.signature`, expiresInMinutes: 15, tokenType: 'Bearer'
    });
    await Promise.resolve();
    http.expectOne('/api/auth/staff-session/products').flush([
      { product: 'coaching', roles: ['Teacher'] }
    ]);
    await login;

    expect(service.getCurrentUserId()).toBe('teacher-1');
  });

  it('rotates into the selected product session without persisting access tokens', async () => {
    const login = service.login(null, 'teacher@example.com', 'password');
    http.expectOne('/api/auth/staff/login').flush({
      accessToken: 'coaching-access', expiresInMinutes: 15, tokenType: 'Bearer'
    });
    await Promise.resolve();
    http.expectOne('/api/auth/staff-session/products').flush([
      { product: 'coaching', roles: ['Teacher'] },
      { product: 'speed-reading', roles: ['Teacher'] }
    ]);
    await login;

    const switching = service.switchProduct('speed-reading');
    const switchRequest = http.expectOne('/api/auth/staff-session/switch/speed-reading');
    expect(switchRequest.request.method).toBe('POST');
    expect(switchRequest.request.withCredentials).toBe(true);
    switchRequest.flush({ accessToken: 'speed-reading-access', expiresInMinutes: 15, tokenType: 'Bearer' });
    await switching;

    expect(service.activeProduct()).toBe('speed-reading');
    expect(service.getAccessToken()).toBe('speed-reading-access');
  });

  it('gets a source product token without switching or persisting the active course session', async () => {
    // One expiry for every token in the test: tokens built a second apart must still compare equal.
    const exp = Math.floor(Date.now() / 1000) + 900;
    const accessToken = (product: string) => {
      const payload = btoa(JSON.stringify({
        platform_product: product,
        exp
      }));
      return `e30.${payload}.signature`;
    };
    const login = service.login('course-management', 'owner@example.com', 'password');
    http.expectOne('/api/auth/course-management/login').flush({
      accessToken: accessToken('course-management'), expiresInMinutes: 15, tokenType: 'Bearer'
    });
    await Promise.resolve();
    http.expectOne('/api/auth/staff-session/products').flush([
      { product: 'course-management', roles: ['CourseInstitutionOwner'] },
      { product: 'speed-reading', roles: ['InstitutionOwner'] }
    ]);
    await login;

    const sourceTokenRequest = service.getProductAccessToken('speed-reading');
    const switchRequest = http.expectOne('/api/auth/staff-session/switch/speed-reading');
    expect(switchRequest.request.withCredentials).toBe(true);
    switchRequest.flush({ accessToken: accessToken('speed-reading'), expiresInMinutes: 15, tokenType: 'Bearer' });
    await expect(sourceTokenRequest).resolves.toBe(accessToken('speed-reading'));

    expect(service.activeProduct()).toBe('course-management');
    expect(service.getAccessToken()).toBe(accessToken('course-management'));
    expect(sessionStorage.getItem('eduplatform_staff_active_product')).toBe('course-management');
  });

  it('uses an independent course session for switching, refresh and logout', async () => {
    const login = service.login(null, 'teacher@example.com', 'password');
    http.expectOne('/api/auth/staff/login').flush({
      accessToken: 'coaching-access', expiresInMinutes: 15, tokenType: 'Bearer'
    });
    await Promise.resolve();
    http.expectOne('/api/auth/staff-session/products').flush([
      { product: 'coaching', roles: ['Teacher'] },
      { product: 'course-management', roles: ['CourseTeacher'] }
    ]);
    await login;

    const switching = service.switchProduct('course-management');
    const switchRequest = http.expectOne('/api/auth/course-management/session');
    expect(switchRequest.request.withCredentials).toBe(true);
    switchRequest.flush({ accessToken: 'course-management-access', expiresInMinutes: 15, tokenType: 'Bearer' });
    await switching;
    expect(service.activeProduct()).toBe('course-management');
    expect(sessionStorage.getItem('eduplatform_staff_active_product')).toBe('course-management');

    const refreshing = service.refreshSession();
    const refreshRequest = http.expectOne('/api/auth/course-management/refresh-token');
    refreshRequest.flush({ accessToken: 'course-management-refreshed', expiresInMinutes: 15, tokenType: 'Bearer' });
    await expect(refreshing).resolves.toBe(true);

    const loggingOut = service.logout();
    const revokeRequest = http.expectOne('/api/auth/course-management/revoke-token');
    expect(revokeRequest.request.withCredentials).toBe(true);
    revokeRequest.flush(null);
    await loggingOut;
    expect(sessionStorage.getItem('eduplatform_staff_active_product')).toBeNull();
  });

  it('keeps the active session usable when per-tab storage is unavailable', async () => {
    const login = service.login(null, 'teacher@example.com', 'password');
    http.expectOne('/api/auth/staff/login').flush({
      accessToken: 'coaching-access', expiresInMinutes: 15, tokenType: 'Bearer'
    });
    await Promise.resolve();
    http.expectOne('/api/auth/staff-session/products').flush([
      { product: 'coaching', roles: ['Teacher'] },
      { product: 'course-management', roles: ['CourseTeacher'] }
    ]);
    await login;

    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new Error('Storage unavailable'); });
    const switching = service.switchProduct('course-management');
    http.expectOne('/api/auth/course-management/session').flush({
      accessToken: 'course-management-access', expiresInMinutes: 15, tokenType: 'Bearer'
    });
    await switching;
    expect(service.activeProduct()).toBe('course-management');

    vi.spyOn(Storage.prototype, 'removeItem').mockImplementation(() => { throw new Error('Storage unavailable'); });
    const loggingOut = service.logout();
    http.expectOne('/api/auth/course-management/revoke-token').flush(null);
    await loggingOut;
    expect(service.isAuthenticated()).toBe(false);
  });

  it('routes course management MFA setup and verification through its own cookie scope', async () => {
    const setup = service.startMfaSetup('course-challenge', 'course-management');
    http.expectOne('/api/auth/course-management/mfa/setup').flush({
      secret: 'TOTP-SECRET', otpAuthUri: 'otpauth://example', setupToken: 'setup-token'
    });
    await setup;

    const verifying = service.verifyMfa('course-management', 'course-challenge', '123456');
    const request = http.expectOne('/api/auth/course-management/mfa/verify');
    expect(request.request.withCredentials).toBe(true);
    request.flush({ accessToken: 'course-management-access', tokenType: 'Bearer', expiresInMinutes: 15 });
    await Promise.resolve();
    http.expectOne('/api/auth/staff-session/products').flush([
      { product: 'course-management', roles: ['CourseInstitutionOwner'] }
    ]);
    await verifying;
  });

  it('starts MFA enrollment with the login challenge', async () => {
    const setup = service.startMfaSetup('mfa-challenge');
    const request = http.expectOne('/api/auth/mfa/setup');
    expect(request.request.body).toEqual({ challengeToken: 'mfa-challenge' });
    request.flush({ secret: 'TOTP-SECRET', otpAuthUri: 'otpauth://example', setupToken: 'setup-token' });

    await expect(setup).resolves.toEqual({
      secret: 'TOTP-SECRET',
      otpAuthUri: 'otpauth://example',
      setupToken: 'setup-token'
    });
  });

  it('enables MFA, keeps the returned session and shows authorized products', async () => {
    const enabling = service.enableMfa('coaching', 'mfa-challenge', 'setup-token', '123456');
    const request = http.expectOne('/api/auth/mfa/enable');
    expect(request.request.withCredentials).toBe(true);
    expect(request.request.body).toEqual({
      challengeToken: 'mfa-challenge',
      setupToken: 'setup-token',
      code: '123456'
    });
    request.flush({
      accessToken: 'staff-access',
      tokenType: 'Bearer',
      expiresInMinutes: 15,
      recoveryCodes: ['ONE-TIME-01']
    });
    await Promise.resolve();
    http.expectOne('/api/auth/staff-session/products').flush([
      { product: 'coaching', roles: ['InstitutionAdmin'] }
    ]);

    await expect(enabling).resolves.toEqual(['ONE-TIME-01']);
    expect(service.isAuthenticated()).toBe(true);
    expect(service.products()).toEqual([{ product: 'coaching', roles: ['InstitutionAdmin'] }]);
  });

  it('verifies an MFA recovery code through the shared Identity endpoint', async () => {
    const verifying = service.verifyMfa('coaching', 'mfa-challenge', null, 'RECOVERY-01');
    const request = http.expectOne('/api/auth/mfa/verify');
    expect(request.request.body).toEqual({
      challengeToken: 'mfa-challenge',
      code: null,
      recoveryCode: 'RECOVERY-01'
    });
    request.flush({ accessToken: 'staff-access', tokenType: 'Bearer', expiresInMinutes: 15 });
    await Promise.resolve();
    http.expectOne('/api/auth/staff-session/products').flush([
      { product: 'coaching', roles: ['Teacher'] }
    ]);

    await verifying;
    expect(service.isAuthenticated()).toBe(true);
  });

  // Paket J (user decision 14.11.2026): the site's session may be a student's or a parent's; the portal must not sign them out.
  it('forgets a session without staff access for itself and never revokes it', async () => {
    const restoring = service.restoreSession();
    http.expectOne('/api/auth/refresh-token').flush({ accessToken: 'student-access', expiresInMinutes: 15, tokenType: 'Bearer' });
    await new Promise(resolve => setTimeout(resolve));
    http.expectOne('/api/auth/staff-session/products').flush([]);
    await restoring;
    expect(service.notStaffAccount()).toBe(true);
    expect(service.products()).toEqual([]);
    http.expectNone('/api/auth/revoke-token');
  });

  it('does not revoke the session either when the staff products cannot be read', async () => {
    const restoring = service.restoreSession();
    http.expectOne('/api/auth/refresh-token').flush({ accessToken: 'some-access', expiresInMinutes: 15, tokenType: 'Bearer' });
    await new Promise(resolve => setTimeout(resolve));
    http.expectOne('/api/auth/staff-session/products').flush('down', { status: 503, statusText: 'Service Unavailable' });
    await restoring;
    expect(service.notStaffAccount()).toBe(false);
    http.expectNone('/api/auth/revoke-token');
  });
});
