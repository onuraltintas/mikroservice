import { HttpErrorResponse, HttpRequest, withXhr } from '@angular/common/http';
import { isMissing } from './seo';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { maxkampusRecaptchaAction } from './interceptors';
import { MaxkampusSession } from './session.service';
import { isInternalLink, textBlocks } from './text';
import { needsPlan } from '../panel/panel-gate.component';
import { planEndingSoon } from '../panel/panel-frame.component';
import { trMoney } from './text';
import { isInvitedKind, passwordLooksValid, phoneLooksValid } from '../account/register.component';
import { guardianAcceptProblem } from '../account/guardian-invite.component';
import { attendanceSummary, attendanceText, childrenByInstitution, completionText, lessonTimeText, relationshipText, scoreText } from '../panel/guardian-home.component';

const post = (url: string) => new HttpRequest('POST', url, {});

function token(payload: object): string {
  const encode = (value: object) => btoa(JSON.stringify(value)).replace(/=+$/, '').replace(/\+/g, '-').replace(/\//g, '_');
  return `${encode({ alg: 'none' })}.${encode(payload)}.x`;
}

describe('maxkampus.com core rules', () => {
  it('asks the robot check only on account requests, with Identity\'s action names', () => {
    expect(maxkampusRecaptchaAction(post('/api/auth/course-management/login'))).toBe('auth_login');
    expect(maxkampusRecaptchaAction(post('/api/auth/course-management/google'))).toBe('auth_login');
    expect(maxkampusRecaptchaAction(post('/api/auth/course-management/register'))).toBe('auth_register');
    expect(maxkampusRecaptchaAction(post('/api/auth/course-management/google-register-complete'))).toBe('auth_register');
    expect(maxkampusRecaptchaAction(post('/api/auth/forgot-password'))).toBe('auth_recovery');
    expect(maxkampusRecaptchaAction(post('/api/auth/course-management/refresh-token'))).toBeNull();
    expect(maxkampusRecaptchaAction(new HttpRequest('GET', '/api/auth/course-management/login'))).toBeNull();
    expect(maxkampusRecaptchaAction(post('/api/site/sites/maxkampus/contact'))).toBeNull();
  });

  it('renders long text as headings, paragraphs and lists, never as HTML', () => {
    expect(textBlocks('## Başlık\n\nBir satır\nikinci satır\n\n- bir\n- iki\n\n<script>x</script>')).toEqual([
      { kind: 'heading', text: 'Başlık' },
      { kind: 'paragraph', text: 'Bir satır ikinci satır' },
      { kind: 'list', items: ['bir', 'iki'] },
      { kind: 'paragraph', text: '<script>x</script>' }
    ]);
    expect(isInternalLink('/fiyatlar')).toBe(true);
    expect(isInternalLink('//kotu.example')).toBe(false);
    expect(isInternalLink('https://eduivme.com')).toBe(false);
  });

  it('checks the phone and password as the service does', () => {
    for (const phone of ['0532 123 45 67', '+90 (212) 555-12-34', '5321234567', '+49 30 1234567']) expect(phoneLooksValid(phone)).toBe(true);
    for (const phone of ['12345', '0123 456 78 90', '']) expect(phoneLooksValid(phone)).toBe(false);
    expect(passwordLooksValid('Guclu-Sifre1')).toBe(true);
    expect(passwordLooksValid('zayifsifre')).toBe(false);
  });

  it('sends an owner without a running plan to the plan page', () => {
    expect(needsPlan(null)).toBe(false);
    expect(needsPlan({ requireSubscription: false, salesOpen: true, subscriptions: [], pendingOrders: [] })).toBe(false);
    expect(needsPlan({ requireSubscription: true, salesOpen: true, subscriptions: [], pendingOrders: [] })).toBe(true);
    expect(needsPlan({ requireSubscription: true, salesOpen: true, pendingOrders: [],
      subscriptions: [{ id: 's', planName: 'Kurum', endsAt: '2027-01-01', isCurrent: true }] })).toBe(false);
  });

  it('reads the maxkampüs role from the session token', () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting()] });
    const session = TestBed.inject(MaxkampusSession);
    const exp = Math.floor(Date.now() / 1000) + 600;
    expect(session.apply({ accessToken: token({ sub: 'u1', email: 'test@example.com', exp,
      'http://schemas.microsoft.com/ws/2008/06/identity/claims/role': 'CourseInstitutionOwner' }) })).toBe(true);
    expect(session.role()).toBe('owner');
    expect(session.email()).toBe('test@example.com');
    expect(session.accessToken()).not.toBe('');
    session.apply({ accessToken: token({ sub: 'u2', exp, 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role': ['CourseTeacher'] }) });
    expect(session.role()).toBe('teacher');
    // Guardians (18.12.2026): their own page, unless they also teach.
    session.apply({ accessToken: token({ sub: 'u3', exp, 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role': ['CourseGuardian'] }) });
    expect(session.role()).toBe('guardian');
    session.apply({ accessToken: token({ sub: 'u4', exp, 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role': ['CourseGuardian', 'CourseTeacher'] }) });
    expect(session.role()).toBe('teacher');
    expect(session.apply({ requiresMfa: true, mfaChallengeToken: 'c' })).toBe(false);
  });
});

describe('guardian accounts (veli planı Aşama 3, 18.12.2026)', () => {
  const child = (studentName: string, workspaceName: string, workspaceId = workspaceName) =>
    ({ studentId: studentName, studentName, workspaceId, workspaceName, relationship: 'Mother' });

  it('lists children by institution, both in Turkish order', () => {
    expect(childrenByInstitution([child('Zeynep', 'Çınar Kurs'), child('Can', 'Ankara Etüt'), child('Ömer', 'Çınar Kurs'), child('Ali', 'Çınar Kurs')]))
      .toEqual([
        { workspaceName: 'Ankara Etüt', children: [child('Can', 'Ankara Etüt')] },
        { workspaceName: 'Çınar Kurs', children: [child('Ali', 'Çınar Kurs'), child('Ömer', 'Çınar Kurs'), child('Zeynep', 'Çınar Kurs')] }
      ]);
    expect(childrenByInstitution([])).toEqual([]);
    expect(relationshipText('Father')).toBe('Baba');
    expect(relationshipText('Unknown')).toBe('Veli');
  });

  it('explains why an invitation could not be accepted', () => {
    const problem = (code: string) => new HttpErrorResponse({ status: 409, error: { code } });
    expect(guardianAcceptProblem(problem('Invitation.OtherEmail'))).toContain('başka bir e-posta');
    expect(guardianAcceptProblem(problem('Invitation.NotAvailable'))).toContain('artık geçerli değil');
    expect(guardianAcceptProblem(problem('Guardian.AlreadyLinked'))).toContain('başka bir hesap');
  });

  it('writes the guardian panel in plain Turkish (Aşama 4)', () => {
    expect(attendanceSummary([{ status: 'Present' }, { status: 'Present' }, { status: 'Absent' }, { status: 'Late' }]))
      .toBe('Geldi 2 · Geç geldi 1 · Gelmedi 1');
    expect(attendanceSummary([])).toBe('');
    expect(attendanceText('Excused')).toBe('İzinli');
    expect(completionText('Partial')).toBe('Eksik yaptı');
    expect(completionText('NotMarked')).toBe('İşaretlenmedi');
    expect(scoreText(72.5)).toBe('72,5');
    expect(scoreText(100)).toBe('100');
    expect(scoreText(null)).toBeNull();
    // 11:00Z is 14:00 in Turkey.
    expect(lessonTimeText('2026-12-18T11:00:00Z', '2026-12-18T12:00:00Z')).toBe('18 Aralık Cuma, 14:00–15:00');
  });

  it('treats a guardian invitation like a teacher invitation: no workspace, no plan', () => {
    expect(isInvitedKind('guardian')).toBe(true);
    expect(isInvitedKind('invited')).toBe(true);
    expect(isInvitedKind('institution')).toBe(false);
    expect(isInvitedKind(null)).toBe(false);
  });
});

describe('plan ending and money (20.11.2026 evening fixes)', () => {
  const now = new Date('2026-11-20T10:00:00Z').getTime();
  const billing = (...ends: string[]) => ({ requireSubscription: true, salesOpen: true, pendingOrders: [],
    subscriptions: ends.map((endsAt, index) => ({ id: String(index), planName: 'Kurum', endsAt, isCurrent: index === 0 })) });

  it('warns the owner within 14 days of the last paid period, not before and not after a renewal', () => {
    expect(planEndingSoon(billing('2026-12-01T21:00:00Z'), now)?.days).toBe(11);
    expect(planEndingSoon(billing('2026-12-20T21:00:00Z'), now)).toBeNull();
    expect(planEndingSoon(billing('2026-11-25T21:00:00Z', '2026-12-25T21:00:00Z'), now)).toBeNull();
    expect(planEndingSoon(billing('2026-11-21T00:00:00Z'), now)?.days).toBe(0);
    expect(planEndingSoon({ ...billing('2026-11-25T21:00:00Z'), requireSubscription: false }, now)).toBeNull();
  });

  it('writes Turkish lira as TL', () => {
    expect(trMoney(500, 'TRY')).toBe('500 TL');
    expect(trMoney(1250.5, 'TRY')).toBe('1.250,50 TL');
  });
});

describe('the way from sign-up to the panel', () => {
  it('shows plan, payment, approval and setup in turn', async () => {
    const { planStep, START_STEPS } = await import('../site/start-steps.component');
    expect(START_STEPS).toEqual(['Hesap', 'Plan', 'Ödeme', 'Onay', 'Kurulum']);
    expect(planStep({ subscriptions: [], pendingOrders: [] })).toBe(1);
    expect(planStep({ subscriptions: [], pendingOrders: [{ paidDeclaredAt: null }] })).toBe(2);
    expect(planStep({ subscriptions: [], pendingOrders: [{ paidDeclaredAt: '2026-11-21T10:00:00Z' }] })).toBe(3);
    expect(planStep({ subscriptions: [{ isCurrent: true }], pendingOrders: [] })).toBe(4);
  });
});

describe('signed-in guard (21.11.2026 live test)', () => {
  it('sends a signed-out visitor to /giris instead of failing after the session check', async () => {
    const { signedIn } = await import('../app.routes');
    const { Router, provideRouter } = await import('@angular/router');
    TestBed.configureTestingModule({ providers: [provideRouter([]),
      { provide: MaxkampusSession, useValue: { ensure: () => new Promise(resolve => setTimeout(() => resolve(false))) } }] });
    const result = await TestBed.runInInjectionContext(() => signedIn({} as never, { url: '/panel' } as never));
    expect(TestBed.inject(Router).serializeUrl(result as never)).toBe('/giris?donus=%2Fpanel');
  });
});

describe('maxkampus noindex (04.12.2026)', () => {
  it('treats only a missing item as noindex, not a temporary failure', () => {
    expect(isMissing(new HttpErrorResponse({ status: 404 }))).toBe(true);
    expect(isMissing(new HttpErrorResponse({ status: 503 }))).toBe(false);
    expect(isMissing(new HttpErrorResponse({ status: 0 }))).toBe(false);
    expect(isMissing(new Error('x'))).toBe(false);
  });
});
