import { Component, OnInit, inject, output, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LEARNING_LEGAL_SLUGS, LegalAcceptance, LegalPage, SignUpApi } from '../signup-api';

/** "KVKK Aydınlatma Metni'ni okudum." rather than "… Metni metnini okudum." (11.12.2026). */
export function consentText(title: string, accept: boolean): string {
  const verb = accept ? 'kabul ediyorum.' : 'okudum.';
  return /metni$/i.test(title.trim()) ? `'ni ${verb}` : ` metnini ${verb}`;
}

/** The three texts a maxöğren sign-up accepts, each at its current published version. */
@Component({
  selector: 'mo-legal-consent', standalone: true, imports: [RouterLink],
  template: `<fieldset class="ds-fieldset mo-legal">
    <legend>Onaylar</legend>
    @if (loading()) { <p class="ds-field__hint" role="status">Metinler yükleniyor</p> }
    @else if (error()) { <p class="ds-alert ds-alert--warning" role="alert">{{ error() }}</p> }
    @else {
      @for (page of pages(); track page.slug) {
        <label class="ds-check mo-legal__item"><input type="checkbox" [checked]="selected.has(page.slug)" (change)="toggle(page, $any($event.target).checked)">
          <span><a [routerLink]="['/yasal', page.slug]" target="_blank" rel="noopener">{{ page.title }}</a>{{ text(page) }}</span></label>
      }
      <p class="ds-field__hint">Metinler yeni sekmede açılır.</p>
    }
  </fieldset>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `.mo-legal { padding-bottom: 12px; display: flex; flex-direction: column; gap: 4px; }
    .mo-legal__item { align-items: flex-start; font-size: 15px; line-height: 1.5; } .mo-legal__item input { flex: none; margin-top: 2px; }`
})
export class LegalConsentComponent implements OnInit {
  private readonly api = inject(SignUpApi);
  readonly accepted = output<LegalAcceptance[] | null>();
  readonly pages = signal<LegalPage[]>([]);
  readonly loading = signal(true);
  readonly error = signal('');
  readonly selected = new Set<string>();

  async ngOnInit(): Promise<void> {
    try { this.pages.set(await Promise.all(LEARNING_LEGAL_SLUGS.map(slug => this.api.legal(slug)))); }
    catch { this.error.set('Kayıt için gereken metinler şu an yüklenemedi, bu yüzden kayıt kapalı. Sayfayı yenile ya da biraz sonra yeniden dene.'); }
    finally { this.loading.set(false); this.emit(); }
  }

  text(page: LegalPage): string { return consentText(page.title, page.slug === 'learning-terms'); }

  toggle(page: LegalPage, on: boolean): void {
    if (on) this.selected.add(page.slug); else this.selected.delete(page.slug);
    this.emit();
  }

  private emit(): void {
    const pages = this.pages();
    this.accepted.emit(pages.length === LEARNING_LEGAL_SLUGS.length && pages.every(page => this.selected.has(page.slug))
      ? pages.map(page => ({ slug: page.slug, version: page.version })) : null);
  }
}
