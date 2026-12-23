import { Component, computed, input, output, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AssetResolver, RichViewComponent } from '../../../../src/app/features/content-studio/rich-view';

type Option = { id: string; content?: unknown };
type Part = { id: string; points?: number; prompt?: unknown; interaction: Record<string, unknown> & { type: string } };
type Body = { stem?: unknown; parts?: Part[] };
export type Responses = Record<string, unknown>;

/** The interaction types the student app can answer now; the rest are shown and may be left empty. */
export const PLAYABLE = new Set(['single', 'multiple', 'trueFalse', 'trueFalseTable', 'shortText', 'numeric', 'essay']);

/** Sets one part's answer and drops it when it is empty, so an untouched part stays "boş". */
export function withAnswer(responses: Responses, partId: string, value: unknown): Responses {
  const next = { ...responses };
  const empty = value === null || value === undefined || value === '' || (Array.isArray(value) && value.length === 0)
    || (typeof value === 'object' && !Array.isArray(value) && Object.keys(value as object).length === 0);
  if (empty) delete next[partId]; else next[partId] = value;
  return next;
}

/**
 * ADR-004 L1.8: a question as the student answers it, in the content service's response format
 * ({"parts": {partId: answer}}: a choice id, a list of ids, true/false, a map of statements, text or a number).
 */
@Component({
  selector: 'mo-question', standalone: true, imports: [FormsModule, RichViewComponent],
  template: `@let b = body();
    <div class="reading question">
      <app-rich-view [doc]="b.stem" [resolve]="resolve()" />
      @for (p of b.parts ?? []; track p.id; let n = $index) {
        <fieldset class="part" [disabled]="readonly()">
          <legend class="sr">{{ (b.parts ?? []).length > 1 ? (n + 1) + '. bölüm' : 'Yanıtın' }}</legend>
          @if (p.prompt) { <app-rich-view [doc]="p.prompt" [resolve]="resolve()" /> }
          @switch (p.interaction.type) {
            @case ('single') {
              <div class="choices" role="radiogroup">@for (c of options(p, 'choices'); track c.id) {
                <label class="choice" [class.on]="answer(p.id) === c.id">
                  <input type="radio" [name]="key() + p.id" [checked]="answer(p.id) === c.id" (change)="set(p.id, c.id)">
                  <span class="letter">{{ c.id }}</span><app-rich-view [doc]="c.content" [resolve]="resolve()" /></label> }</div>
            }
            @case ('multiple') {
              <div class="choices">@for (c of options(p, 'choices'); track c.id) {
                <label class="choice" [class.on]="has(p.id, c.id)">
                  <input type="checkbox" [checked]="has(p.id, c.id)" (change)="toggle(p.id, c.id)">
                  <span class="letter">{{ c.id }}</span><app-rich-view [doc]="c.content" [resolve]="resolve()" /></label> }</div>
            }
            @case ('trueFalse') {
              <div class="choices row" role="radiogroup">
                <label class="choice" [class.on]="answer(p.id) === true"><input type="radio" [name]="key() + p.id" [checked]="answer(p.id) === true" (change)="set(p.id, true)">Doğru</label>
                <label class="choice" [class.on]="answer(p.id) === false"><input type="radio" [name]="key() + p.id" [checked]="answer(p.id) === false" (change)="set(p.id, false)">Yanlış</label>
              </div>
            }
            @case ('trueFalseTable') {
              <table class="tf"><thead><tr><th scope="col">İfade</th><th scope="col">Doğru</th><th scope="col">Yanlış</th></tr></thead><tbody>
                @for (s of options(p, 'statements'); track s.id) { <tr>
                  <td><app-rich-view [doc]="s.content" [resolve]="resolve()" /></td>
                  <td><input type="radio" [name]="key() + p.id + s.id" [checked]="cell(p.id, s.id) === true" (change)="setCell(p.id, s.id, true)" [attr.aria-label]="'İfade ' + s.id + ' doğru'"></td>
                  <td><input type="radio" [name]="key() + p.id + s.id" [checked]="cell(p.id, s.id) === false" (change)="setCell(p.id, s.id, false)" [attr.aria-label]="'İfade ' + s.id + ' yanlış'"></td></tr> }
              </tbody></table>
            }
            @case ('shortText') { <label>Yanıtın<input type="text" maxlength="500" [ngModel]="answer(p.id) ?? ''" (ngModelChange)="set(p.id, $event.trim())"></label> }
            @case ('numeric') {
              <label>Sayı{{ p.interaction['unit'] ? ' (' + p.interaction['unit'] + ')' : '' }}
                <input type="text" inputmode="decimal" [ngModel]="numberText(p.id)" (ngModelChange)="setNumber(p.id, $event)"></label>
            }
            @case ('essay') { <label>Yanıtın<textarea rows="8" maxlength="10000" [ngModel]="answer(p.id) ?? ''" (ngModelChange)="set(p.id, $event)"></textarea></label>
              <p class="muted">Bu yanıtı öğretmenin değerlendirir.</p> }
            @default { <p class="muted">Bu soru türü maxöğren'de yakında cevaplanabilecek. Şimdilik boş bırakabilirsin.</p> }
          }
        </fieldset>
      }
    </div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.part{border:0;padding:0;margin:16px 0 0}.sr{position:absolute;width:1px;height:1px;overflow:hidden;clip:rect(0 0 0 0)}
    .choices{display:grid;gap:8px}.choices.row{display:flex;flex-wrap:wrap}
    .choice{display:flex;gap:12px;align-items:flex-start;padding:12px 14px;border:1px solid var(--ds-line);border-radius:var(--ds-radius-control);cursor:pointer;font-weight:400;min-height:44px}
    .choice.on{border-color:var(--ds-primary);background:var(--ds-soft)}.choice input{width:auto;min-height:auto;margin-top:6px}
    .letter{font-weight:600;color:var(--ds-primary);min-width:1.2em}.tf{border-collapse:collapse;width:100%}.tf td,.tf th{border-bottom:1px solid var(--ds-line);padding:8px}
    .tf input{width:auto;min-height:auto}:host ::ng-deep .choice .rv p{margin:0}`]
})
export class QuestionPlayerComponent {
  readonly value = input<Record<string, unknown>>({});
  readonly responses = input<Responses>({});
  readonly readonly = input(false);
  readonly key = input('q');
  readonly resolve = input<AssetResolver | null>(null);
  readonly changed = output<Responses>();
  readonly body = computed(() => (this.value() ?? {}) as Body);

