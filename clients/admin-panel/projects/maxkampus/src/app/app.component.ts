import { Component, OnInit, inject, ChangeDetectionStrategy } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { MaxkampusSession } from './core/session.service';
import { DarkModeService } from '../../../../src/app/core/services/dark-mode.service';
import { SiteAnalyticsService } from '../../../../src/app/core/services/site-analytics.service';
import { CookieConsentComponent } from '../../../../src/app/shared/components/cookie-consent.component';

@Component({
  selector: 'mk-root',
  standalone: true,
  imports: [RouterOutlet, CookieConsentComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `<router-outlet /><app-cookie-consent />`
})
export class AppComponent implements OnInit {
  private readonly session = inject(MaxkampusSession);
  /** Starts the theme: the device setting, or the visitor's own choice from the Görünüm menu. */
  private readonly theme = inject(DarkModeService);
  /** GA4 on maxkampus.com after consent (18.12.2026); started here so page views are counted from the first page. */
  private readonly analytics = inject(SiteAnalyticsService);
  /** A returning visitor's session comes back from the refresh cookie (silently; nothing is shown if there is none). */
  ngOnInit(): void { void this.session.refresh().catch(() => false); }
}
