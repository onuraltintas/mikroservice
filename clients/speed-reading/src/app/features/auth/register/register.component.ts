import { AfterViewInit, Component, inject, OnDestroy, PLATFORM_ID, ChangeDetectionStrategy } from '@angular/core';
import { CommonModule, isPlatformBrowser } from '@angular/common';
import { FormBuilder, FormGroup, Validators, ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatButtonModule } from '@angular/material/button';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatDividerModule } from '@angular/material/divider';
import { MatIconModule } from '@angular/material/icon';
import { finalize } from 'rxjs/operators';
import { AuthService } from '../../../core/services/auth.service';
import { environment } from '../../../../environments/environment';
import {
  GoogleIdentityCallback,
  GoogleIdentityService,
  GoogleIdentityResponse
} from '../../../core/services/google-identity.service';
import { strongPasswordValidator, PASSWORD_ERROR_MESSAGES } from '../../../shared/validators/password.validator';
import { resolveAuthDestination, resolveInvitationReturnUrl } from '../auth-role-routing';
import { getErrorMessage } from '../../../core/utils/error-message';
import { PasswordRequirementsComponent } from '../../../shared/components/password-requirements/password-requirements.component';
import { RegistrationLegalAcceptance } from '../../../core/models/user.model';
import { RegistrationLegalConsentComponent } from '../registration-legal-consent.component';
import { ExistingProductJoinComponent } from '../existing-product-join.component';
import { RegistrationShellComponent } from '../registration-shell.component';
import { ParentPanelEntryComponent } from '../parent-panel-entry.component';
import { readVerificationEmailOutcome, registrationSuccessCopy } from '../registration-outcome';
import { RegistrationVerifiedComponent } from '../registration-verified.component';

@Component({
  selector: 'app-register',
  standalone: true,
  imports: [PasswordRequirementsComponent, 
    ExistingProductJoinComponent,
    RegistrationVerifiedComponent,
    RegistrationShellComponent,
    CommonModule,
    ReactiveFormsModule,
    MatCardModule,
    MatFormFieldModule,
    MatInputModule,
    MatButtonModule,
    MatProgressSpinnerModule,
    MatDividerModule,
    MatIconModule,
    RegistrationLegalConsentComponent,
    ParentPanelEntryComponent
  ],
  templateUrl: './register.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './register.component.scss'
})
export class RegisterComponent implements AfterViewInit, OnDestroy {
  private readonly fb = inject(FormBuilder);
  private readonly authService = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly platformId = inject(PLATFORM_ID);
  private readonly googleIdentity = inject(GoogleIdentityService);
  private readonly googleCallback: GoogleIdentityCallback = (response: GoogleIdentityResponse) =>
    this.handleGoogleResponse(response);

  registerForm: FormGroup;
  loading = false;
  error = '';
  passwordErrorMessages = PASSWORD_ERROR_MESSAGES;
  hidePassword = true; // Added visibility toggle state
  hideConfirmPassword = true;
  joinExisting = false;
  legalReady = false;
  legalAcceptances: RegistrationLegalAcceptance[] = [];
  successMessage = '';
  /** The address was already verified: the form is replaced by "sign in now" instead of redirecting. */
  alreadyVerified = false;
  verifiedMessage = '';

  constructor() {
    this.registerForm = this.fb.group({
      firstName: ['', Validators.required],
      lastName: ['', Validators.required],
      email: ['', [Validators.required, Validators.email]],
      password: ['', [Validators.required, strongPasswordValidator()]],
      confirmPassword: ['', [Validators.required]]
    }, { validators: this.passwordMatchValidator });
  }

