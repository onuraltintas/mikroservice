import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { FORM_SITE_NAMES, FormSite, SiteFormsApi, linkToken, siteProblemText } from './site-forms';

/**
 * The page a newsletter e-mail's link opens (confirm or leave), the same on every site (28.11.2026). The reader presses
 * the button here, so a mail scanner that opens links does not subscribe or unsubscribe anyone.
 */
@Component({
  selector: 'app-site-newsletter-result',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  template: `
    <div class="nr">
      <h1 class="nr__title">{{ leaving() ? 'Bültenden ayrılın' : 'Aboneliğinizi onaylayın' }}</h1>
      @if (done()) {
        <p class="nr__done" role="status">{{ leaving() ? 'Bültenden ayrıldınız; size bülten gönderilmeyecek.' : 'Aboneliğiniz onaylandı. Yeni yazılar ve duyurular e-postanıza gelecek.' }}</p>
        <p><a class="ds-link" [routerLink]="homeLink()">Ana sayfaya dönün</a></p>
      } @else if (!token()) {
        <p class="ds-alert ds-alert--warning" role="alert">Bağlantı eksik ya da bozuk. E-postadaki bağlantıyı yeniden açın.</p>
      } @else {
        <p class="nr__lead">{{ brand() }} {{ leaving() ? 'bülteninden ayrılmak' : 'bültenine abone olmak' }} için aşağıdaki düğmeye tıklayın.</p>
        @if (error()) { <p class="ds-alert ds-alert--warning" role="alert">{{ error() }}</p> }
        <button type="button" class="ds-btn ds-btn--primary ds-btn--large" (click)="run()" [disabled]="busy()">
          {{ busy() ? 'Bekleyin' : leaving() ? 'Bültenden ayrıl' : 'Aboneliği onayla' }}</button>
      }
    </div>
  `,
  styles: `
    :host { display: block; }
    .nr { display: flex; flex-direction: column; align-items: flex-start; gap: 14px; }
    .nr__title { margin: 0; color: var(--ds-text); font-size: clamp(28px, 4vw, 36px); line-height: 1.15; }
    .nr__lead { margin: 0; color: var(--ds-muted); font-size: 17px; line-height: 1.6; }
    .nr__done { margin: 0; padding: 14px 16px; border-radius: 12px; background: var(--ds-soft); color: var(--ds-text); }
  `
})
export class SiteNewsletterResultComponent {
  private readonly api = inject(SiteFormsApi);
  private readonly query = toSignal(inject(ActivatedRoute).queryParamMap);
  readonly site = input.required<FormSite>();
  readonly mode = input<'confirm' | 'leave'>('confirm');
  readonly homeLink = input('/');
  readonly token = computed(() => { const query = this.query(); return query ? linkToken(query) : null; });
  readonly busy = signal(false);
  readonly done = signal(false);
  readonly error = signal('');

  leaving(): boolean { return this.mode() === 'leave'; }
  brand(): string { return FORM_SITE_NAMES[this.site()]; }

  async run(): Promise<void> {
    const token = this.token();
    if (!token) return;
    this.busy.set(true);
    this.error.set('');
    try {
      await (this.leaving() ? this.api.unsubscribe(this.site(), token) : this.api.confirm(this.site(), token));
      this.done.set(true);
    } catch (error) {
      this.error.set(siteProblemText(error, 'İşlem yapılamadı. Biraz sonra yeniden deneyin.'));
    } finally {
      this.busy.set(false);
    }
  }
}
