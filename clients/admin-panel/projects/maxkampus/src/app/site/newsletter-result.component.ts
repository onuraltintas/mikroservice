import { Component, OnInit, inject, input, ChangeDetectionStrategy } from '@angular/core';
import { SiteNewsletterResultComponent } from '../../../../../src/app/shared/site-forms/site-newsletter-result.component';
import { Seo } from '../core/seo';

/** /bulten/onay and /bulten/ayril: the links in newsletter e-mails, the shared page of the four sites (28.11.2026). */
@Component({
  selector: 'mk-newsletter-result',
  standalone: true,
  imports: [SiteNewsletterResultComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <section class="mk-section"><div class="mk-narrow">
      <app-site-newsletter-result site="maxkampus" [mode]="mode() === 'ayril' ? 'leave' : 'confirm'" />
    </div></section>
  `
})
export class NewsletterResultComponent implements OnInit {
  private readonly seo = inject(Seo);
  readonly mode = input<'onay' | 'ayril'>('onay');

  ngOnInit(): void {
    this.seo.set({ title: this.mode() === 'ayril' ? 'Bültenden ayrılın' : 'Bülten onayı', path: `/bulten/${this.mode()}`, noindex: true });
  }
}
