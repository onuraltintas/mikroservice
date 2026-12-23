import { Component, ElementRef, OnDestroy, afterNextRender, effect, input, output, signal, untracked, viewChild, ChangeDetectionStrategy } from '@angular/core';

type MathField = HTMLElement & { value: string; mathVirtualKeyboardPolicy?: string };

/**
 * ADR-002 F1: a formula typed like on paper (MathLive), giving LaTeX. MathLive is loaded only when a formula field first
 * appears; its fonts are copied to /vendor/mathlive at build time. Where it cannot load, the field is a plain LaTeX box.
 */
@Component({
  selector: 'app-math-input', standalone: true,
  template: `<div class="mi"><span class="caption">{{ label() }}</span>
    <div #host class="host" [attr.aria-label]="label()"></div>
    <label class="src">LaTeX<input [value]="value()" (input)="typed($any($event.target).value)" spellcheck="false"></label></div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.mi{display:grid;gap:.25rem}.caption{font-weight:600}.host{min-height:44px;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.2rem .4rem}
    .host math-field{width:100%;font-size:1.2rem;border:0;outline:none}.src{display:flex;gap:.4rem;align-items:center;font-size:.85rem;color:var(--ui-text-muted)}
    .src input{flex:1;font-family:ui-monospace,monospace;font-size:.85rem;border:1px solid var(--ui-brand-soft);border-radius:.3rem;padding:.25rem .4rem}`]
})
export class MathInputComponent implements OnDestroy {
  readonly value = input('');
  readonly label = input('Formül');
  readonly changed = output<string>();
  private readonly host = viewChild.required<ElementRef<HTMLElement>>('host');
  private field?: MathField;
  private readonly ready = signal(false);

  constructor() {
    afterNextRender(async () => {
      try {
        const lib = await import('mathlive');
        lib.MathfieldElement.fontsDirectory = new URL('vendor/mathlive/fonts', document.baseURI).href;
        lib.MathfieldElement.soundsDirectory = null;
        const field = new lib.MathfieldElement() as unknown as MathField;
        field.value = this.value();
        field.addEventListener('input', () => this.changed.emit(field.value));
        this.host().nativeElement.appendChild(field);
        this.field = field; this.ready.set(true);
      } catch { /* the LaTeX box below still works */ }
    });
    effect(() => {
      const value = this.value();
      untracked(() => { if (this.ready() && this.field && this.field.value !== value) this.field.value = value; });
    });
  }

  typed(latex: string) { this.changed.emit(latex); }
  ngOnDestroy() { this.field?.remove(); }
}
