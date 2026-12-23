import { Component, DestroyRef, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ContentStudioService, StudioSettings } from './content-studio.service';

/**
 * 11.12.2026: the system admin's studio settings. "Dört göz" on: whoever wrote, last edited or sent a version cannot
 * approve it; off: the same person may review and approve (one-person team, tests). The approval is recorded either way.
 */
@Component({
  selector: 'app-studio-settings', standalone: true,
  template: `<details class="ss" data-testid="studio-settings">
    <summary>İnceleme kuralı: <strong>{{ settings()?.allowSelfApproval ? 'Aynı kişi onaylayabilir' : 'Dört göz' }}</strong></summary>
    @if (settings(); as s) {
      <div class="ss-body">
        <label class="ss-switch"><input type="checkbox" role="switch" [checked]="!s.allowSelfApproval" [attr.aria-checked]="!s.allowSelfApproval"
          [disabled]="busy() || s.forcedByServer" (change)="toggle($any($event.target).checked)"> Dört göz kuralı</label>
        <p class="ss-hint">{{ s.allowSelfApproval
          ? 'Kapalı: içeriği yazan ya da incelemeye gönderen kişi onu kendisi onaylayabilir. Tek kişilik ekip ve denemeler için.'
          : 'Açık: içeriği yazan, son düzenleyen ya da incelemeye gönderen kişi onu onaylayamaz; başka bir inceleyici onaylar.' }}
          Onayı kimin verdiği her durumda kaydedilir.</p>
        @if (s.forcedByServer) { <p class="ss-hint">Sunucu ayarı aynı kişinin onaylamasına izin veriyor; buradan kapatılamaz.</p> }
      </div>
    }
    @if (error()) { <p role="alert" class="ss-error">{{ error() }}</p> }
  </details>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`
    .ss { border: 1px solid var(--ds-line); border-radius: var(--ds-radius-card); padding: .6rem .9rem; background: var(--ds-surface); }
    .ss summary { cursor: pointer; min-height: 44px; display: flex; align-items: center; gap: .35rem; }
    .ss-body { display: grid; gap: .4rem; padding-top: .4rem; }
    .ss-switch { display: inline-flex; align-items: center; gap: .5rem; min-height: 44px; font-weight: 600; }
    .ss-switch input { inline-size: 1.15rem; block-size: 1.15rem; }
    .ss-hint { margin: 0; color: var(--ds-muted); }
    .ss-error { margin: .4rem 0 0; color: var(--ds-danger); }
  `]
})
export class StudioSettingsComponent implements OnInit {
  private readonly studio = inject(ContentStudioService);
  private readonly destroy = inject(DestroyRef);
  readonly settings = signal<StudioSettings | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');

  ngOnInit() {
    this.studio.settings().pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: x => this.settings.set(x), error: () => this.error.set('Ayarlar alınamadı.') });
  }

  /** The switch shows the four-eyes rule; on means self-approval off. */
  toggle(fourEyes: boolean) {
    this.busy.set(true); this.error.set('');
    this.studio.saveSettings({ allowSelfApproval: !fourEyes }).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: x => { this.settings.set(x); this.busy.set(false); },
      error: () => { this.error.set('Ayar kaydedilemedi. Yeniden deneyin.'); this.busy.set(false); const s = this.settings(); if (s) this.settings.set({ ...s }); }
    });
  }
}
