import { Component, ElementRef, OnDestroy, computed, effect, inject, input, output, viewChild, ChangeDetectionStrategy } from '@angular/core';
import { LucideDynamicIcon } from '@lucide/angular';
import { ToastService } from '../core/toast.service';

/** A native <dialog>: focus is kept inside, Esc closes, a sheet on phones. */
@Component({
  selector: 'app-modal',
  imports: [LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <dialog #dlg class="modal" (close)="toasts.dialogClosed(uid); closed.emit()" (cancel)="closed.emit()" [attr.aria-labelledby]="'m-' + uid">
      <div class="modal-body">
        @if (showsToasts()) {
          <!-- 07.12.2026: toasts inside the open dialog, where they can be read and closed. -->
          <div class="modal-toasts sticky top-0 z-10 flex flex-col gap-2 px-4 pt-4" aria-live="polite">
            @for (t of toasts.items(); track t.id) {
              <div class="card flex items-start gap-3 p-3 text-sm shadow-md" role="status"
                   [style.border-left]="'4px solid var(--c-' + (t.tone === 'error' ? 'danger' : t.tone) + ')'">
                <svg class="size-5 shrink-0" [lucideIcon]="icon(t.tone)" [style.color]="'var(--c-' + (t.tone === 'error' ? 'danger' : t.tone) + ')'"></svg>
                <span class="flex-1 font-medium">{{ t.text }}</span>
                <button type="button" class="btn btn-ghost btn-icon btn-sm -my-1" (click)="toasts.dismiss(t.id)" aria-label="Mesajı kapat"><svg lucideIcon="x"></svg></button>
              </div>
            }
          </div>
        }
        <header class="flex items-start gap-3 px-5 pt-5 pb-3">
          <div class="flex-1 min-w-0">
            <h2 [id]="'m-' + uid">{{ title() }}</h2>
            @if (subtitle()) { <p class="muted text-sm mt-1">{{ subtitle() }}</p> }
          </div>
          <button type="button" class="btn btn-ghost btn-icon btn-sm" (click)="closed.emit()" aria-label="Kapat"><svg lucideIcon="x"></svg></button>
        </header>
        <div class="px-5 pb-5"><ng-content /></div>
        <ng-content select="[footer]" />
      </div>
    </dialog>
  `
})
export class ModalComponent implements OnDestroy {
  private static seq = 0;
  readonly uid = ++ModalComponent.seq;
  readonly open = input(false);
  readonly title = input('');
  readonly subtitle = input<string | null>(null);
  readonly closed = output<void>();
  private readonly dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  readonly toasts = inject(ToastService);
  /** Only the newest open dialog shows the toasts. */
  readonly showsToasts = computed(() => this.toasts.items().length > 0 && this.toasts.dialogs().at(-1) === this.uid);

  constructor() {
    effect(() => {
      const d = this.dlg().nativeElement;
      if (this.open() && !d.open) { d.showModal(); this.toasts.dialogOpened(this.uid); }
      else if (!this.open() && d.open) { d.close(); this.toasts.dialogClosed(this.uid); }
    });
  }

  ngOnDestroy(): void { this.toasts.dialogClosed(this.uid); }

  icon(tone: string): string {
    return tone === 'success' ? 'circle-check' : tone === 'error' ? 'circle-x' : tone === 'warning' ? 'triangle-exclamation-point' : 'info';
  }
}
