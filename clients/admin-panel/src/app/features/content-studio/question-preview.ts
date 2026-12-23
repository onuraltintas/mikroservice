import { Component, computed, input, ChangeDetectionStrategy } from '@angular/core';
import { AssetResolver, RichViewComponent } from './rich-view';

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
          @case ('match') { <div class="cols"><ol>@for (c of list(p, 'left'); track c.id) { <li><app-rich-view [doc]="c.content" [resolve]="resolve()" /></li> }</ol>
            <ol type="a">@for (c of list(p, 'right'); track c.id) { <li><app-rich-view [doc]="c.content" [resolve]="resolve()" /></li> }</ol></div>
            @if (answers()) { <p class="mark">Eşleşmeler: {{ pairs(p) }}</p> } }
          @case ('classify') { <div class="cols">@for (g of list(p, 'categories'); track g.id) { <div class="box"><app-rich-view [doc]="g.content" [resolve]="resolve()" />
              @if (answers()) { <ul>@for (i of inCategory(p, g.id); track i.id) { <li><app-rich-view [doc]="i.content" [resolve]="resolve()" /></li> }</ul> }</div> }</div>
            @if (!answers()) { <ul class="chips">@for (i of list(p, 'items'); track i.id) { <li><app-rich-view [doc]="i.content" [resolve]="resolve()" /></li> }</ul> } }
          @case ('order') { <ol [class.chips]="!answers()">@for (c of answers() ? list(p, 'items') : shuffled(p); track c.id) { <li><app-rich-view [doc]="c.content" [resolve]="resolve()" /></li> }</ol>
            @if (answers()) { <p class="mark">Doğru sıra yukarıdaki gibidir.</p> } }
          @case ('gapDrag') { <ul class="chips">@for (t of list(p, 'tokens'); track t.id) { <li><app-rich-view [doc]="t.content" [resolve]="resolve()" /></li> }</ul>
            @if (answers()) { <p class="mark">{{ gapAnswers(p) }}</p> } }
          @case ('gapText') { @if (answers()) { <p class="mark">{{ gapAnswers(p) }}</p> } }
          @case ('gapSelect') { @if (answers()) { <p class="mark">{{ gapAnswers(p) }}</p> } }
          @case ('gapMath') { @if (answers()) { <p class="mark">{{ gapAnswers(p) }}</p> } }
          @case ('hottext') { <p class="muted">Öğrenci metindeki altı noktalı yerlerden {{ p.interaction['maxSelect'] ? 'en çok ' + p.interaction['maxSelect'] + ' tanesini' : 'doğru olanları' }} işaretler.</p>
            @if (answers()) { <p class="mark">Doğru: {{ join(p.interaction['correct']) }}</p> } }
          @case ('expression') { <p class="field">İfade: ____________ @if (answers()) { <span class="mark"><app-rich-view [doc]="math(p.interaction['answer'])" /></span> }</p> }
          @case ('chemFormula') { <p class="field">Formül: ____________ @if (answers()) { <span class="mark"><app-rich-view [doc]="chem(p.interaction['answer'])" /></span> }</p> }
          @case ('numberLine') { <p class="field">Sayı doğrusu {{ p.interaction['min'] }} – {{ p.interaction['max'] }}, adım {{ p.interaction['step'] }}
            @if (answers()) { <span class="mark">Beklenen: {{ expectedText(p) }}</span> }</p> }
          @case ('chart') { <p class="field">{{ p.interaction['chartKind'] === 'line' ? 'Çizgi' : 'Sütun' }} grafiği: {{ join(p.interaction['categories']) }}
            @if (answers()) { <span class="mark">Değerler: {{ join(p.interaction['answer']) }}</span> }</p> }
          @case ('audio') { <div class="essay">Öğrenci en çok {{ p.interaction['maxSeconds'] }} saniyelik ses kaydeder.</div> }
          @case ('upload') { <div class="essay">Öğrenci en çok {{ p.interaction['maxMegabytes'] }} MB'lık bir dosya yükler.</div> }
          @default { <p class="muted">Bu yanıt türünün ({{ p.interaction.type }}) önizlemesi kendi düzenleyicisiyle birlikte gelecek.</p> }
        }
      </section>
    }
    @if (answers() && hasDoc(b.hint)) { <section class="extra"><h4>İpucu</h4><app-rich-view [doc]="b.hint" [resolve]="resolve()" /></section> }
    @if (answers() && hasDoc(b.solution)) { <section class="extra"><h4>Çözüm</h4><app-rich-view [doc]="b.solution" [resolve]="resolve()" /></section> }
  </article>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.qp{display:grid;gap:.75rem;line-height:1.55}.choices{list-style:none;padding:0;display:grid;gap:.35rem}
    .choices li{display:grid;grid-template-columns:auto 1fr auto;gap:.5rem;align-items:start;padding:.3rem .5rem;border-radius:.4rem;border:1px solid transparent}
    .choices li.correct{border-color:var(--ui-success,#15803d)}.letter{font-weight:600}.mark{font-size:.85rem;color:var(--ui-success,#15803d);font-weight:600}
    .choices p,.qp .rv p{margin:0}.essay{border:1px dashed var(--ui-brand-soft);border-radius:.4rem;padding:1rem;color:var(--ui-text-muted)}
    .extra{border-top:1px solid var(--ui-brand-soft);padding-top:.5rem}h4{margin:.25rem 0}.muted{color:var(--ui-text-muted)}
    .cols{display:grid;grid-template-columns:repeat(auto-fit,minmax(10rem,1fr));gap:.75rem}.box{border:1px solid var(--ui-brand-soft);border-radius:.4rem;padding:.5rem}
    .chips{list-style:none;padding:0;display:flex;flex-wrap:wrap;gap:.4rem}.chips li{border:1px solid var(--ui-brand-soft);border-radius:.4rem;padding:.2rem .5rem}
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
  math(latex: unknown) { return { type: 'doc', content: [{ type: 'paragraph', content: [{ type: 'inlineMath', attrs: { latex: String(latex ?? '') } }] }] }; }
  chem(formula: unknown) { return this.math('\\ce{' + String(formula ?? '') + '}'); }
  pairs(p: Part) { return ((p.interaction['pairs'] as { left: string; right: string }[] | undefined) ?? []).map(x => `${x.left}→${x.right}`).join(', ') || '—'; }
  inCategory(p: Part, category: string) {
    const map = (p.interaction['correct'] ?? {}) as Record<string, string>;
    return this.list(p, 'items').filter(i => map[i.id] === category);
  }
  /** A fixed shuffle (reversed) so the preview does not jump on each change. */
  shuffled(p: Part) { return [...this.list(p, 'items')].reverse(); }
  gapAnswers(p: Part) {
    const gaps = (p.interaction['gaps'] as Record<string, unknown>[] | undefined) ?? [];
    return gaps.map(g => {
      const answer = p.interaction.type === 'gapSelect' ? (g['options'] as string[] | undefined)?.[g['correct'] as number]
        : p.interaction.type === 'gapText' ? (g['accepted'] as string[] | undefined)?.join(' / ') : g['answer'] ?? g['correct'];
      return `[${g['id']}] ${answer ?? '—'}`;
    }).join(' · ') || 'Boşluk yanıtı yok.';
  }
  expectedText(p: Part) {
    return ((p.interaction['expected'] as Record<string, unknown>[] | undefined) ?? [])
      .map(e => e['kind'] === 'interval' ? `[${e['from']}, ${e['to']}]` : String(e['value'])).join(', ') || '—';
  }
  hasDoc(doc: unknown) { return !!doc && Array.isArray((doc as { content?: unknown[] }).content) && (doc as { content: unknown[] }).content.length > 0; }
}
