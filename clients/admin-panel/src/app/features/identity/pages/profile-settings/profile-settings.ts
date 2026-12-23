import { Component, OnInit, inject, signal, PLATFORM_ID, ChangeDetectionStrategy } from '@angular/core';
import { CommonModule, isPlatformBrowser } from '@angular/common';
import { FormBuilder, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { FormsModule } from '@angular/forms';
import { IdentityService, UserProfileDto } from '../../../../core/services/identity.service';
import { ToasterService } from '../../../../core/services/toaster.service';
import { AuthService, MfaSetupResponse } from '../../../../core/auth/auth.service';
import { GoogleLoginProvider, SocialAuthService } from '@abacritt/angularx-social-login';

import { RouterModule } from '@angular/router';
import { getApiErrorMessage } from '../../../../core/http/api-error-message';
import { strongPasswordValidator } from '../../../../core/validators/password.validator';
import { PasswordRequirementsComponent } from '../../../../shared/components/password-requirements/password-requirements.component';

@Component({
    selector: 'app-profile-settings',
    standalone: true,
    imports: [CommonModule, FormsModule, ReactiveFormsModule, RouterModule, PasswordRequirementsComponent],
    templateUrl: './profile-settings.html',
    changeDetection: ChangeDetectionStrategy.Eager,
    styleUrl: './profile-settings.scss'
})
export class ProfileSettingsComponent implements OnInit {
    private fb = inject(FormBuilder);
    private identityService = inject(IdentityService);
    private toaster = inject(ToasterService);
    private authService = inject(AuthService);
    private socialAuthService = inject(SocialAuthService);
    private platformId = inject(PLATFORM_ID);

    profileForm!: FormGroup;
    passwordForm!: FormGroup;

    user = signal<UserProfileDto | null>(null);
    loading = signal(true);
    savingProfile = signal(false);
    savingPassword = signal(false);
    passwordError = signal<string | null>(null);
    linkingGoogle = signal(false);
    mfaSetup = signal<MfaSetupResponse | null>(null);
    mfaCurrentPassword = '';
    mfaCode = '';
    mfaRecoveryCodes = signal<string[]>([]);
    mfaLoading = signal(false);
    mfaEnabling = signal(false);

    ngOnInit() {
        this.initForms();

        if (!isPlatformBrowser(this.platformId)) {
            this.loading.set(false);
            return;
        }

        this.loadProfile();
    }

    private initForms() {
        this.profileForm = this.fb.group({
            firstName: ['', [Validators.required, Validators.minLength(2)]],
            lastName: ['', [Validators.required, Validators.minLength(2)]],
            email: [{ value: '', disabled: true }], // Email usually cannot be changed easily
            phoneNumber: ['']
        });

        this.passwordForm = this.fb.group({
            currentPassword: ['', [Validators.required]],
            newPassword: ['', [Validators.required, strongPasswordValidator()]],
            confirmPassword: ['', [Validators.required]]
        }, {
            validators: this.passwordMatchValidator
        });
    }

    private passwordMatchValidator(g: FormGroup) {
        const newPassword = g.get('newPassword')?.value;
        const confirmPassword = g.get('confirmPassword')?.value;
        return newPassword === confirmPassword ? null : { mismatch: true };
    }

    loadProfile() {
        this.loading.set(true);
        this.identityService.getMyProfile().subscribe({
            next: (res) => {
                this.user.set(res);
                this.profileForm.patchValue({
                    firstName: res.firstName,
                    lastName: res.lastName,
                    email: res.email,
                    phoneNumber: res.phoneNumber
                });
                this.loading.set(false);
            },
            error: () => {
                this.toaster.error('Profil bilgileri yüklenemedi. Sayfayı yenileyip yeniden deneyin.');
                this.loading.set(false);
            }
        });
    }

    updateProfile() {
        if (this.profileForm.invalid) return;

        this.savingProfile.set(true);
        this.identityService.updateMyProfile(this.profileForm.value).subscribe({
            next: () => {
                this.toaster.success('Profiliniz başarıyla güncellendi.');
                this.savingProfile.set(false);
                // We might want to refresh the global user profile in AuthService if it changed
                // For now, let's just reload local data
                this.loadProfile();
            },
            error: () => {
                this.toaster.error('Profil güncellenirken bir hata oluştu.');
                this.savingProfile.set(false);
            }
        });
    }

    updatePassword() {
        if (this.passwordForm.invalid) return;

        this.savingPassword.set(true);
        this.passwordError.set(null);
        const { currentPassword, newPassword } = this.passwordForm.value;

        this.identityService.changeMyPassword({ currentPassword, newPassword }).subscribe({
            next: () => {
                this.toaster.success('Şifreniz başarıyla güncellendi.');
                this.passwordForm.reset();
                this.savingPassword.set(false);
            },
            error: (err) => {
                const errorMsg = getApiErrorMessage(err, 'Şifre güncellenirken bir hata oluştu. Lütfen yeniden deneyin.');
                this.passwordError.set(errorMsg);
                this.toaster.error(errorMsg);
                this.savingPassword.set(false);
            }
        });
    }

    async linkGoogleAccount() {
        if (this.linkingGoogle()) return;

        this.linkingGoogle.set(true);
        try {
            const googleUser = await this.socialAuthService.signIn(GoogleLoginProvider.PROVIDER_ID);
            if (!googleUser?.idToken) {
                throw new Error('Google kimlik doğrulama belirteci alınamadı.');
            }

            await this.authService.linkGoogleAccount(googleUser.idToken);
            this.toaster.success('Google hesabınız başarıyla bağlandı.');
        } catch (error: any) {
            const message = error?.error?.message
                || error?.error?.description
                || 'Google hesabı bağlanamadı.';
            this.toaster.error(message);
        } finally {
            this.linkingGoogle.set(false);
        }
    }

    async startMfaSetup() {
        if (this.mfaLoading() || this.user()?.mfaEnabled || !this.mfaCurrentPassword.trim()) return;

        this.mfaLoading.set(true);
        try {
            const setup = await this.authService.startAuthenticatedMfaSetup(this.mfaCurrentPassword.trim());
            if (!setup.challengeToken) {
                throw new Error('MFA kurulumu için doğrulama isteği alınamadı.');
            }
            this.mfaSetup.set(setup);
            this.mfaRecoveryCodes.set([]);
            this.mfaCurrentPassword = '';
        } catch (error: any) {
            const message = error?.error?.message
                || error?.error?.description
                || 'MFA kurulumu başlatılamadı.';
            this.toaster.error(message);
        } finally {
            this.mfaLoading.set(false);
        }
    }

    async enableMfa() {
        const setup = this.mfaSetup();
        const code = this.mfaCode.trim();
        if (!setup?.challengeToken || !/^\d{6}$/.test(code) || this.mfaEnabling()) return;

        this.mfaEnabling.set(true);
        try {
            const recoveryCodes = await this.authService.enableMfa(
                setup.challengeToken,
                setup.setupToken,
                code);
            this.mfaRecoveryCodes.set(recoveryCodes);
            this.mfaSetup.set(null);
            this.mfaCode = '';
            this.user.update(current => current ? { ...current, mfaEnabled: true } : current);
            this.toaster.success('İki adımlı doğrulama etkinleştirildi. Kurtarma kodlarını güvenli bir yerde saklayın.');
        } catch (error: any) {
            const message = error?.error?.message
                || error?.error?.description
                || 'MFA etkinleştirilemedi.';
            this.toaster.error(message);
        } finally {
            this.mfaEnabling.set(false);
        }
    }
}
