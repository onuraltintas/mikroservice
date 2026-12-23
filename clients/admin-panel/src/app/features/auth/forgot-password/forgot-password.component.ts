import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterModule } from '@angular/router';
import { IdentityService } from '../../../core/services/identity.service';
import { getApiErrorMessage } from '../../../core/http/api-error-message';
import { injectAuthCopy } from '../auth-voice';
import { AuthShellComponent } from '../auth-shell/auth-shell.component';
import { injectSiteBrand } from '../../../core/brand/site-brand';

@Component({
    selector: 'app-forgot-password',
    standalone: true,
    imports: [
        CommonModule,
        FormsModule,
        RouterModule,
        AuthShellComponent
    ],
    templateUrl: './forgot-password.component.html',
    changeDetection: ChangeDetectionStrategy.Eager,
    styleUrl: './forgot-password.component.scss'
})
export class ForgotPasswordComponent {
  protected readonly brand = injectSiteBrand();
    private identityService = inject(IdentityService);
    /** Paket F #12: "sen" on the Coaching site, "siz" on the management panel (eduivme.com). */
    private readonly authCopy = injectAuthCopy();
    readonly copy = this.authCopy.copy;
    readonly voice = this.authCopy.voice;

    email = '';
    isLoading = signal(false);
    emailSent = signal(false);
    errorMessage = signal<string | null>(null);

    onSubmit(event: Event) {
        event.preventDefault();
        if (!this.email || this.isLoading()) return;

        this.isLoading.set(true);
        this.errorMessage.set(null);

        this.identityService.forgotPassword(this.email).subscribe({
            next: () => {
                this.emailSent.set(true);
                this.isLoading.set(false);
            },
            error: (err) => {
                this.isLoading.set(false);
                // Rate limits, network and server failures mean nothing was sent: say so.
                if (err?.status === 0 || err?.status === 429 || err?.status >= 500) {
                    this.errorMessage.set(getApiErrorMessage(err, this.copy.forgotFailed, { voice: this.authCopy.voice }));
                    return;
                }
                // Security best practice: don't reveal whether the e-mail exists.
                this.emailSent.set(true);
            }
        });
    }
}
