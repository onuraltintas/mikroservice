import { Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { ToastService, ToastTone } from './core/toast.service';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [RouterOutlet],
  template: `
    <router-outlet></router-outlet>

    <div class="fixed bottom-4 right-4 z-50 flex flex-col gap-2.5 max-w-sm w-[calc(100vw-2rem)]" aria-live="polite">
      @for (toast of toasts.items(); track toast.id) {
        <div
          class="sm-card p-3.5 text-sm flex items-center justify-between gap-3"
          [style.border-inline-start]="'4px solid ' + toneColor(toast.tone)"
          role="status">
          <span class="font-medium">{{ toast.text }}</span>
          <button
            type="button"
            (click)="toasts.dismiss(toast.id)"
            class="font-bold text-sm shrink-0 cursor-pointer"
            style="color: var(--ui-brand); background: transparent; border: 0;">
            Tamam
          </button>
        </div>
      }
    </div>
  `
})
export class AppComponent {
  readonly toasts = inject(ToastService);

  toneColor(tone: ToastTone): string {
    switch (tone) {
      case 'success': return 'var(--ui-success)';
      case 'warning': return 'var(--ui-warning)';
      case 'error': return 'var(--ui-danger)';
      default: return 'var(--ui-brand)';
    }
  }
}
