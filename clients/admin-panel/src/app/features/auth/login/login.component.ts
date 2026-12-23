import { Component, DestroyRef, effect, inject, signal, untracked, ChangeDetectionStrategy } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { CommonModule, DOCUMENT } from '@angular/common';
import { FormsModule } from '@angular/forms';


import { AuthService, NO_ROLE_FOR_PRODUCT_CODE } from '../../../core/auth/auth.service';
import { getApiErrorMessage } from '../../../core/http/api-error-message';
import { ToasterService } from '../../../core/services/toaster.service';
import { GoogleRegistrationConsentComponent } from '../google-registration-consent.component';
import { RegistrationLegalAcceptance } from '../../../core/services/identity.service';
import { injectAuthCopy } from '../auth-voice';
import { AuthRecaptchaService } from '../../../core/auth/auth-recaptcha.service';

import { GoogleSigninButtonModule, SocialAuthService } from '@abacritt/angularx-social-login';
import { injectSiteBrand } from '../../../core/brand/site-brand';
import { siteForHost, siteHref } from '../../../../../shared/eduivme-sites';
import { AUTH_PAGES } from '../auth-shell/auth-page-content';
import { AuthShellComponent } from '../auth-shell/auth-shell.component';

@Component({
    selector: 'app-login',
    standalone: true,
    imports: [
        CommonModule,
        FormsModule,
        RouterLink,
        GoogleSigninButtonModule,
        GoogleRegistrationConsentComponent,
        AuthShellComponent
    ],
    templateUrl: './login.component.html',
    changeDetection: ChangeDetectionStrategy.Eager,
    styleUrl: './login.component.scss'
})
export class LoginComponent {
  protected readonly brand = injectSiteBrand();
    private readonly hostname = inject(DOCUMENT).location?.hostname;
    /** Redesign 18.11.2026: the page text follows the address; localhost and test hosts show the student page. */
    protected readonly page = AUTH_PAGES[siteForHost(this.hostname) ?? 'student'];
    protected readonly otherSiteHref = this.page.other ? siteHref(this.page.other.site, '/auth/login', this.hostname) : null;
    private authService = inject(AuthService);
    private router = inject(Router);
    private toaster = inject(ToasterService);
    private socialAuthService = inject(SocialAuthService);
    private destroyRef = inject(DestroyRef);
    private recaptcha = inject(AuthRecaptchaService);
    /** Paket F #12: "sen" on the Coaching site, "siz" on the management panel (eduivme.com). */
    private readonly authCopy = injectAuthCopy();
    readonly voice = this.authCopy.voice;
    readonly copy = this.authCopy.copy;
    /** Google renders its own button text; "continue_with" avoids the formal "oturum açın" on the Coaching site. */
    readonly googleButtonText = this.voice === 'sen' ? 'continue_with' as const : 'signin_with' as const;

    isLoading = signal(false);
    googleRegistrationToken = signal('');
    errorMessage = signal<string | null>(null);
    showResendLink = signal(false);
    showSupportLink = signal(false);
    resendingEmail = signal(false);
    mfaStage = signal<'none' | 'setup' | 'verify' | 'recovery'>('none');
    mfaSecret = signal('');
    mfaOtpAuthUri = signal('');
    recoveryCodes = signal<string[]>([]);
    mfaChallengeToken = '';
    mfaSetupToken = '';
    mfaCode = '';
    mfaRecoveryCode = '';

    // Password Flow Properties
    email = '';
    password = '';
    rememberMe = false; // Yeni özellik
    hidePassword = signal(true);

    /** Live test 16.11.2026 (#2): the security token is made while the password is typed, not after the button is pressed. */
    prepareSignIn() { this.recaptcha.prepareToken('auth_login'); }

    constructor() {
        this.recaptcha.warmUp();
        // F4: a route guard or a refused refresh ended a session without any role in this product; say why here,
        // also when that happens after this page opened (the startup refresh).
        effect(() => {
            if (!this.authService.signInNotice?.()) return;
            untracked(() => {
                const notice = this.authService.consumeSignInNotice();
                if (notice) this.errorMessage.set(this.serverMessage(notice, this.copy.loginFailed));
            });
        });

        // Listen for Google Login
        this.socialAuthService.authState
            .pipe(takeUntilDestroyed(this.destroyRef))
            .subscribe((user) => {
                if (user && user.idToken) {
                    void this.handleGoogleLogin(user.idToken);
                }
            });
    }

