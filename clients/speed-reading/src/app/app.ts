import { Component, signal, inject, OnInit, ChangeDetectionStrategy } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { SettingsService } from './core/services/settings.service';
import { SiteAnalyticsService } from './core/services/site-analytics.service';
import { CookieConsentComponent } from './shared/components/cookie-consent/cookie-consent.component';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, CookieConsentComponent],
  templateUrl: './app.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './app.scss'
})
export class App implements OnInit {
  protected readonly title = signal('speed-reading-frontend');
  private settingsService = inject(SettingsService);
  /** GA4 after consent (18.12.2026); started here so the first page is counted too. */
  private readonly analytics = inject(SiteAnalyticsService);

  ngOnInit(): void {
    // Settings service automatically loads and applies settings on initialization
    // No additional code needed here as the service constructor handles it
  }
}
