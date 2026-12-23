import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { fakeAsync, TestBed, tick } from '@angular/core/testing';
import { Router } from '@angular/router';
import { of } from 'rxjs';
import { AuthResponse } from '../../core/models/user.model';
import { SettingsService } from './settings.service';
import { AuthService } from './auth.service';

describe('AuthService', () => {
  let service: AuthService;
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.removeItem('currentUser');
    localStorage.removeItem('token');

    TestBed.configureTestingModule({
      providers: [
        AuthService,
        provideHttpClient(withXhr()),
        provideHttpClientTesting(),
        {
          provide: Router,
          useValue: { navigate: jasmine.createSpy('navigate') }
        },
        {
          provide: SettingsService,
          useValue: { loadSettings: jasmine.createSpy('loadSettings').and.returnValue(of(void 0)) }
        }
      ]
    });

    service = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    localStorage.removeItem('currentUser');
    localStorage.removeItem('token');
    http.verify();
  });

  it('recognizes SystemAdmin as administrative access', () => {
    const systemAdmin = {
      id: 'system-admin',
      token: '',
      refreshToken: '',
      email: 'admin@example.com',
      firstName: 'System',
      lastName: 'Admin',
      roles: ['SystemAdmin']
    } as AuthResponse;

    (service as any).currentUserSubject.next(systemAdmin);

    expect(service.hasAdminAccess()).toBeTrue();
  });

  it('does not treat an editor as a full administrative user', () => {
    const editor = {
      id: 'editor',
      token: '',
      refreshToken: '',
      email: 'editor@example.com',
      firstName: 'Content',
      lastName: 'Editor',
      roles: ['Editor']
    } as AuthResponse;

    (service as any).currentUserSubject.next(editor);

    expect(service.hasAdminAccess()).toBeFalse();
  });

  it('allows platform administrators and editors to use the non-persistent exercise preview', () => {
    for (const role of ['Admin', 'SystemAdmin', 'Editor']) {
      (service as any).currentUserSubject.next({ roles: [role] });
      expect(service.canPreviewExercises()).withContext(role).toBeTrue();
    }
  });

  it('uses the canonical auth endpoint for login and sends the session cookie', () => {
    service.login({ email: 'admin@example.com', password: 'Password1!', rememberMe: true }).subscribe();

    const request = http.expectOne('/api/auth/speed-reading/login');
    expect(request.request.withCredentials).toBeTrue();
    request.flush({
      accessToken: '',
      roles: []
    });
  });

  it('uses the speed-reading-scoped Google login endpoint', () => {
    const accessToken = 'eyJhbGciOiJub25lIiwidHlwIjoiSldUIn0.eyJzdWIiOiJzdHVkZW50Iiwicm9sZSI6IlN0dWRlbnQiLCJleHAiOjQxMDI0NDQ4MDB9.';
    service.googleAuth('google-id-token').subscribe();

    const request = http.expectOne('/api/auth/speed-reading/google-login');
    expect(request.request.withCredentials).toBeTrue();
    expect(request.request.body).toEqual({ idToken: 'google-id-token', legalAcceptances: [] });
    request.flush({ accessToken, roles: [] });

    const profileRequest = http.expectOne('/api/v1/users/me');
    profileRequest.flush({
      userId: 'student',
      email: 'student@example.com',
      firstName: 'Test',
      lastName: 'Student',
      roles: ['Student'],
      isActive: true,
      emailConfirmed: true,
      studentDetails: { birthDate: '2000-01-01T00:00:00.000Z' }
    });

    const speedReadingProfileRequest = http.expectOne('/api/speed-reading/adaptive-learning/profile/settings');
    speedReadingProfileRequest.flush({
      dateOfBirth: '2000-01-01T00:00:00.000Z',
      learningStyle: 'visual',
      ageGroupConfigurationId: 'age-group-id'
    });
  });

  it('times out a Google authentication request that never responds', fakeAsync(() => {
    let error: any;
    service.googleAuth('google-id-token').subscribe({ error: value => error = value });

    const request = http.expectOne('/api/auth/speed-reading/google-login');
    tick(15_000);

    expect(error?.name).toBe('TimeoutError');
    expect(request.cancelled).toBeTrue();
  }));

  it('continues authentication when optional profile hydration requests stall', fakeAsync(() => {
    const accessToken = 'eyJhbGciOiJub25lIiwidHlwIjoiSldUIn0.eyJzdWIiOiJzdHVkZW50Iiwicm9sZSI6IlN0dWRlbnQiLCJleHAiOjQxMDI0NDQ4MDB9.';
    let response: AuthResponse | undefined;
    service.googleAuth('google-id-token').subscribe(value => response = value);

    http.expectOne('/api/auth/speed-reading/google-login').flush({ accessToken, roles: [] });
    const identityProfileRequest = http.expectOne('/api/v1/users/me');
    tick(5_000);
    expect(identityProfileRequest.cancelled).toBeTrue();

    const speedReadingProfileRequest = http.expectOne('/api/speed-reading/adaptive-learning/profile/settings');
    tick(5_000);

    expect(speedReadingProfileRequest.cancelled).toBeTrue();
    expect(response?.id).toBe('student');
  }));

  it('hydrates a student profile before the login observable completes', () => {
    const accessToken = 'eyJhbGciOiJub25lIiwidHlwIjoiSldUIn0.eyJzdWIiOiJzdHVkZW50Iiwicm9sZSI6IlN0dWRlbnQiLCJleHAiOjQxMDI0NDQ4MDB9.';
    let response: AuthResponse | undefined;

    service.login({ email: 'student@example.com', password: 'Password1!', rememberMe: true })
      .subscribe(value => response = value);

    const loginRequest = http.expectOne('/api/auth/speed-reading/login');
    loginRequest.flush({ accessToken, roles: [] });

    const profileRequest = http.expectOne('/api/v1/users/me');
    expect(profileRequest.request.method).toBe('GET');
    expect(profileRequest.request.headers.get('X-Skip-Error-Toast')).toBe('true');
    profileRequest.flush({
      userId: 'student',
      email: 'student@example.com',
      firstName: 'Test',
      lastName: 'Student',
      roles: ['Student'],
      isActive: true,
      emailConfirmed: true,
      studentDetails: {
        birthDate: '2000-01-01T00:00:00.000Z',
        learningStyle: 'Visual'
      }
    });

    const speedReadingProfileRequest = http.expectOne('/api/speed-reading/adaptive-learning/profile/settings');
    speedReadingProfileRequest.flush({
      dateOfBirth: '2000-01-01T00:00:00.000Z',
      learningStyle: 'visual',
      ageGroupConfigurationId: 'age-group-id'
    });

    expect(response?.dateOfBirth).toBe('2000-01-01T00:00:00.000Z');
    expect(response?.learningStyle).toBe('visual');
    expect(service.hasCompletedProfile()).toBeTrue();
  });

  it('hydrates a student profile for the server-side Google callback', () => {
    const accessToken = 'eyJhbGciOiJub25lIiwidHlwIjoiSldUIn0.eyJzdWIiOiJjYWxsYmFjay1zdHVkZW50Iiwicm9sZSI6IlN0dWRlbnQiLCJleHAiOjQxMDI0NDQ4MDB9.';
    let response: AuthResponse | undefined;

    service.loginFromCallback({
      id: '',
      token: accessToken,
      refreshToken: '',
      email: 'callback@example.com',
      firstName: 'Callback',
      lastName: 'Student',
      roles: ['Student']
    }).subscribe(value => response = value);

    const profileRequest = http.expectOne('/api/v1/users/me');
    profileRequest.flush({
      userId: 'callback-student',
      email: 'callback@example.com',
      firstName: 'Callback',
      lastName: 'Student',
      roles: ['Student'],
      studentDetails: { birthDate: '2000-01-01T00:00:00.000Z' }
    });

    const speedReadingProfileRequest = http.expectOne('/api/speed-reading/adaptive-learning/profile/settings');
    speedReadingProfileRequest.flush({
      dateOfBirth: '2000-01-01T00:00:00.000Z',
      ageGroupConfigurationId: 'age-group-id'
    });

    expect(response?.id).toBe('callback-student');
    expect(service.hasCompletedProfile()).toBeTrue();
  });

  it('registers a student through the supported endpoint without creating a session', () => {
    service.register({
      firstName: 'Ada',
      lastName: 'Yılmaz',
      email: 'ada@example.com',
      password: 'Password1!',
      legalAcceptances: []
    }).subscribe();

    const request = http.expectOne('/api/auth/speed-reading/register/student');
    expect(request.request.withCredentials).toBeTrue();
    request.flush({ userId: 'student-id' });

    expect(service.currentUserValue).toBeNull();
    expect(localStorage.getItem('currentUser')).toBeNull();
  });

  it('times out student, teacher, and institution registration requests that never respond', fakeAsync(() => {
    const errors: unknown[] = [];
    service.register({} as any).subscribe({ error: error => errors.push(error) });
    service.registerTeacher({} as any).subscribe({ error: error => errors.push(error) });
    service.registerInstitution({} as any).subscribe({ error: error => errors.push(error) });

    const requests = [
      http.expectOne('/api/auth/speed-reading/register/student'),
      http.expectOne('/api/auth/speed-reading/register/teacher'),
      http.expectOne('/api/auth/speed-reading/register/institution')
    ];
    tick(15_000);

    expect(errors.length).toBe(3);
    requests.forEach(request => expect(request.cancelled).toBeTrue());
  }));

  // PR #111 final review: the reset e-mail is the speed-reading one with its link.
  it('asks for a speed-reading password reset e-mail', () => {
    service.forgotPassword('ogrenci@example.test').subscribe();
    const request = http.expectOne('/api/auth/forgot-password');
    expect(request.request.body).toEqual({ email: 'ogrenci@example.test', product: 'speed-reading' });
    request.flush({});
  });

  // PR #111 second review H1: a resend names the speed-reading product.
  it('asks for a speed-reading verification e-mail when resending', () => {
    service.resendVerification('ogrenci@example.test').subscribe();
    const request = http.expectOne('/api/auth/resend-verification-email');
    expect(request.request.body).toEqual({ email: 'ogrenci@example.test', product: 'speed-reading' });
    request.flush({});
  });

  it('confirms email with the user identifier and verification token from the email link', () => {
    service.verifyEmail({ userId: 'student-id', token: 'verification-token' }).subscribe();

    const request = http.expectOne('/api/auth/confirm-email');
    expect(request.request.body).toEqual({ userId: 'student-id', token: 'verification-token', product: 'speed-reading' });
    request.flush({});
  });

  it('keeps an MFA login challenge outside the authenticated session state', () => {
    let response: AuthResponse | undefined;
    service.login({ email: 'admin@example.com', password: 'Password1!', rememberMe: true }).subscribe(value => response = value);

    const request = http.expectOne('/api/auth/speed-reading/login');
    request.flush({
      requiresMfa: true,
      mfaEnrollmentRequired: false,
      mfaChallengeToken: 'challenge-token'
    });

    expect(response?.requiresMfa).toBeTrue();
    expect(response?.mfaChallengeToken).toBe('challenge-token');
    expect(service.currentUserValue).toBeNull();
    expect(service.token).toBeNull();
  });

  it('refreshes through the HttpOnly cookie without a client-side refresh token', () => {
    service.refreshToken().subscribe();

    const request = http.expectOne('/api/auth/refresh-token');
    expect(request.request.withCredentials).toBeTrue();
    expect(request.request.body).toEqual({});
    request.flush({
      accessToken: '',
      roles: []
    });
  });

  it('shares concurrent refresh requests instead of hitting the endpoint twice', () => {
    service.refreshToken().subscribe();
    service.refreshToken().subscribe();

    const requests = http.match('/api/auth/refresh-token');
    expect(requests.length).toBe(1);
    requests[0].flush({
      accessToken: '',
      roles: []
    });
  });

  it('discards incomplete exercise sessions before revoking the session on logout', () => {
    const user = {
      id: 'user',
      token: '',
      refreshToken: '',
      email: 'user@example.com',
      firstName: 'Test',
      lastName: 'User',
      roles: ['Student']
    } as AuthResponse;
    (service as any).currentUserSubject.next(user);

    service.logout();

    const discard = http.expectOne(request => request.method === 'DELETE'
      && request.url.endsWith('/exercise-sessions/active'));
    discard.flush({});

    const request = http.expectOne('/api/auth/revoke-token');
    expect(request.request.withCredentials).toBeTrue();
    request.flush({});
  });

  it('revokes and clears the Master session before a central admin handoff', async () => {
    const user = {
      id: 'system-admin',
      token: 'master-access-token',
      refreshToken: '',
      email: 'admin@example.com',
      firstName: 'System',
      lastName: 'Admin',
      roles: ['SystemAdmin']
    } as AuthResponse;
    (service as any).currentUserSubject.next(user);
    (service as any).accessToken = 'master-access-token';

    const handoffPromise = service.handoffToCentralAdmin();
    const request = http.expectOne('/api/auth/revoke-token');
    expect(request.request.method).toBe('POST');
    expect(request.request.withCredentials).toBeTrue();
    request.flush({});

    await handoffPromise;
    expect(service.currentUserValue).toBeNull();
    expect(service.token).toBeNull();
  });

  it('does not persist the access token in browser storage after login', () => {
    const accessToken = 'eyJhbGciOiJub25lIiwidHlwIjoiSldUIn0.eyJzdWIiOiJ1c2VyIiwicm9sZSI6IlN5c3RlbUFkbWluIiwiZXhwIjo0MTAyNDQ0ODAwfQ.';
    service.login({ email: 'admin@example.com', password: 'Password1!', rememberMe: true }).subscribe();

    const request = http.expectOne('/api/auth/speed-reading/login');
    request.flush({
      accessToken,
      roles: ['SystemAdmin']
    });

    expect(localStorage.getItem('token')).toBeNull();
    expect(JSON.parse(localStorage.getItem('currentUser') || '{}').token).toBeUndefined();
  });

  it('restores the session from the HttpOnly cookie during application initialization', () => {
    const accessToken = 'eyJhbGciOiJub25lIiwidHlwIjoiSldUIn0.eyJzdWIiOiJ1c2VyIiwicm9sZSI6IlN5c3RlbUFkbWluIiwiZXhwIjo0MTAyNDQ0ODAwfQ.';
    localStorage.setItem('currentUser', JSON.stringify({ id: 'stored-user' }));
    service.initializeSession().subscribe(user => expect(user?.roles).toEqual(['SystemAdmin']));

    const request = http.expectOne('/api/auth/refresh-token');
    expect(request.request.withCredentials).toBeTrue();
    request.flush({
      accessToken,
      roles: ['SystemAdmin']
    });

    expect(service.isAuthenticated).toBeTrue();
    expect(localStorage.getItem('token')).toBeNull();
    expect(JSON.parse(localStorage.getItem('currentUser') || '{}').token).toBeUndefined();
  });

  it('keeps the local session marker when refresh temporarily times out', () => {
    localStorage.setItem('currentUser', JSON.stringify({ id: 'stored-user' }));
    service.initializeSession().subscribe(user => expect(user).toBeNull());

    http.expectOne('/api/auth/refresh-token').flush(null, {
      status: 504,
      statusText: 'Gateway Timeout'
    });

    expect(localStorage.getItem('currentUser')).not.toBeNull();
  });

  it('clears the local session marker when the refresh token is invalid', () => {
    localStorage.setItem('currentUser', JSON.stringify({ id: 'stored-user' }));
    service.initializeSession().subscribe(user => expect(user).toBeNull());

    http.expectOne('/api/auth/refresh-token').flush(null, {
      status: 401,
      statusText: 'Unauthorized'
    });

    expect(localStorage.getItem('currentUser')).toBeNull();
  });

  it('does not probe the refresh endpoint for an anonymous browser session', () => {
    service.initializeSession().subscribe(user => expect(user).toBeNull());

    http.expectNone('/api/auth/refresh-token');
  });

  it('starts authenticated MFA setup with the current password', async () => {
    const responsePromise = service.startAuthenticatedMfaSetup('CurrentPassword1!');

    const request = http.expectOne('/api/auth/mfa/setup-authenticated');
    expect(request.request.method).toBe('POST');
    expect(request.request.withCredentials).toBeTrue();
    expect(request.request.body).toEqual({ currentPassword: 'CurrentPassword1!' });
    request.flush({
      secret: 'BASE32SECRET',
      otpAuthUri: 'otpauth://totp/EduPlatform:admin@example.com',
      setupToken: 'setup-token',
      challengeToken: 'challenge-token'
    });

    const response = await responsePromise;
    expect(response.setupToken).toBe('setup-token');
    expect(response.challengeToken).toBe('challenge-token');
  });

  it('enables MFA and promotes the returned access token to the active session', async () => {
    const currentUser = {
      id: 'system-admin',
      token: 'old-token',
      refreshToken: '',
      email: 'admin@example.com',
      firstName: 'System',
      lastName: 'Admin',
      roles: ['SystemAdmin']
    } as AuthResponse;
    (service as any).currentUserSubject.next(currentUser);
    (service as any).accessToken = 'old-token';

    const recoveryCodesPromise = service.enableMfa('challenge-token', 'setup-token', '123456');

    const request = http.expectOne('/api/auth/mfa/enable');
    expect(request.request.method).toBe('POST');
    expect(request.request.withCredentials).toBeTrue();
    expect(request.request.body).toEqual({
      challengeToken: 'challenge-token',
      setupToken: 'setup-token',
      code: '123456'
    });
    request.flush({
      accessToken: 'eyJhbGciOiJub25lIiwidHlwIjoiSldUIn0.eyJzdWIiOiJzeXN0ZW0tYWRtaW4iLCJyb2xlIjoiU3lzdGVtQWRtaW4iLCJleHAiOjQxMDI0NDQ4MDB9.',
      tokenType: 'Bearer',
      expiresInMinutes: 15,
      recoveryCodes: ['RECOVERY-ONE']
    });

    const recoveryCodes = await recoveryCodesPromise;
    expect(recoveryCodes).toEqual(['RECOVERY-ONE']);
    expect(service.token).toBeTruthy();
  });

  it('verifies MFA and promotes the returned access token to the active session', async () => {
    const verifyPromise = service.verifyMfa('challenge-token', '123456');

    const request = http.expectOne('/api/auth/mfa/verify');
    expect(request.request.method).toBe('POST');
    expect(request.request.withCredentials).toBeTrue();
    expect(request.request.body).toEqual({
      challengeToken: 'challenge-token',
      code: '123456',
      recoveryCode: null
    });
    request.flush({
      accessToken: 'eyJhbGciOiJub25lIiwidHlwIjoiSldUIn0.eyJzdWIiOiJzeXN0ZW0tYWRtaW4iLCJyb2xlIjoiU3lzdGVtQWRtaW4iLCJleHAiOjQxMDI0NDQ4MDB9.',
      tokenType: 'Bearer',
      expiresInMinutes: 15
    });

    await verifyPromise;

    expect(service.token).toBeTruthy();
    expect(service.currentUserValue?.roles).toEqual(['SystemAdmin']);
  });

  it('rejects MFA setup codes unless they contain exactly six digits', async () => {
    await expectAsync(service.enableMfa('challenge-token', 'setup-token', '12345'))
      .toBeRejectedWithError('MFA code must contain exactly six digits.');
    await expectAsync(service.enableMfa('challenge-token', 'setup-token', '1234567'))
      .toBeRejectedWithError('MFA code must contain exactly six digits.');
    await expectAsync(service.enableMfa('challenge-token', 'setup-token', '12a456'))
      .toBeRejectedWithError('MFA code must contain exactly six digits.');
  });
});
