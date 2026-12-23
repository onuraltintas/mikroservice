import { Component, ElementRef, PLATFORM_ID, effect, inject, signal, viewChild, ChangeDetectionStrategy } from '@angular/core';
import { isPlatformBrowser } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterOutlet } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { SeoService } from './core/seo.service';
import { ToastService } from './core/toast.service';
import { ConfirmService } from './ui/confirm.service';
import { ModalComponent } from './ui/modal.component';
import { CookieConsentComponent, SiteAnalyticsService } from './core/analytics/site-analytics';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, LucideDynamicIcon, ModalComponent, FormsModule, CookieConsentComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <router-outlet />
    <app-cookie-consent />

    <!-- 07.12.2026: a popover, so toasts sit in the top layer above an open <dialog> (they were hidden under its backdrop).
         Phones: at the top, clear of the dialog sheet's buttons at the bottom. -->
    <div #toastLayer popover="manual" class="toast-layer fixed flex flex-col gap-2 w-[min(24rem,calc(100vw-1.5rem))] right-3 top-[calc(0.75rem+env(safe-area-inset-top))] md:top-auto md:bottom-5 md:right-5" aria-live="polite">
      @for (t of toasts.items(); track t.id) {
        <div class="card flex items-start gap-3 p-3.5 text-sm" role="status" style="animation: modal-in var(--d-base) var(--ease) both"
             [style.border-left]="'4px solid var(--c-' + (t.tone === 'error' ? 'danger' : t.tone) + ')'">
          <svg class="size-5 shrink-0" [lucideIcon]="icon(t.tone)" [style.color]="'var(--c-' + (t.tone === 'error' ? 'danger' : t.tone) + ')'"></svg>
          <span class="flex-1 font-medium">{{ t.text }}</span>
          <button class="btn btn-ghost btn-icon btn-sm -my-1" (click)="toasts.dismiss(t.id)" aria-label="Kapat"><svg lucideIcon="x"></svg></button>
        </div>
      }
    </div>

    @if (confirm.current(); as c) {
      <app-modal [open]="true" [title]="c.title" (closed)="confirm.close(false)">
        @if (c.text) { <p class="text-2">{{ c.text }}</p> }
        @if (c.reasonLabel) {
          <div class="field mt-4">
            <label for="confirm-reason">{{ c.reasonLabel }}</label>
            <textarea id="confirm-reason" class="textarea" rows="3" [(ngModel)]="reason" maxlength="300"></textarea>
          </div>
        }
        <div class="row justify-end mt-5">
          <button class="btn btn-secondary" (click)="confirm.close(false)">Vazgeç</button>
          <button class="btn" [class.btn-danger]="c.danger" [class.btn-primary]="!c.danger"
                  [disabled]="c.reasonLabel && !reason().trim()" (click)="done()">{{ c.confirmText ?? 'Onayla' }}</button>
        </div>
      </app-modal>
    }
  `
})
export class AppComponent {
  readonly toasts = inject(ToastService);
  readonly confirm = inject(ConfirmService);
  readonly reason = signal('');

  private readonly toastLayer = viewChild.required<ElementRef<HTMLElement>>('toastLayer');
  private readonly browser = isPlatformBrowser(inject(PLATFORM_ID));

  constructor() {
    inject(SeoService).start();
    // Each new toast re-opens the layer, which puts it above any dialog opened since (top-layer order is opening order).
    effect(() => {
      const count = this.toasts.items().length;
      const layer = this.toastLayer().nativeElement;
      if (!this.browser || typeof layer.showPopover !== 'function') return;
      if (layer.matches(':popover-open')) layer.hidePopover();
      // While a dialog is open it shows the toasts itself (see ModalComponent).
      if (count > 0 && this.toasts.dialogs().length === 0) layer.showPopover();
    });
  }

  icon(tone: string): string {
    return tone === 'success' ? 'circle-check' : tone === 'error' ? 'circle-x' : tone === 'warning' ? 'triangle-exclamation-point' : 'info';
  }

  done(): void {
    const r = this.reason().trim();
    this.reason.set('');
    this.confirm.close(true, r);
  }
}