    async handleGoogleLogin(idToken: string) {
        if (this.isLoading() || this.googleRegistrationToken()) return;
        this.isLoading.set(true);
        try {
            const result = await this.authService.loginWithGoogle(idToken);
            if (result.requiresLegalAcceptance && result.registrationToken) {
                this.googleRegistrationToken.set(result.registrationToken);
                this.errorMessage.set(null);
                return;
            }
            if (result.requiresMfa) {
                await this.beginMfa(result.mfaChallengeToken, result.mfaEnrollmentRequired);
            } else {
                this.toaster.success('Google ile giriş başarılı!');
            }
        } catch (error: any) {
            console.error('Google Login Error:', error);
            const errorCode = error.error?.code; // Changed from error.error?.Error which was likely incorrect based on typical formatting
            // Better yet, let's look at the structure. Usually it's error.error.Code or error.Code depending on HttpErrorResponse
            // Assuming standard format { Error: { Code: ..., Description: ... } } or { code: ..., message: ... }

            // Backend returns: Result.Failure(new Error("Code", "Message")) -> serialized as { code: "...", message: "...", ... } or similar.
            // Let's assume error.error.code based on previous logic.

            const errorMsg = this.serverMessage(error, 'Bir hata oluştu.');

            /* MAINTENANCE MODE HANDLING & REGISTRATION CHECK */
            if (errorCode === 'Auth.LegalAcceptanceRequired') {
                this.toaster.info(this.copy.legalAcceptanceNeeded);
                await this.router.navigate(['/auth/register/student']);
            } else if (errorCode === 'System.MaintenanceMode') {
                this.errorMessage.set(errorMsg);
                this.toaster.warning('⚠️ Sistem Bakım Modu Aktif');
            } else if (errorCode === 'Auth.UserInactive') {
                this.errorMessage.set(this.copy.userInactive);
                this.toaster.error(this.copy.userInactiveToast);
            } else if (errorCode === 'Identity.RegistrationDisabled') {
                this.errorMessage.set(errorMsg);
                this.toaster.info('Yeni Kullanıcı Kaydı Kapalı');
            } else {
                this.toaster.error(errorMsg);
                this.errorMessage.set(errorMsg);
            }
        } finally {
            this.isLoading.set(false);
        }
    }

    async completeGoogleRegistration(acceptances: RegistrationLegalAcceptance[]) {
        if (!this.googleRegistrationToken() || this.isLoading() || acceptances.length !== 3) return;
        this.isLoading.set(true);
        this.errorMessage.set(null);
        try {
            const result = await this.authService.completeGoogleRegistration(this.googleRegistrationToken(), acceptances);
            this.googleRegistrationToken.set('');
            if (result.requiresMfa) await this.beginMfa(result.mfaChallengeToken, result.mfaEnrollmentRequired);
        } catch (error: any) {
            this.errorMessage.set(getApiErrorMessage(error, this.copy.googleRegistrationFailed, { voice: this.voice }));
            if (error.error?.code === 'Auth.GoogleRegistrationExpired') this.googleRegistrationToken.set('');
        } finally { this.isLoading.set(false); }
    }

    cancelGoogleRegistration() {
        this.googleRegistrationToken.set('');
        this.errorMessage.set(null);
    }

    async onSubmit(event: Event) {
        event.preventDefault();

        if (!this.email || !this.password) return;

        this.isLoading.set(true);
        this.errorMessage.set(null);

        try {
            // rememberMe bilgisini de gönderiyoruz
            const result = await this.authService.loginWithPassword(this.email, this.password, this.rememberMe);
            if (result.requiresMfa) {
                await this.beginMfa(result.mfaChallengeToken, result.mfaEnrollmentRequired);
            } else {
                this.toaster.success(this.copy.loginSuccess);
            }
        } catch (error: any) {
            console.error('Login error:', error);

            const errorCode = error.error?.code;

            /* MAINTENANCE MODE HANDLING */
            if (errorCode === 'System.MaintenanceMode') {
                this.errorMessage.set(this.serverMessage(error, 'Sistem bakım modundadır.'));
                this.toaster.warning('⚠️ Bakım Modu Aktif');
            } else if (errorCode === 'Auth.EmailNotConfirmed') {
                this.errorMessage.set(this.copy.emailNotConfirmed);
                this.showResendLink.set(true);
            } else if (errorCode === 'Auth.UserInactive') {
                this.errorMessage.set(this.copy.userInactive);
                this.showSupportLink.set(true);
            } else {
                this.errorMessage.set(this.serverMessage(error, this.copy.loginFailed));
            }
            this.isLoading.set(false);
        }
    }

