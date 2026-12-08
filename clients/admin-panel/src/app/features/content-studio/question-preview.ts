import { Component, computed, input } from '@angular/core';
import { AssetResolver, RichViewComponent } from './rich-text';

type Part = { id: string; points?: number; interaction: Record<string, unknown> & { type: string } };
type Body = { stem?: unknown; parts?: Part[]; solution?: unknown; hint?: unknown };

/**
 * ADR-002 F1: how the student will see the question, from the editor's current (unsaved) body. With answers on, the correct
 * answers and the solution are shown too, as a reviewer sees them.
 */
@Component({
  selector: 'app-question-preview', standalone: true, imports: [RichViewComponent],
  template: `@let b = body();
  <article class="qp" aria-label="Öğrenci önizlemesi">
    <app-rich-view [doc]="b.stem" [resolve]="resolve()" />
    @for (p of b.parts ?? []; track p.id; let n = $index) {
      <section class="part">
        @if ((b.parts ?? []).length > 1) { <h4>{{ n + 1 }}. bölüm <small>{{ p.points ?? 1 }} puan</small></h4> }
        @switch (p.interaction.type) {
          @case ('single') { <ol class="choices">@for (c of list(p, 'choices'); track c.id) {
            <li [class.correct]="answers() && p.interaction['correct'] === c.id"><span class="letter">{{ c.id }})</span><app-rich-view [doc]="c.content" [resolve]="resolve()" />
              @if (answers() && p.interaction['correct'] === c.id) { <span class="mark">Doğru yanıt</span> }</li> }</ol> }
          @case ('multiple') { <ol class="choices">@for (c of list(p, 'choices'); track c.id) {
            <li [class.correct]="answers() && isIn(p.interaction['correct'], c.id)"><span class="letter">☐ {{ c.id }})</span><app-rich-view [doc]="c.content" [resolve]="resolve()" />
              @if (answers() && isIn(p.interaction['correct'], c.id)) { <span class="mark">Doğru</span> }</li> }</ol> }
          @case ('trueFalse') { <p>( ) Doğru &nbsp; ( ) Yanlış
            @if (answers()) { <span class="mark">Yanıt: {{ p.interaction['correct'] === true ? 'Doğru' : p.interaction['correct'] === false ? 'Yanlış' : 'seçilmemiş' }}</span> }</p> }
          @case ('trueFalseTable') { <table><thead><tr><th scope="col">İfade</th><th scope="col">D</th><th scope="col">Y</th></tr></thead><tbody>
            @for (s of list(p, 'statements'); track s.id) { <tr><td><app-rich-view [doc]="s.content" [resolve]="resolve()" /></td>
              <td>{{ answers() && tf(p, s.id) === true ? '✓' : '○' }}</td><td>{{ answers() && tf(p, s.id) === false ? '✓' : '○' }}</td></tr> }
          </tbody></table> }
          @case ('shortText') { <p class="field">Yanıt: ____________ @if (answers()) { <span class="mark">Kabul: {{ join(p.interaction['accepted']) }}</span> }</p> }
          @case ('numeric') { <p class="field">Sayı: ________ {{ p.interaction['unit'] ?? '' }}
            @if (answers()) { <span class="mark">Yanıt: {{ p.interaction['answer'] ?? '—' }}{{ p.interaction['tolerance'] ? ' ± ' + p.interaction['tolerance'] + (p.interaction['toleranceKind'] === 'percent' ? '%' : '') : '' }}</span> }</p> }
          @case ('essay') { <div class="essay">Öğrenci buraya en çok {{ p.interaction['maxWords'] ?? '—' }} sözcük yazar.</div> }
          @default { <p class="muted">Bu yanıt türünün ({{ p.interaction.type }}) önizlemesi kendi düzenleyicisiyle birlikte gelecek.</p> }
        }
      </section>
    }
    @if (answers() && hasDoc(b.hint)) { <section class="extra"><h4>İpucu</h4><app-rich-view [doc]="b.hint" [resolve]="resolve()" /></section> }
    @if (answers() && hasDoc(b.solution)) { <section class="extra"><h4>Çözüm</h4><app-rich-view [doc]="b.solution" [resolve]="resolve()" /></section> }
  </article>`,
  styles: [`.qp{display:grid;gap:.75rem;line-height:1.55}.choices{list-style:none;padding:0;display:grid;gap:.35rem}
    .choices li{display:grid;grid-template-columns:auto 1fr auto;gap:.5rem;align-items:start;padding:.3rem .5rem;border-radius:.4rem;border:1px solid transparent}
    .choices li.correct{border-color:var(--ui-success,#15803d)}.letter{font-weight:600}.mark{font-size:.85rem;color:var(--ui-success,#15803d);font-weight:600}
    .choices p,.qp .rv p{margin:0}.essay{border:1px dashed var(--ui-brand-soft);border-radius:.4rem;padding:1rem;color:var(--ui-text-muted)}
    .extra{border-top:1px solid var(--ui-brand-soft);padding-top:.5rem}h4{margin:.25rem 0}.muted{color:var(--ui-text-muted)}
    table{border-collapse:collapse}td,th{border-bottom:1px solid var(--ui-brand-soft);padding:.25rem .5rem}`]
})
export class QuestionPreviewComponent {
  readonly value = input<unknown>(null);
  readonly answers = input(false);
  readonly resolve = input<AssetResolver | null>(null);
  readonly body = computed(() => (this.value() ?? {}) as Body);
  list(p: Part, field: string) { return (p.interaction[field] as { id: string; content: unknown }[] | undefined) ?? []; }
  isIn(list: unknown, id: string) { return Array.isArray(list) && list.includes(id); }
  tf(p: Part, id: string) { return ((p.interaction['correct'] ?? {}) as Record<string, boolean>)[id]; }
  join(list: unknown) { return Array.isArray(list) && list.length ? list.join(', ') : '—'; }
  hasDoc(doc: unknown) { return !!doc && Array.isArray((doc as { content?: unknown[] }).content) && (doc as { content: unknown[] }).content.length > 0; }
}
