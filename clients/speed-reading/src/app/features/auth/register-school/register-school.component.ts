import { Component, OnInit, inject, ChangeDetectionStrategy } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormBuilder, FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatDividerModule } from '@angular/material/divider';
import { MatSelectModule } from '@angular/material/select';
import { NgxMatSelectSearchModule } from 'ngx-mat-select-search';
import { AuthService } from '../../../core/services/auth.service';
import { RegisterInstitutionRequest } from '../../../core/models/user.model';
import { strongPasswordValidator } from '../../../shared/validators/password.validator';
import { DistrictOption, LocationsService, ProvinceOption } from '../../../core/services/locations.service';
import { getErrorMessage } from '../../../core/utils/error-message';
import { PasswordRequirementsComponent } from '../../../shared/components/password-requirements/password-requirements.component';
import { RegistrationLegalAcceptance } from '../../../core/models/user.model';
import { RegistrationLegalConsentComponent } from '../registration-legal-consent.component';
import { ExistingProductJoinComponent } from '../existing-product-join.component';
import { RegistrationShellComponent } from '../registration-shell.component';
import { readVerificationEmailOutcome, registrationSuccessCopy } from '../registration-outcome';
import { RegistrationVerifiedComponent } from '../registration-verified.component';

@Component({
  selector: 'app-register-school',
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
    MatIconModule,
    MatProgressSpinnerModule,
    MatDividerModule,
    MatSelectModule,
    NgxMatSelectSearchModule,
    RegistrationLegalConsentComponent
  ],
  templateUrl: './register-school.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./register-school.component.scss']
})
export class RegisterSchoolComponent implements OnInit {
  private fb = inject(FormBuilder);
  private authService = inject(AuthService);
  private router = inject(Router);
  private locations = inject(LocationsService);

  isLoading = false;
  error = '';
  successMessage = '';
  /** The address was already verified: the form is replaced by "sign in now" instead of redirecting. */
  alreadyVerified = false;
  verifiedMessage = '';
  hidePassword = true;
  hideConfirmPassword = true;
  provinces: ProvinceOption[] = [];
  districts: DistrictOption[] = [];
  filteredProvinces: ProvinceOption[] = [];
  filteredDistricts: DistrictOption[] = [];
  readonly provinceFilter = new FormControl('', { nonNullable: true });
  readonly districtFilter = new FormControl('', { nonNullable: true });
  joinExisting = false;
  legalReady = false;
  legalAcceptances: RegistrationLegalAcceptance[] = [];

  registerForm = this.fb.group({
    schoolName: ['', [Validators.required, Validators.minLength(3)]],
    contactEmail: ['', [Validators.required, Validators.email]],
    phoneNumber: ['', [Validators.required, Validators.pattern('^[0-9\\+\\-\\(\\) \\s]{10,20}$')]], // Standardized Validation
    address: [''], // Optional
    provinceId: ['', Validators.required],
    districtId: ['', Validators.required],
    firstName: ['', [Validators.required, Validators.minLength(2)]],
    lastName: ['', [Validators.required, Validators.minLength(2)]],
    adminEmail: ['', [Validators.required, Validators.email]],
    password: ['', [Validators.required, strongPasswordValidator()]],
    confirmPassword: ['', [Validators.required]]
  }, {
    validators: this.passwordMatchValidator
  });

  passwordMatchValidator(g: any) {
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

  ngOnInit(): void {
    this.locations.getProvinces().subscribe({
      next: provinces => {
        this.provinces = provinces;
        this.filteredProvinces = provinces;
      },
      error: () => this.error = 'Konum seçenekleri yüklenemedi. Lütfen sayfayı yenileyin.'
    });
    this.provinceFilter.valueChanges.subscribe(search => {
      this.filteredProvinces = this.filterOptions(this.provinces, search);
    });
    this.districtFilter.valueChanges.subscribe(search => {
      this.filteredDistricts = this.filterOptions(this.districts, search);
    });
  }

  onProvinceChange(): void {
    const provinceId = this.registerForm.controls.provinceId.value;
    this.registerForm.controls.districtId.reset();
    this.districtFilter.setValue('');
    this.districts = [];
    this.filteredDistricts = [];
    if (!provinceId) return;

    this.locations.getDistricts(provinceId).subscribe({
      next: districts => {
        this.districts = districts;
        this.filteredDistricts = districts;
      },
      error: () => this.error = 'İlçe seçenekleri yüklenemedi. Lütfen ili yeniden seçin.'
    });
  }

  private filterOptions<T extends ProvinceOption>(options: T[], search: string): T[] {
    const normalized = search.trim().toLocaleLowerCase('tr-TR');
    return normalized ? options.filter(option =>
      option.name.toLocaleLowerCase('tr-TR').includes(normalized)) : options;
  }

  onSubmit() {
    if (this.registerForm.invalid || !this.hasRequiredLegalAcceptances) return;

    this.isLoading = true;
    this.error = '';

    const formValue = this.registerForm.value;
    const request: RegisterInstitutionRequest = {
      Email: formValue.adminEmail!,
      Password: formValue.password!,
      FirstName: formValue.firstName!,
      LastName: formValue.lastName!,
      InstitutionName: formValue.schoolName!,
      InstitutionType: 1,
      Phone: formValue.phoneNumber!,
      ProvinceId: formValue.provinceId!,
      DistrictId: formValue.districtId!,
      legalAcceptances: this.legalAcceptances
    };

    this.authService.registerInstitution(request).subscribe({
      next: (response) => {
        const outcome = readVerificationEmailOutcome(response);
        const message = registrationSuccessCopy(outcome, 'siz').message;
        this.isLoading = false;
        if (outcome === 'notRequired') {
          this.successMessage = '';
          this.error = '';
          this.verifiedMessage = message;
          this.alreadyVerified = true;
          return;
        }
        this.successMessage = message;
        setTimeout(() => {
          this.router.navigate(['/auth/login']);
        }, 3000);
      },
      error: (err) => {
        this.error = getErrorMessage(err, 'Kayıt tamamlanamadı. Lütfen biraz sonra yeniden deneyin.', { conflictIsDuplicateAccount: true });
        this.isLoading = false;
      }
    });
  }

  get hasRequiredLegalAcceptances(): boolean {
    return this.legalReady && this.legalAcceptances.length === 3;
  }
}