    async submitMfa() {
        if (!this.mfaChallengeToken || this.mfaCode.length !== 6) return;

        this.isLoading.set(true);
        this.errorMessage.set(null);
        try {
            if (this.mfaStage() === 'setup') {
                const codes = await this.authService.enableMfa(
                    this.mfaChallengeToken,
                    this.mfaSetupToken,
                    this.mfaCode);
                this.recoveryCodes.set(codes);
                this.mfaCode = '';
                this.mfaStage.set('recovery');
                this.toaster.success('İki adımlı doğrulama etkinleştirildi.');
                return;
            }

            await this.authService.verifyMfa(this.mfaChallengeToken, this.mfaCode);
            this.toaster.success('Giriş doğrulandı.');
        } catch (error: any) {
            this.leaveMfaWhenRoleLess(error);
            this.errorMessage.set(this.serverMessage(error, 'Doğrulama kodu geçersiz.'));
        } finally {
            this.isLoading.set(false);
        }
    }

    async submitRecoveryCode() {
        if (!this.mfaChallengeToken || !this.mfaRecoveryCode.trim()) return;

        this.isLoading.set(true);
        try {
            await this.authService.verifyMfa(
                this.mfaChallengeToken,
                null,
                this.mfaRecoveryCode.trim());
            this.toaster.success('Kurtarma koduyla giriş doğrulandı.');
        } catch (error: any) {
            this.leaveMfaWhenRoleLess(error);
            this.errorMessage.set(this.serverMessage(error, 'Kurtarma kodu geçersiz.'));
        } finally {
            this.isLoading.set(false);
        }
    }

    async finishMfaEnrollment() {
        try {
            await this.authService.navigateToLanding();
        } catch (error: unknown) {
            this.leaveMfaWhenRoleLess(error);
            this.errorMessage.set(this.serverMessage(error, this.copy.loginFailed));
        }
    }

    /** F4: a session without any role was ended; go back to the sign-in form that shows the reason. */
    private leaveMfaWhenRoleLess(error: unknown) {
        if ((error as { error?: { code?: unknown } } | null)?.error?.code !== NO_ROLE_FOR_PRODUCT_CODE) return;
        this.mfaStage.set('none');
        this.mfaChallengeToken = '';
        this.mfaSetupToken = '';
        this.mfaCode = '';
        this.mfaRecoveryCode = '';
        this.recoveryCodes.set([]);
    }

    private async beginMfa(challengeToken: string | null, enrollmentRequired: boolean) {
        if (!challengeToken) {
            throw new Error('MFA challenge alınamadı.');
        }

        this.mfaChallengeToken = challengeToken;
        this.password = '';
        if (!enrollmentRequired) {
            this.mfaStage.set('verify');
            return;
        }

        const setup = await this.authService.startMfaSetup(challengeToken);
        this.mfaSecret.set(setup.secret);
        this.mfaOtpAuthUri.set(setup.otpAuthUri);
        this.mfaSetupToken = setup.setupToken;
        this.mfaStage.set('setup');
    }

    async resendVerification() {
        if (!this.email) return;

        this.resendingEmail.set(true);
        try {
            await this.authService.resendVerificationEmail(this.email);
            this.toaster.success(this.copy.resendAccepted);
            this.showResendLink.set(false);
        } catch (error: any) {
            this.toaster.error(this.serverMessage(error, 'E-posta gönderilemedi.'));
        } finally {
            this.resendingEmail.set(false);
        }
    }

    onLogin() {
        // Fallback or Social Login could use this
        this.authService.login();
    }

    /** Paket F L8: the server's text, rewritten with "sen" on the Coaching site (eduivme.com keeps it as is). */
    private serverMessage(error: unknown, fallback: string): string {
        return getApiErrorMessage(error, fallback, { voice: this.voice });
    }

    togglePasswordVisibility() {
        this.hidePassword.update(v => !v);
    }

    navigateToSupport() {
        this.router.navigate(['/auth/support']);
    }
}
