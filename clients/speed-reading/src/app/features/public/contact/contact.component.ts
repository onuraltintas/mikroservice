import { Component, DOCUMENT, inject, ViewChild, ChangeDetectionStrategy } from '@angular/core';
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
    changeDetection: ChangeDetectionStrategy.Eager,
    styleUrl: './contact.component.scss'
})
export class ContactComponent extends BaseComponent {
    private cmsService = inject(PublicCmsService);
    private fb = inject(FormBuilder);
    private seoService = inject(SeoService);
    private document = inject(DOCUMENT);

    contactForm!: FormGroup;
    @ViewChild(FormGroupDirective) formDir!: FormGroupDirective;

    heroTitle = 'İletişim';
    heroSubtitle = 'Sorularınız mı var? Size yardımcı olmaktan mutluluk duyarız!';

    /** 28.11.2026: only what the CMS gives is shown (the made-up placeholder address and phone are gone). */
    contactInfo = { email: '', phone: '', address: '', workingHours: '' };

    /** A map link (opens in a new tab); an embedded map would load Google before the visitor's cookie choice. */
    mapUrl: string | null = null;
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

            },
            error: (err) => console.warn('Failed to load contact content', err)
        });
        // 29.11.2026: the contact details are the four sites' shared ones (admin panel › İletişim ve bülten › İletişim bilgileri).
        this.cmsService.getContactDetails().subscribe({
            next: details => {
                this.contactInfo = {
                    email: details.email ?? '', phone: details.phone ?? '', address: details.address ?? '', workingHours: details.workingHours ?? ''
                };
                this.mapUrl = isHttps(details.mapUrl) ? details.mapUrl : null;
            },
            error: () => { /* no details: the form still works */ }
        });
    }

    /** 28.11.2026: the shared contact form of the four sites (site-service); the robot test is Identity's. */
    tel(phone: string): string { return telHref(phone); }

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

function isHttps(url: string | null): url is string {
    if (!url) return false;
    try { return new URL(url).protocol === 'https:'; } catch { return false; }
}

/** A tel: address from a written number: digits only, with a leading + kept. */
export function telHref(phone: string): string {
    const trimmed = phone.trim();
    return 'tel:' + (trimmed.startsWith('+') ? '+' : '') + trimmed.replace(/\D/g, '');
}