  options(part: Part, field: string): Option[] { return (part.interaction[field] as Option[] | undefined) ?? []; }
  answer(partId: string): unknown { return this.responses()[partId]; }
  has(partId: string, id: string): boolean { const a = this.answer(partId); return Array.isArray(a) && a.includes(id); }
  cell(partId: string, statement: string): unknown { return (this.answer(partId) as Record<string, unknown> | undefined)?.[statement]; }
  numberText(partId: string): string { const a = this.answer(partId); return typeof a === 'number' ? String(a).replace('.', ',') : ''; }

  set(partId: string, value: unknown): void { this.changed.emit(withAnswer(this.responses(), partId, value)); }
  toggle(partId: string, id: string): void {
    const current = (this.answer(partId) as string[] | undefined) ?? [];
    this.set(partId, current.includes(id) ? current.filter(x => x !== id) : [...current, id].sort());
  }
  setCell(partId: string, statement: string, value: boolean): void {
    this.set(partId, { ...((this.answer(partId) as Record<string, unknown> | undefined) ?? {}), [statement]: value });
  }
  setNumber(partId: string, text: string): void {
    const cleaned = text.trim().replace(/\s/g, '').replace(',', '.');
    const number = cleaned === '' ? null : Number(cleaned);
    this.set(partId, number !== null && Number.isFinite(number) ? number : null);
  }
}
