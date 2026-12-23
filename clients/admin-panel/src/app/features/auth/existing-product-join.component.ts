import { ChangeDetectorRef, Component, Input, inject, ChangeDetectionStrategy } from '@angular/core';
import { finalize } from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpClient } from '@angular/common/http';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatInputModule } from '@angular/material/input';
import { RegistrationLegalConsentComponent } from './registration-legal-consent.component';
import { RegistrationLegalAcceptance } from '../../core/services/identity.service';
import { environment } from '../../../environments/environment';
import { VERIFICATION_DELAY_NOTE, readVerificationEmailOutcome } from './register/registration-outcome';
import { getApiErrorMessage } from '../../core/http/api-error-message';
import { AUTH_VOICE } from './auth-voice';

@Component({
  selector: 'app-existing-product-join',
  standalone: true,
  imports: [ReactiveFormsModule, MatInputModule, RegistrationLegalConsentComponent],
  template: `
    <section aria-label="Mevcut hesapla servise katılım">
      <h3>{{ copy.heading }}</h3>
      <p>{{ copy.intro }}</p>
      @if (joined) {
        <p role="status">{{ joinedMessage }}</p>
        <a [href]="loginUrl" data-testid="join-login-link">{{ verificationEmailSent ? copy.loginAfterVerification : copy.login }}</a>
      } @else {
        <form [formGroup]="form" (ngSubmit)="submit()">
          <mat-form-field appearance="outline">
            <mat-label>Mevcut e-posta adresi</mat-label>
            <input matInput type="email" autocomplete="username" formControlName="email" [readonly]="loading">
          </mat-form-field>
          <mat-form-field appearance="outline">
            <mat-label>Mevcut şifre</mat-label>
            <input matInput type="password" autocomplete="current-password" formControlName="password" [readonly]="loading">
          </mat-form-field>
          @if (account === 'institution' && institutions.length) {
            <mat-form-field appearance="outline">
              <mat-label>Katılınacak kurum</mat-label>
              <select matNativeControl aria-label="Katılınacak kurum" [value]="selectedInstitutionId"
                (change)="selectedInstitutionId = $any($event.target).value" [disabled]="loading">
                <option value="" disabled>{{ copy.chooseInstitution }}</option>
                @for (institution of institutions; track institution.id) {
                  <option [value]="institution.id">{{ institution.name }}, {{ institution.role === 'Owner' ? 'Kurum sahibi' : institution.role === 'Admin' ? 'Yönetici' : 'Yetkili' }}</option>
                }
              </select>
              <mat-hint>{{ copy.institutionHint }}</mat-hint>
            </mat-form-field>
          }
          <mat-form-field appearance="outline">
            <mat-label>İki adımlı doğrulama kodu (varsa)</mat-label>
            <input matInput inputmode="numeric" autocomplete="one-time-code" maxlength="6" formControlName="mfaCode">
            <mat-hint>{{ copy.mfaHint }}</mat-hint>
          </mat-form-field>
          <app-registration-legal-consent [product]="product"
            (acceptancesChange)="legalAcceptances = $event"
            (readinessChange)="legalReady = $event" />
          @if (error) { <p role="alert">{{ error }}</p> }
          <button class="ds-btn ds-btn--primary ds-btn--block" type="submit" [disabled]="loading || form.invalid || !legalReady || legalAcceptances.length !== 3">
            {{ loading ? 'Katılım tamamlanıyor…' : 'Bu servise katıl' }}
          </button>
        </form>
      }
    </section>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`
    :host { display: block; margin: 0 0 18px; }
    section { display: flex; flex-direction: column; gap: 14px; padding: 18px; border: 1px solid var(--ds-line); border-radius: var(--ds-radius); background: var(--ds-surface); }
    h3 { margin: 0; color: var(--ds-text); font-size: 18px; font-weight: 600; }
    p { margin: 0; color: var(--ds-muted); line-height: 1.5; }
    form { display: flex; flex-direction: column; gap: 14px; }
    [role="alert"] { color: var(--ds-danger); }
    [role="status"] { color: var(--ds-success); }
    a { color: var(--ds-link); font-weight: 600; }
  `]
})
export class ExistingProductJoinComponent {
  @Input() product: 'coaching' | 'speed-reading' = 'coaching';
  @Input() account: 'student' | 'teacher' | 'institution' = 'student';
  private readonly http = inject(HttpClient);
  private readonly changeDetector = inject(ChangeDetectorRef);
  private readonly fb = inject(FormBuilder);
  private readonly hostVoice = inject(AUTH_VOICE);
  form = this.fb.nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', [Validators.required, Validators.maxLength(1024)]],
    mfaCode: ['', Validators.pattern(/^\d{6}$/)]
  });
  loading = false;
  joined = false;
  joinedMessage = '';
  verificationEmailSent = false;
  error = '';
  legalReady = false;
  legalAcceptances: RegistrationLegalAcceptance[] = [];
  institutions: { id: string; name: string; role: string }[] = [];
  selectedInstitutionId = '';

  constructor() {
    for (const control of [this.form.controls.email, this.form.controls.password]) {
      control.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.clearInstitutions());
    }
  }

  private clearInstitutions(): void {
    this.institutions = [];
    this.selectedInstitutionId = '';
  }

  /**
   * Review #6: students are addressed with "sen", teachers and institutions with "siz". Paket F #12 (07.11.2026):
   * every sign-up on the Coaching sites uses "sen".
   */
  get voice(): 'sen' | 'siz' {
    return this.account === 'student' || this.product === 'coaching' ? 'sen' : 'siz';
  }

  get copy(): JoinCopy {
    return JOIN_COPY[this.voice];
  }

  get loginUrl(): string {
    if (this.account === 'institution') return `${environment.institutionPortalUrl}?product=${this.product}`;
    if (this.account !== 'student') return `${environment.staffPortalUrl}?product=${this.product}`;
    // Third review: a Coaching student signs in on the Coaching site they are on (maxkoc.com).
    return this.product === 'coaching' ? '/auth/login' : 'https://masterhizliokuma.com/auth/login';
  }

  submit(): void {
    if (this.loading || this.joined || this.form.invalid || !this.legalReady || this.legalAcceptances.length !== 3) return;
    if (this.account === 'institution' && this.institutions.length && !this.selectedInstitutionId) {
      this.error = this.copy.chooseInstitutionError;
      return;
    }
    this.loading = true;
    this.error = '';
    this.http.post(`${environment.apiUrl}/auth/${this.product}/register/join`, {
      ...this.form.getRawValue(), account: this.account, legalAcceptances: this.legalAcceptances,
      ...(this.account === 'institution' && this.selectedInstitutionId ? { institutionId: this.selectedInstitutionId } : {})
    }).pipe(finalize(() => this.changeDetector.markForCheck())).subscribe({
      next: (response) => {
        // Paket A: an unverified address now joins too and gets a verification e-mail first.
        this.verificationEmailSent = readVerificationEmailOutcome(response) === 'sent';
        this.joinedMessage = joinedMessage(this.verificationEmailSent, this.voice);
        this.joined = true; this.loading = false;
      },
      error: (err) => {
        this.loading = false;
        if (this.account === 'institution' && err.error?.code === 'Auth.InstitutionSelectionRequired'
            && Array.isArray(err.error?.institutions)) {
          this.institutions = err.error.institutions.filter((item: any) =>
            typeof item?.id === 'string' && typeof item?.name === 'string' && typeof item?.role === 'string');
          this.selectedInstitutionId = '';
          this.error = this.institutions.length ? this.copy.chooseInstitutionError : this.copy.institutionsFailed;
          return;
        }
        if (err.error?.code === 'Auth.InvalidInstitutionSelection') this.clearInstitutions();
        // Paket F L8: with "sen" on the Coaching site the server's "siz" texts are rewritten (eduivme.com keeps them).
        this.error = getApiErrorMessage(err, this.copy.fallbackError,
          { voice: this.voice === 'sen' && this.hostVoice === 'sen' ? 'sen' : 'siz' });
      }
    });
  }
}

function joinedMessage(verificationEmailSent: boolean, voice: 'sen' | 'siz'): string {
  if (verificationEmailSent) {
    return voice === 'sen'
      ? `Katılım tamamlandı. E-posta adresine doğrulama bağlantısı gönderdik; bağlantıya tıkladıktan sonra mevcut şifrenle giriş yapabilirsin. ${VERIFICATION_DELAY_NOTE.sen}`
      : `Katılım tamamlandı. E-posta adresinize doğrulama bağlantısı gönderdik; bağlantıya tıkladıktan sonra mevcut şifrenizle giriş yapabilirsiniz. ${VERIFICATION_DELAY_NOTE.siz}`;
  }
  return voice === 'sen'
    ? 'Katılım tamamlandı. E-posta adresin zaten doğrulanmış; mevcut şifrenle hemen giriş yapabilirsin.'
    : 'Katılım tamamlandı. E-posta adresiniz zaten doğrulanmış; mevcut şifrenizle hemen giriş yapabilirsiniz.';
}

interface JoinCopy {
  heading: string; intro: string; mfaHint: string; fallbackError: string; login: string; loginAfterVerification: string;
  chooseInstitution: string; institutionHint: string; chooseInstitutionError: string; institutionsFailed: string;
}

const JOIN_COPY: Record<'sen' | 'siz', JoinCopy> = {
  sen: {
    heading: 'Mevcut hesabınla katıl',
    intro: 'Aynı e-posta ve mevcut şifreni kullan. Hesabın ve kurum bağlantın korunur. Bu işlem abonelik satın almaz; servis yetkileri ve abonelikleri ayrı kalır.',
    mfaHint: 'Hesabında MFA açıksa doğrulama uygulamandaki yeni kodu gir.',
    fallbackError: 'Katılım tamamlanamadı. Bilgilerini kontrol edip tekrar dene.',
    login: 'Giriş yap',
    loginAfterVerification: 'E-postanı doğruladıktan sonra giriş yap',
    chooseInstitution: 'Kurum seç',
    institutionHint: 'Yalnız seçilen kurum bu servise bağlanır. Diğer bağlantıların korunur.',
    chooseInstitutionError: 'Katılacağın kurumu listeden seç.',
    institutionsFailed: 'Kurum listesi yüklenemedi. Yeniden dene.'
  },
  siz: {
    heading: 'Mevcut hesabınızla katılın',
    intro: 'Aynı e-posta ve mevcut şifrenizi kullanın. Hesabınız ve kurum bağlantınız korunur. Bu işlem abonelik satın almaz; servis yetkileri ve abonelikleri ayrı kalır.',
    mfaHint: 'Hesabınızda MFA açıksa doğrulama uygulamanızdaki yeni kodu girin.',
    fallbackError: 'Katılım tamamlanamadı. Bilgilerinizi kontrol edip tekrar deneyin.',
    login: 'Panele giriş yap',
    loginAfterVerification: 'E-postanızı doğruladıktan sonra panele giriş yapın',
    chooseInstitution: 'Kurum seçin',
    institutionHint: 'Yalnız seçilen kurum bu servise bağlanır. Diğer bağlantılarınız korunur.',
    chooseInstitutionError: 'Katılacağınız kurumu listeden seçin.',
    institutionsFailed: 'Kurum listesi yüklenemedi. Tekrar deneyin.'
  }
};
