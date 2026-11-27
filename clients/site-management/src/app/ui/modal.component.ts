import { Component, ElementRef, effect, input, output, viewChild } from '@angular/core';
import { LucideDynamicIcon } from '@lucide/angular';

/** A native <dialog>: focus is kept inside, Esc closes, a sheet on phones. */
@Component({
  selector: 'app-modal',
  imports: [LucideDynamicIcon],
  template: `
    <dialog #dlg class="modal" (close)="closed.emit()" (cancel)="closed.emit()" [attr.aria-labelledby]="'m-' + uid">
      <div class="modal-body">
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
export class ModalComponent {
  private static seq = 0;
  readonly uid = ++ModalComponent.seq;
  readonly open = input(false);
  readonly title = input('');
  readonly subtitle = input<string | null>(null);
  readonly closed = output<void>();
  private readonly dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');

  constructor() {
    effect(() => {
      const d = this.dlg().nativeElement;
      if (this.open() && !d.open) d.showModal();
      else if (!this.open() && d.open) d.close();
    });
  }
}
