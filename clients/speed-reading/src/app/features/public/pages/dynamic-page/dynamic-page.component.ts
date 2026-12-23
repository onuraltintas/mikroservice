import { Component, OnInit, inject, ChangeDetectionStrategy } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterModule, ActivatedRoute, Router } from '@angular/router';
import { PublicCmsService, PageDto } from '../../../../core/services/public-cms.service';
import { SeoService } from '../../../../core/services/seo.service';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { SafeHtmlPipe } from '../../../../shared/pipes/safe-html.pipe';
import { canonicalPageUrl } from '../../../../core/utils/public-site-url';

@Component({
    selector: 'app-dynamic-page',
    host: { 'data-brand': 'ho' },
    standalone: true,
    imports: [
        CommonModule,
        RouterModule,
        MatButtonModule,
        MatIconModule,
        MatProgressSpinnerModule,
        SafeHtmlPipe
    ],
    templateUrl: './dynamic-page.component.html',
    changeDetection: ChangeDetectionStrategy.Eager,
    styleUrls: ['./dynamic-page.component.scss']
})
export class DynamicPageComponent implements OnInit {
    private cmsService = inject(PublicCmsService);
    private route = inject(ActivatedRoute);
    private router = inject(Router);
    private seo = inject(SeoService);

    page: PageDto | null = null;
    loading = true;



    ngOnInit(): void {
        this.route.params.subscribe(params => {
            const slug = params['slug'];
            if (slug) {
                this.loadPage(slug);
            }
        });
    }

    loadPage(slug: string): void {
        this.loading = true;
        this.cmsService.getPage(slug).subscribe({
            next: (page) => {
                if (!page.isPublished) {
                    this.router.navigate(['/error/404']);
                    return;
                }
                this.page = page;
                this.updateMetaTags(page);
                this.loading = false;
            },
            error: (error) => {
                console.error('Error loading page:', error);
                this.router.navigate(['/error/404']);
                this.loading = false;
            }
        });
    }

    updateMetaTags(page: PageDto): void {
        const fallbackUrl = canonicalPageUrl(`/${page.slug}`);
        const settings = page.seoSettings ?? { noIndex: false };
        const canonicalUrl = settings.canonicalUrl?.trim() || fallbackUrl;
        const image = settings.ogImage?.trim() || undefined;

        this.seo.updateTags({
            title: settings.metaTitle || page.title,
            description: settings.metaDescription || '',
            keywords: settings.metaKeywords || undefined,
            url: canonicalUrl,
            canonicalUrl,
            ogTitle: settings.ogTitle || undefined,
            ogDescription: settings.ogDescription || undefined,
            image,
            type: 'website'
        });

        this.seo.setCanonicalUrl(canonicalUrl);
        this.seo.setNoIndex(settings.noIndex || false);

        this.seo.generateStructuredData('WebPage', {
            title: page.title,
            description: settings.metaDescription || '',
            url: canonicalUrl
        });
    }
}