  passwordMatchValidator(g: FormGroup) {
    const password = g.get('password')?.value;
    const confirmControl = g.get('confirmPassword');
    const confirm = confirmControl?.value;

    if (password && confirm && password !== confirm) {
      confirmControl?.setErrors({ ...confirmControl.errors, mismatch: true });
      return { mismatch: true };
    } else {
      if (confirmControl?.hasError('mismatch')) {
        const { mismatch, ...otherErrors } = confirmControl.errors || {};
        confirmControl.setErrors(Object.keys(otherErrors).length ? otherErrors : null);
      }
      return null;
    }
  }

  ngAfterViewInit(): void {
    if (!isPlatformBrowser(this.platformId)) return;

    const buttonElement = document.getElementById('google-signup-button');
    if (!buttonElement) {
      console.error('Google Sign-Up button element not found');
      return;
    }

    this.googleIdentity.renderButton(buttonElement, 'signup_with', this.googleCallback)
      .catch(error => {
        console.error('Error initializing Google Sign-Up:', error);
        this.error = 'Google ile kayıt hizmeti şu anda kullanılamıyor.';
      });
  }

  ngOnDestroy(): void {
    this.googleIdentity.clearCallback(this.googleCallback);
  }

  private handleGoogleResponse(response: any): void {
    if (this.loading) return;
    this.loading = true;
    this.error = '';

    this.authService.googleAuth(response.credential).pipe(
      finalize(() => this.loading = false)
    ).subscribe({
      next: (authResponse) => {
        const invitationReturnUrl = this.getInvitationReturnUrl();
        if (invitationReturnUrl) {
          this.router.navigateByUrl(invitationReturnUrl);
          return;
        }

        const destination = resolveAuthDestination(authResponse.roles);
        if (destination === 'student') {
          this.router.navigate(['/student/dashboard']);
        } else if (destination === 'teacher' || destination === 'institution') {
          this.router.navigate(['/teacher/dashboard']);
        } else if (destination === 'exercisePreview') {
          this.router.navigate(['/student/exercises']);
        } else if (destination === 'coach') {
          this.router.navigate(['/coaching/dashboard']);
        } else {
          this.router.navigate(['/']);
        }
      },
      error: (err) => {
        this.error = getErrorMessage(err, 'Google ile kayıt tamamlanamadı. Biraz sonra yeniden dene.', { voice: 'sen' });
        this.loading = false;
      }
    });
  }

  private async redirectToCentralAdmin(): Promise<void> {
    await this.authService.handoffToCentralAdmin();
    if (typeof window !== 'undefined') {
      window.location.replace(environment.centralAdminLoginUrl);
    }
  }

  onSubmit(): void {
    if (this.registerForm.invalid || !this.hasRequiredLegalAcceptances) {
      return;
    }

    this.loading = true;
    this.error = '';

    this.authService.register({ ...this.registerForm.value, legalAcceptances: this.legalAcceptances }).pipe(
      finalize(() => this.loading = false)
    ).subscribe({
      next: (response) => {
        const outcome = readVerificationEmailOutcome(response);
        const message = registrationSuccessCopy(outcome, 'sen').message;
        if (outcome === 'notRequired') {
          this.successMessage = '';
          this.error = '';
          this.verifiedMessage = message;
          this.alreadyVerified = true;
          return;
        }
        this.successMessage = message;
        this.router.navigate(['/auth/login'], {
          queryParams: { registered: 'true', message: this.successMessage, ...this.loginQueryParams }
        });
      },
      error: (err) => {
        this.error = getErrorMessage(err, 'Kayıt tamamlanamadı. Biraz sonra yeniden dene.', { voice: 'sen', conflictIsDuplicateAccount: true });
        this.loading = false;
      }
    });
  }

  get loginQueryParams(): Record<string, string> {
    const returnUrl = this.getInvitationReturnUrl();
    return returnUrl ? { returnUrl } : {};
  }

  private getInvitationReturnUrl(): string | null {
    return resolveInvitationReturnUrl(this.route.snapshot.queryParamMap.get('returnUrl'));
  }

  get hasRequiredLegalAcceptances(): boolean {
    return this.legalReady && this.legalAcceptances.length === 3;
  }
}
