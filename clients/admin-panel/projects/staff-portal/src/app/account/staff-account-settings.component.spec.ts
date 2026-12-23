import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { vi } from 'vitest';
import { StaffAuthService } from '../auth/staff-auth.service';
import { StaffAccountSettingsComponent } from './staff-account-settings.component';

describe('StaffAccountSettingsComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [StaffAccountSettingsComponent],
      providers: [provideHttpClient(withXhr()), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('lets staff update their own profile and password with the selected product session', () => {
    const fixture = TestBed.createComponent(StaffAccountSettingsComponent);
    fixture.detectChanges();
    http.expectOne('/api/users/me').flush({
      userId: 'user-1', firstName: 'Ayşe', lastName: 'Yılmaz', email: 'ayse@example.test', role: 'Teacher', phoneNumber: '5555555555',
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Hesap ayarları');
    expect((fixture.nativeElement.querySelector('[name="email"]') as HTMLInputElement).value).toBe('ayse@example.test');

    fixture.componentInstance.firstName = 'Ayşe';
    fixture.componentInstance.lastName = 'Demir';
    fixture.componentInstance.phoneNumber = '5555555555';
    fixture.componentInstance.saveProfile();
    const update = http.expectOne('/api/users/me');
    expect(update.request.body).toEqual({ firstName: 'Ayşe', lastName: 'Demir', phoneNumber: '5555555555' });
    update.flush(null);

    fixture.componentInstance.currentPassword = 'Current123!';
    fixture.componentInstance.newPassword = 'NewPass123!';
    fixture.componentInstance.confirmPassword = 'NewPass123!';
    fixture.componentInstance.changePassword();
    const password = http.expectOne('/api/users/me/change-password');
    expect(password.request.body).toEqual({ currentPassword: 'Current123!', newPassword: 'NewPass123!' });
    password.flush(null);
  });

  it('rejects a weak or mismatched password before it reaches Identity', () => {
    const fixture = TestBed.createComponent(StaffAccountSettingsComponent);
    fixture.detectChanges();
    http.expectOne('/api/users/me').flush({ userId: 'user-1', firstName: '', lastName: '', email: '', role: 'Teacher' });
    fixture.componentInstance.currentPassword = 'current';
    fixture.componentInstance.newPassword = 'weak';
    fixture.componentInstance.confirmPassword = 'different';

    fixture.componentInstance.changePassword();

    http.expectNone('/api/users/me/change-password');
    expect(fixture.componentInstance.passwordErrorMessage()).toContain('en az 8 karakter');
  });
  it('shows the password rules up front and accepts every non-alphanumeric special character', () => {
    const fixture = TestBed.createComponent(StaffAccountSettingsComponent);
    fixture.detectChanges();
    http.expectOne('/api/users/me').flush({ userId: 'user-1', firstName: '', lastName: '', email: '', role: 'Teacher' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('En az 8 karakter; büyük harf, küçük harf, rakam ve özel karakter');
    fixture.componentInstance.currentPassword = 'eski';
    fixture.componentInstance.newPassword = 'Sifre-2026' + 'x'.repeat(119);
    fixture.componentInstance.confirmPassword = fixture.componentInstance.newPassword;
    fixture.componentInstance.changePassword();
    http.expectNone('/api/users/me/change-password');
    expect(fixture.componentInstance.passwordErrorMessage()).toContain('en az 8 karakter (en fazla 128)');
  });

  it('shows the Identity reason when the password change is rejected', () => {
    const fixture = TestBed.createComponent(StaffAccountSettingsComponent);
    fixture.detectChanges();
    http.expectOne('/api/users/me').flush({ userId: 'user-1', firstName: '', lastName: '', email: '', role: 'Teacher' });
    const attempt = (body: object | null, status: number) => {
      fixture.componentInstance.currentPassword = 'eski';
      fixture.componentInstance.newPassword = 'Sifre-2026';
      fixture.componentInstance.confirmPassword = 'Sifre-2026';
      fixture.componentInstance.changePassword();
      http.expectOne('/api/users/me/change-password').flush(body, { status, statusText: 'x' });
      expect(fixture.componentInstance.isChangingPassword()).toBe(false);
      return fixture.componentInstance.passwordErrorMessage();
    };

    expect(attempt({ error: { code: 'Auth.InvalidCredentials', description: 'Mevcut şifre hatalı.' } }, 400)).toBe('Mevcut şifre hatalı.');
    expect(attempt({ detail: 'One or more validation errors occurred.', errors: { NewPassword: ['Şifre 8-128 karakter arasında olmalı; büyük harf, küçük harf, rakam ve özel karakter içermelidir.'] } }, 400))
      .toContain('Şifre 8-128 karakter');
    expect(attempt(null, 429)).toBe('Çok fazla deneme yapıldı. Lütfen birkaç dakika bekleyip yeniden deneyin.');
  });

  it('shows notification preferences only in the coaching workspace (roadmap O8)', () => {
    vi.spyOn(TestBed.inject(StaffAuthService), 'activeProduct').mockReturnValue('coaching');
    const fixture = TestBed.createComponent(StaffAccountSettingsComponent);
    fixture.detectChanges();
    http.expectOne('/api/users/me').flush({ userId: 'user-1', firstName: 'Ayşe', lastName: 'Yılmaz', email: 'ayse@example.test', role: 'Teacher', phoneNumber: null });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('edu-notification-preferences')).not.toBeNull();
    http.expectOne('/api/notifications/preferences').flush({ data: [{ category: 'Sessions', label: 'Koçluk seansları', inApp: true, email: true }] });
    http.expectOne('/api/notifications/commercial-consents').flush({ data: [] });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Bildirim tercihleri');
  });
});
