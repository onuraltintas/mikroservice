import { Component, DOCUMENT, inject, ViewChild } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ReactiveFormsModule, FormBuilder, FormGroup, Validators, FormGroupDirective } from '@angular/forms';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatCardModule } from '@angular/material/card';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { BaseComponent } from '../../../core/components/base.component';
import { PublicCmsService } from '../../../core/services/public-cms.service';
import { AuthRecaptchaService } from '../../../core/services/auth-recaptcha.service';
import { RouterLink } from '@angular/router';
import { SeoService } from '../../../core/services/seo.service';
import { from } from 'rxjs';
import { finalize, switchMap } from 'rxjs/operators';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { isTrustedMapEmbedUrl } from '../../../core/security/trusted-resource-url';

import { NavbarComponent } from '../../../shared/components/navbar/navbar';
import { FooterComponent } from '../../../shared/components/footer/footer';

@Component({
    selector: 'app-contact',
    host: { 'data-brand': 'ho' },
    standalone: true,
    imports: [
        CommonModule,
        ReactiveFormsModule,
        MatFormFieldModule,
        MatInputModule,
        MatButtonModule,
        MatIconModule,
        MatCardModule,
        MatProgressSpinnerModule,
        NavbarComponent,
        FooterComponent,
        RouterLink
    ],
    templateUrl: './contact.component.html',
    styleUrl: './contact.component.scss'
})
export class ContactComponent extends BaseComponent {
    private cmsService = inject(PublicCmsService);
    private fb = inject(FormBuilder);
    private sanitizer = inject(DomSanitizer);
    private seoService = inject(SeoService);
    private document = inject(DOCUMENT);

    contactForm!: FormGroup;
    @ViewChild(FormGroupDirective) formDir!: FormGroupDirective;

    heroTitle = 'İletişim';
    heroSubtitle = 'Sorularınız mı var? Size yardımcı olmaktan mutluluk duyarız!';

    /** 28.11.2026: only what the CMS gives is shown (the made-up placeholder address and phone are gone). */
    contactInfo = { email: '', phone: '', address: '', workingHours: '' };

    mapUrl: SafeResourceUrl | null = null;
    sent = false;
    consentMissing = false;
    private recaptcha = inject(AuthRecaptchaService);

    constructor() {
        super();
        this.initForm();
        this.loadContent();
    }

    private initForm() {
        this.contactForm = this.fb.group({
            name: ['', [Validators.required, Validators.minLength(2)]],
            email: ['', [Validators.required, Validators.email]],
            phone: [''],
            message: ['', [Validators.required, Validators.minLength(10)]],
            consent: [false],
            website: ['']
        });
    }

    private loadContent() {
        this.cmsService.getLandingContent('ContactPage').subscribe({
            next: (content) => {
                if (content.blocks['contact_hero_title']) this.heroTitle = content.blocks['contact_hero_title'];
                if (content.blocks['contact_hero_subtitle']) this.heroSubtitle = content.blocks['contact_hero_subtitle'];

                this.seoService.updateTags({
                    title: content.blocks['contact_seo_title'] || `${this.heroTitle} | Master Hızlı Okuma`,
                    description: content.blocks['contact_seo_description'] || this.heroSubtitle,
                    keywords: content.blocks['contact_seo_keywords'] || undefined,
                    url: window.location.href,
                    type: 'website'
                });

                if (content.blocks['contact_email']) this.contactInfo.email = content.blocks['contact_email'];
                if (content.blocks['contact_phone']) this.contactInfo.phone = content.blocks['contact_phone'];
                if (content.blocks['contact_address']) this.contactInfo.address = content.blocks['contact_address'];
                if (content.blocks['contact_working_hours']) this.contactInfo.workingHours = content.blocks['contact_working_hours'];

                const mapUrl = content.blocks['contact_map_url'];
                if (isTrustedMapEmbedUrl(mapUrl)) {
                    this.mapUrl = this.sanitizer.bypassSecurityTrustResourceUrl(mapUrl);
                }
            },
            error: (err) => console.warn('Failed to load contact content', err)
        });
    }

    /** 28.11.2026: the shared contact form of the four sites (site-service); the robot test is Identity's. */
    onSubmit() {
        const value = this.contactForm.getRawValue() as { name: string; email: string; phone: string; message: string; consent: boolean; website: string };
        this.consentMissing = !value.consent;
        if (this.contactForm.invalid || !value.consent) {
            this.contactForm.markAllAsTouched();
            return;
        }
        this.loading.set(true);
        from(this.recaptcha.createToken('site_contact'))
            .pipe(
                switchMap(captchaToken => this.cmsService.submitContact({
                    name: value.name.trim(), email: value.email.trim(), phone: value.phone?.trim() || null,
                    message: value.message.trim(), consent: true, captchaToken, website: value.website ?? ''
                })),
                finalize(() => this.loading.set(false))
            )
            .subscribe({
                next: () => {
                    this.sent = true;
                    setTimeout(() => {
                        const box = this.document.getElementById('contact-sent');
                        box?.scrollIntoView({ behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth', block: 'center' });
                        box?.focus({ preventScroll: true });
                    });
                },
                error: (err) => this.handleError(err, 'Mesaj gönderilemedi. Biraz sonra yeniden deneyin.')
            });
    }
}
