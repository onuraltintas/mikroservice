import { Component, OnInit, inject, ChangeDetectionStrategy } from '@angular/core';
import { FooterComponent } from '../../../shared/components/footer/footer';
import { NavbarComponent } from '../../../shared/components/navbar/navbar';
import { SeoService } from '../../../core/services/seo.service';
import { PricingSectionComponent } from '../home/sections/pricing-section/pricing-section';
import { canonicalPageUrl } from '../../../core/utils/public-site-url';

@Component({
  selector: 'app-pricing-page',
  host: { 'data-brand': 'ho' },
  standalone: true,
  imports: [NavbarComponent, PricingSectionComponent, FooterComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <app-navbar [forceOpaque]="true"></app-navbar>
    <main class="pricing-page-content">
      <h1 class="sr-only">Master Hızlı Okuma fiyatları</h1>
      <app-pricing-section></app-pricing-section>
    </main>
    <app-footer></app-footer>
  `
})
export class PricingPageComponent implements OnInit {
  private readonly seoService = inject(SeoService);

  ngOnInit(): void {
    this.seoService.updateTags({
      title: 'Fiyatlandırma | Master Hızlı Okuma',
      description: 'Master Hızlı Okuma abonelik planları: okuma hızı ve anlama hedeflerinize uygun planı seçin, ücretleri karşılaştırın.',
      url: canonicalPageUrl('/fiyatlandirma'),
      type: 'website'
    });
  }
}
