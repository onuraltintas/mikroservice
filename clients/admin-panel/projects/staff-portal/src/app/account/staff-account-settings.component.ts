import { coachingFeedback } from '../../../../../src/app/features/coaching-portal/coaching-feedback';
import { CommonModule } from '@angular/common';
import { Component, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs/operators';
import { StaffAccountProfile, StaffAccountService } from './staff-account.service';
import { HttpClient } from '@angular/common/http';
import { environment } from '../../environments/environment';
import { StaffAuthService } from '../auth/staff-auth.service';
import { NotificationPreferencesApi, NotificationPreferencesComponent } from '../../../../../shared/notification-preferences.component';
import { getApiErrorMessage } from '../../../../../src/app/core/http/api-error-message';
import { isPasswordPolicySatisfied } from '../../../../../src/app/core/validators/password.validator';
import { PasswordRequirementsComponent } from '../../../../../src/app/shared/components/password-requirements/password-requirements.component';

@Component({
  selector: 'staff-account-settings',
  standalone: true,
  imports: [CommonModule, FormsModule, NotificationPreferencesComponent, PasswordRequirementsComponent],
  templateUrl: './staff-account-settings.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './staff-account-settings.component.scss',
})
export class StaffAccountSettingsComponent implements OnInit {
  private readonly service = inject(StaffAccountService);
  // Roadmap O8: coaching staff choose their notification channels here.
  private readonly auth = inject(StaffAuthService);
  readonly notificationApi = new NotificationPreferencesApi(inject(HttpClient), environment.apiUrl);
  readonly showNotificationPreferences = () => this.auth.activeProduct() === 'coaching';
  readonly profile = signal<StaffAccountProfile | null>(null);
  readonly isLoading = signal(true);
  readonly isSavingProfile = signal(false);
  readonly isChangingPassword = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly profileErrorMessage = signal<string | null>(null);
  readonly passwordErrorMessage = signal<string | null>(null);
  readonly successMessage = signal<string | null>(null);

  firstName = '';
  lastName = '';
  phoneNumber = '';
  currentPassword = '';
  newPassword = '';
  confirmPassword = '';

  ngOnInit(): void {
    this.loadProfile();
  }

  loadProfile(): void {
    this.errorMessage.set(null);
    this.isLoading.set(true);
    this.service.getMyProfile().pipe(finalize(() => this.isLoading.set(false))).subscribe({
      next: profile => {
        this.profile.set(profile);
        this.firstName = profile.firstName ?? '';
        this.lastName = profile.lastName ?? '';
        this.phoneNumber = profile.phoneNumber ?? '';
      },
      error: () => this.errorMessage.set('Profil bilgileri alınamadı. Lütfen yeniden deneyin.'),
    });
  }

  saveProfile(): void {
    const firstName = this.firstName.trim();
    const lastName = this.lastName.trim();
    if (firstName.length < 2 || firstName.length > 50 || lastName.length < 2 || lastName.length > 50) {
      this.profileErrorMessage.set('Ad ve soyad 2–50 karakter olmalıdır.');
      return;
    }
    this.profileErrorMessage.set(null);
    this.successMessage.set(null);
    this.isSavingProfile.set(true);
    this.service.updateMyProfile({ firstName, lastName, phoneNumber: this.phoneNumber.trim() || null })
      .pipe(finalize(() => this.isSavingProfile.set(false))).subscribe({
        next: () => {
          this.profile.update(profile => profile
            ? { ...profile, firstName, lastName, phoneNumber: this.phoneNumber.trim() || null }
            : profile);
          this.successMessage.set('Profil bilgileriniz güncellendi.');
        },
        error: () => this.profileErrorMessage.set('Profil güncellenemedi. Bilgilerinizi kontrol edip yeniden deneyin.'),
      });
  }

  changePassword(): void {
    if (!isPasswordPolicySatisfied(this.newPassword)) {
      this.passwordErrorMessage.set('Yeni şifre en az 8 karakter (en fazla 128) olmalı; büyük harf, küçük harf, rakam ve özel karakter içermelidir.');
      return;
    }
    if (!this.currentPassword || this.newPassword !== this.confirmPassword) {
      this.passwordErrorMessage.set('Mevcut şifrenizi girin ve yeni şifreyi doğrulama alanında tekrar edin.');
      return;
    }
    this.passwordErrorMessage.set(null);
    this.successMessage.set(null);
    this.isChangingPassword.set(true);
    this.service.changeMyPassword(this.currentPassword, this.newPassword)
      .pipe(finalize(() => this.isChangingPassword.set(false))).subscribe({
        next: () => {
          this.currentPassword = '';
          this.newPassword = '';
          this.confirmPassword = '';
          this.successMessage.set('Şifreniz güncellendi.');
        },
        error: (error: unknown) => this.passwordErrorMessage.set(
          getApiErrorMessage(error, 'Şifre değiştirilemedi. Mevcut şifrenizi kontrol edip yeniden deneyin.')),
      });
  }

 private readonly errorMessageFeedback=coachingFeedback(undefined,this.errorMessage);
 private readonly profileErrorMessageFeedback=coachingFeedback(undefined,this.profileErrorMessage);
 private readonly passwordErrorMessageFeedback=coachingFeedback(undefined,this.passwordErrorMessage);
 private readonly successMessageFeedback=coachingFeedback(this.successMessage);
}
