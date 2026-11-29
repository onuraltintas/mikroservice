import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { map } from 'rxjs/operators';
import { environment } from '../../../environments/environment';
import { LanguageService } from './language.service';

// Models
export interface LandingContentVm {
    blocks: { [key: string]: string };
}

export interface PageDto {
    id: string;
    title: string;
    slug: string;
    content: string;
    isPublished: boolean;
    seoSettings: SeoSettings;
    createdAt: string;
    updatedAt: string | null;
}

export interface BlogPostDto {
    id: string;
    title: string;
    slug: string;
    summary: string;
    content: string;
    author?: string;
    publishedAt?: string;
    tags: string[];
    coverImageUrl?: string;
    seoSettings: SeoSettings;
    viewCount: number;
    isPublished: boolean;
}

export interface BlogListVm {
    posts: BlogPostDto[];
    totalCount: number;
    pageNumber: number;
    pageSize: number;
    totalPages: number;
}

export interface SeoSettings {
    metaTitle?: string | null;
    metaDescription?: string | null;
    metaKeywords?: string | null;
    canonicalUrl?: string | null;
    ogTitle?: string | null;
    ogDescription?: string | null;
    ogImage?: string | null;
    noIndex: boolean;
}

export interface NavigationItemDto {
    id: string;
    menu: string;
    label: string;
    url: string;
    fragment?: string | null;
    icon?: string | null;
    sortOrder: number;
    isVisible: boolean;
    openInNewTab: boolean;
    createdAt?: string;
    updatedAt?: string | null;
}

/** The shared contact form of the four sites (site-service, 28.11.2026). */
export interface ContactMessageRequest {
    name: string;
    email: string;
    phone: string | null;
    message: string;
    consent: boolean;
    captchaToken: string | null;
    website: string;
}

export interface GoogleRecaptchaConfiguration {
    enabled: boolean;
    siteKey?: string | null;
}

export interface NewsletterSubscribeRequest {
    email: string;
    consentGiven: boolean;
    privacyPolicyVersion: number;
    newsletterConsentVersion: number;
    honeypot?: string;
    recaptchaToken?: string;
}

/** What the contact page shows (site-service, 29.11.2026); an empty field stays off the page. */
export interface SiteContactDetails {
    email: string | null;
    phone: string | null;
    address: string | null;
    workingHours: string | null;
    mapUrl: string | null;
}

@Injectable({
    providedIn: 'root'
})
export class PublicCmsService {
    private apiUrl = environment.speedReadingApiUrl + '/cms';
    private languageService = inject(LanguageService);

    constructor(private http: HttpClient) { }

    // Landing Page & Content Blocks
    getLandingContent(group: string = 'HomePage', language?: string): Observable<LandingContentVm> {
        const lang = language ?? this.languageService.currentLanguage();
        return this.http.get<any>(`${this.apiUrl}/landing`, { params: { group, language: lang } }).pipe(
            map(response => {
                const items = Array.isArray(response) ? response : (response?.data ?? []);
                return {
                blocks: Object.fromEntries(
                    items.map((item: any) => [item.key ?? item.blockKey, item.value ?? item.blockValue])
                ) as { [key: string]: string }
                };
            })
        );
    }

    getNavigation(menu: string = 'Main'): Observable<NavigationItemDto[]> {
        return this.http.get<any>(`${this.apiUrl}/navigation`, { params: { menu } }).pipe(
            map(response => Array.isArray(response) ? response : (response?.data ?? []))
        );
    }

    // Pages
    getPage(slug: string): Observable<PageDto> {
        return this.http.get<any>(`${this.apiUrl}/pages/${slug}`).pipe(
            map(response => response?.data ?? response)
        );
    }

    // Blog
    getBlogPosts(page: number = 1, tag?: string): Observable<BlogListVm> {
        let params = new HttpParams().set('pageNumber', page.toString()).set('pageSize', '10');
        if (tag) {
            params = params.set('tag', tag);
        }
        return this.http.get<any>(`${this.apiUrl}/blog`, { params }).pipe(
            map(response => {
                const result = response?.data ?? response;
                return {
                    posts: result?.items ?? [],
                    totalCount: result?.totalCount ?? 0,
                    pageNumber: result?.pageNumber ?? page,
                    pageSize: result?.pageSize ?? 10,
                    totalPages: result?.totalPages ?? 0
                };
            })
        );
    }

    getBlogPost(slug: string): Observable<BlogPostDto> {
        return this.http.get<any>(`${this.apiUrl}/blog/${slug}`).pipe(
            map(response => response?.data ?? response)
        );
    }

    // Contact
    getGoogleRecaptchaConfiguration(): Observable<GoogleRecaptchaConfiguration> {
        return this.http.get<any>(`${this.apiUrl}/recaptcha`).pipe(
            map(response => response?.data ?? { enabled: false })
        );
    }

    /**
     * 28.11.2026: the contact form and the newsletter are the shared ones of the four sites (site-service). The newsletter
     * keeps its addresses: confirmation and leaving links already sent keep working.
     */
    private readonly siteForms = `${environment.apiUrl}/site/sites/masterhizliokuma`;

    /** 29.11.2026: the e-mail, phone, address, working hours and map link edited in the admin panel (İletişim ve bülten). */
    getContactDetails(): Observable<SiteContactDetails> {
        return this.http.get<SiteContactDetails>(`${this.siteForms}/contact-details`);
    }

    submitContact(data: ContactMessageRequest): Observable<string> {
        return this.http.post<void>(`${this.siteForms}/contact`, { ...data, organization: null }).pipe(map(() => ''));
    }

    // Newsletter
    subscribeNewsletter(data: NewsletterSubscribeRequest): Observable<string> {
        return this.http.post<void>(`${this.siteForms}/newsletter`, {
            email: data.email, consent: data.consentGiven, captchaToken: data.recaptchaToken ?? null, source: 'site',
            privacyVersion: data.privacyPolicyVersion, consentVersion: data.newsletterConsentVersion, website: data.honeypot ?? ''
        }).pipe(map(() => ''));
    }

    confirmNewsletterSubscription(token: string): Observable<string> {
        return this.http.post<void>(`${this.siteForms}/newsletter/confirm`, { token }).pipe(map(() => ''));
    }

    unsubscribeNewsletter(token: string): Observable<string> {
        return this.http.post<void>(`${this.siteForms}/newsletter/unsubscribe`, { token }).pipe(map(() => ''));
    }
}
