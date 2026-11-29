import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { FormSite, SiteContactDetails, SiteFormsApi, safeMapUrl, telHref } from './site-forms';

/**
 * The contact details a site's contact page shows (29.11.2026), edited in the admin panel (İletişim ve bülten › İletişim
 * bilgileri): shared for all sites, or a site's own. Nothing is drawn until there is at least one detail.
 */
@Component({
  selector: 'app-site-contact-details',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (hasAny()) {
      <section class="contact-details" [attr.aria-labelledby]="headingId()" data-testid="site-contact-details">
        <h2 [id]="headingId()">{{ heading() }}</h2>
        <dl>
          @if (details()?.email; as email) {
            <div class="contact-details__row">
              <dt><svg viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="5" width="18" height="14" rx="2"/><path d="m3 7 9 6 9-6"/></svg>E-posta</dt>
              <dd><a [href]="'mailto:' + email">{{ email }}</a></dd>
            </div>
          }
          @if (details()?.phone; as phone) {
            <div class="contact-details__row">
              <dt><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M5 4h4l2 5-2.5 1.5a11 11 0 0 0 5 5L15 13l5 2v4a2 2 0 0 1-2 2A16 16 0 0 1 3 6a2 2 0 0 1 2-2"/></svg>Telefon</dt>
              <dd><a [href]="tel(phone)">{{ phone }}</a></dd>
            </div>
          }
          @if (details()?.address; as address) {
            <div class="contact-details__row">
              <dt><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 21s-7-6.2-7-11a7 7 0 0 1 14 0c0 4.8-7 11-7 11z"/><circle cx="12" cy="10" r="2.5"/></svg>Adres</dt>
              <dd>
                <span class="contact-details__lines">{{ address }}</span>
                @if (map(); as url) {
                  <a class="contact-details__map" [href]="url" target="_blank" rel="noopener noreferrer">Haritada aç<span class="contact-details__sr"> (yeni sekmede açılır)</span></a>
                }
              </dd>
            </div>
          } @else if (map(); as url) {
            <div class="contact-details__row">
              <dt><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 21s-7-6.2-7-11a7 7 0 0 1 14 0c0 4.8-7 11-7 11z"/><circle cx="12" cy="10" r="2.5"/></svg>Konum</dt>
              <dd><a [href]="url" target="_blank" rel="noopener noreferrer">Haritada aç<span class="contact-details__sr"> (yeni sekmede açılır)</span></a></dd>
            </div>
          }
          @if (details()?.workingHours; as hours) {
            <div class="contact-details__row">
              <dt><svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 2"/></svg>Çalışma saatleri</dt>
              <dd class="contact-details__lines">{{ hours }}</dd>
            </div>
          }
        </dl>
      </section>
    }
  `,
  styleUrl: './site-contact-details.component.scss'
})
export class SiteContactDetailsComponent implements OnInit {
  private readonly api = inject(SiteFormsApi);
  readonly site = input.required<FormSite>();
  readonly heading = input('Bize ulaşın');
  readonly headingId = input('contact-details-title');
  readonly details = signal<SiteContactDetails | null>(null);
  readonly map = computed(() => safeMapUrl(this.details()?.mapUrl ?? null));
  readonly hasAny = computed(() => {
    const value = this.details();
    return !!value && !!(value.email || value.phone || value.address || value.workingHours || this.map());
  });

  async ngOnInit(): Promise<void> {
    // No details (or the service cannot be reached) leaves the page as it is: the form still works.
    this.details.set(await this.api.contactDetails(this.site()).catch(() => null));
  }

  tel(phone: string): string { return telHref(phone); }
}
