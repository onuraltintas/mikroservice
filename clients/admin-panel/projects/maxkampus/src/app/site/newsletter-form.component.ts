import { Component, input, ChangeDetectionStrategy } from '@angular/core';
import { SiteNewsletterFormComponent } from '../../../../../src/app/shared/site-forms/site-newsletter-form.component';

/** Newsletter sign-up on maxkampus.com: the shared form of the four sites (28.11.2026), with this site's legal pages. */
@Component({
  selector: 'mk-newsletter-form',
  standalone: true,
  imports: [SiteNewsletterFormComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `<app-site-newsletter-form site="maxkampus" legalBase="/yasal/" [source]="source()" [headingId]="headingId()" [inputId]="inputId()" />`
})
export class NewsletterFormComponent {
  readonly source = input('site');
  readonly headingId = input<string | null>(null);
  readonly inputId = input('newsletter-email');
}
