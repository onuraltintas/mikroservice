import { Component, OnInit, signal, inject, PLATFORM_ID, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CommonModule, isPlatformBrowser } from '@angular/common';
import { ConfigurationService } from '../../../core/services/settings/configuration.service';
import { catchError, of } from 'rxjs';
import { injectSiteBrand } from '../../../core/brand/site-brand';
import { AuthShellComponent } from '../auth-shell/auth-shell.component';

@Component({
    selector: 'app-register',
    standalone: true,
    imports: [CommonModule, RouterLink, AuthShellComponent],
    templateUrl: './register.component.html',
    changeDetection: ChangeDetectionStrategy.Eager,
    styleUrl: './register.component.scss'
})
export class RegisterComponent implements OnInit {
  protected readonly brand = injectSiteBrand();
    private configService = inject(ConfigurationService);
    private platformId = inject(PLATFORM_ID);

    isRegistrationAllowed = signal(true); // Default assumed true until checked
    isLoading = signal(true);

    ngOnInit() {
        if (!isPlatformBrowser(this.platformId)) {
            this.isLoading.set(false);
            return;
        }

        this.configService.getPublicConfigurationValue('auth.allowregistration')
            .pipe(catchError(() => of('true'))) // Fallback to true if config fails to minimize disruption
            .subscribe(val => {
                const cleanVal = val?.replace(/"/g, '').trim().toLowerCase();
                this.isRegistrationAllowed.set(cleanVal === 'true');
                this.isLoading.set(false);
            });
    }
}
