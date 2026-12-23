import { Component, ElementRef, afterNextRender, effect, input, output, signal, untracked, viewChild, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { KetcherEditorComponent } from './ketcher-editor';

/**
 * ADR-002 F1: a molecule answer, drawn in Ketcher or written as SMILES (e.g. CCO for ethanol), drawn as a structure so the author sees what they
 * typed. The drawing library is loaded only when the field first appears.
 */
@Component({
  selector: 'app-molecule-input', standalone: true, imports: [FormsModule, KetcherEditorComponent],
  template: `<div class="mol">
    <div class="row"><button type="button" (click)="drawing.set(!drawing())" [attr.aria-expanded]="drawing()">{{ drawing() ? 'Çizim düzenleyicisini kapat' : 'Çizerek yaz (Ketcher)' }}</button></div>
    @if (drawing()) { <app-ketcher-editor [smiles]="value()" (changed)="changed.emit($event)" /> }
    <label>SMILES<input [ngModel]="value()" (ngModelChange)="changed.emit($event)" maxlength="5000" spellcheck="false" placeholder="ör. CCO (etanol), c1ccccc1 (benzen)"></label>
    <svg #svg class="drawing" role="img" [attr.aria-label]="error() ? 'Yapı çizilemedi' : 'Molekül yapısı: ' + value()"></svg>
    @if (error()) { <p role="alert">{{ error() }}</p> }
  </div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.mol{display:grid;gap:.35rem}label{display:grid;gap:.2rem}input{font:inherit;font-family:ui-monospace,monospace;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.4rem;min-height:40px}
    .row button{font:inherit;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.35rem .6rem;min-height:40px;background:transparent;cursor:pointer}
    .drawing{width:100%;max-width:22rem;height:14rem;border:1px solid var(--ui-brand-soft);border-radius:.4rem;background:#fff}[role=alert]{color:var(--ui-danger)}`]
})
export class MoleculeInputComponent {
  readonly value = input('');
  readonly changed = output<string>();
  readonly error = signal('');
  readonly drawing = signal(false);
  private readonly svg = viewChild.required<ElementRef<SVGSVGElement>>('svg');
  private lib?: { parse: (s: string, ok: (tree: unknown) => void, fail: (e: Error) => void) => void; SvgDrawer: new (o: object) => { draw: (t: unknown, el: Element, theme: string) => void } };
  private readonly loaded = signal(false);

  constructor() {
    afterNextRender(async () => {
      try { this.lib = (await import('smiles-drawer')).default as never; this.loaded.set(true); } catch { /* the text still works */ }
    });
    effect(() => { const smiles = this.value(); if (this.loaded()) untracked(() => this.draw(smiles)); });
  }

  private draw(smiles: string) {
    const lib = this.lib; const el = this.svg().nativeElement;
    while (el.firstChild) el.removeChild(el.firstChild);
    this.error.set('');
    if (!lib || !smiles.trim()) return;
    lib.parse(smiles.trim(), tree => new lib.SvgDrawer({ width: 320, height: 220 }).draw(tree, el, 'light'),
      () => this.error.set('Bu SMILES okunamadı; yazımı denetleyin.'));
  }
}
