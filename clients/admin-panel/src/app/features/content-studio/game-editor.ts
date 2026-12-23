import { Component, computed, input, output, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { JsonDoc } from './content-studio.service';
import { AssetResolver, RichTextComponent } from './rich-text';

export type GameBody = {
  template: 'memory' | 'flashcards' | 'wordSearch'; instructions?: JsonDoc; timeLimitSeconds?: number | null;
  pairs?: { a: string; b: string }[]; cards?: { front: string; back: string }[]; words?: string[]; size?: number;
};

export const GAME_TEMPLATES: [GameBody['template'], string, string][] = [
  ['memory', 'Hafıza eşleştirme', 'Kartlar kapalı gelir; öğrenci eşleşen çiftleri bulur (ör. kesir – ondalık).'],
  ['flashcards', 'Bilgi kartları', 'Ön yüzde soru ya da kavram, arka yüzde yanıtı.'],
  ['wordSearch', 'Kelime avı', 'Sözcükler harf tablosuna yatay, dikey ve çapraz gizlenir.']
];

export function newGameBody(template: GameBody['template'] = 'memory'): GameBody {
  return template === 'memory' ? { template, pairs: [{ a: '', b: '' }, { a: '', b: '' }] }
    : template === 'flashcards' ? { template, cards: [{ front: '', back: '' }] } : { template, words: ['', '', ''], size: 12 };
}

/** A seeded random (mulberry32), so a preview and the student's grid come out the same for the same seed. */
export function seeded(seed: number) {
  return () => { seed |= 0; seed = seed + 0x6D2B79F5 | 0; let t = Math.imul(seed ^ seed >>> 15, 1 | seed); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 4294967296; };
}

const LETTERS = 'ABCÇDEFGĞHIİJKLMNOÖPRSŞTUÜVYZ';
const DIRECTIONS = [[0, 1], [1, 0], [1, 1], [-1, 1]];

/** Hides the words in a size × size grid (upper-case Turkish), filling the rest with random letters; words that do not fit are listed. */
export function wordGrid(words: string[], size: number, seed = 1) {
  const random = seeded(seed);
  const grid: string[][] = Array.from({ length: size }, () => Array(size).fill(''));
  const placed: { word: string; cells: [number, number][] }[] = []; const missed: string[] = [];
  for (const raw of [...words].filter(Boolean).sort((a, b) => b.length - a.length)) {
    const word = raw.trim().toLocaleUpperCase('tr');
    let done = false;
    for (let attempt = 0; attempt < 300 && !done; attempt++) {
      const [dr, dc] = DIRECTIONS[Math.floor(random() * DIRECTIONS.length)];
      const r0 = Math.floor(random() * size), c0 = Math.floor(random() * size);
      const cells: [number, number][] = [...word].map((_, i) => [r0 + dr * i, c0 + dc * i]);
      if (cells.some(([r, c], i) => r < 0 || c < 0 || r >= size || c >= size || (grid[r][c] && grid[r][c] !== word[i]))) continue;
      cells.forEach(([r, c], i) => grid[r][c] = word[i]);
      placed.push({ word, cells }); done = true;
    }
    if (!done) missed.push(word);
  }
  for (const row of grid) for (let c = 0; c < size; c++) row[c] ||= LETTERS[Math.floor(random() * LETTERS.length)];
  return { grid, placed, missed };
}

/**
 * ADR-002 F4: template games (no package, no sandbox; the platform plays them): memory matching, flashcards and word search.
 * The preview here is the same game a student will play.
 */
@Component({
  selector: 'app-game-editor', standalone: true, imports: [FormsModule, RichTextComponent],
  template: `@let g = value();
  <div class="ge">
    <div class="card row">
      <label>Şablon<select [ngModel]="g.template" (ngModelChange)="changeTemplate($event)">
        @for (t of templates; track t[0]) { <option [value]="t[0]">{{ t[1] }}</option> }</select></label>
      <label>Süre (sn, isteğe bağlı)<input type="number" min="10" max="3600" [ngModel]="g.timeLimitSeconds" (ngModelChange)="patch({ timeLimitSeconds: $event || null })"></label>
      <span class="muted grow">{{ description() }}</span>
    </div>
    <div class="card"><h3>Yönerge</h3><app-rich-text label="Yönerge" [compact]="true" [value]="g.instructions" [resolve]="resolve()" (changed)="patch({ instructions: $event })" /></div>
    <div class="card">
      @switch (g.template) {
        @case ('memory') { <h3>Çiftler</h3>
          @for (p of g.pairs ?? []; track $index; let i = $index) {
            <div class="pair"><input maxlength="200" [ngModel]="p.a" (ngModelChange)="setPair(i, 'a', $event)" [attr.aria-label]="(i + 1) + '. çiftin ilk kartı'">
              <span aria-hidden="true">↔</span><input maxlength="200" [ngModel]="p.b" (ngModelChange)="setPair(i, 'b', $event)" [attr.aria-label]="(i + 1) + '. çiftin eşi'">
              <button type="button" (click)="removeAt('pairs', i)" [disabled]="(g.pairs ?? []).length <= 2" aria-label="Çifti kaldır">✕</button></div>
          }
          <button type="button" (click)="add('pairs', { a: '', b: '' })" [disabled]="(g.pairs ?? []).length >= 20">Çift ekle</button> }
        @case ('flashcards') { <h3>Kartlar</h3>
          @for (c of g.cards ?? []; track $index; let i = $index) {
            <div class="pair"><input maxlength="200" [ngModel]="c.front" (ngModelChange)="setCard(i, 'front', $event)" [attr.aria-label]="(i + 1) + '. kartın ön yüzü'">
              <span aria-hidden="true">→</span><input maxlength="200" [ngModel]="c.back" (ngModelChange)="setCard(i, 'back', $event)" [attr.aria-label]="(i + 1) + '. kartın arka yüzü'">
              <button type="button" (click)="removeAt('cards', i)" [disabled]="(g.cards ?? []).length <= 1" aria-label="Kartı kaldır">✕</button></div>
          }
          <button type="button" (click)="add('cards', { front: '', back: '' })" [disabled]="(g.cards ?? []).length >= 100">Kart ekle</button> }
        @case ('wordSearch') { <h3>Sözcükler</h3>
          <label>Sözcükler (her satıra bir; 3–12 harf)<textarea rows="5" [ngModel]="(g.words ?? []).join('\\n')" (ngModelChange)="patch({ words: lines($event) })"></textarea></label>
          <label>Tablo boyutu<input type="number" min="8" max="16" [ngModel]="g.size ?? 12" (ngModelChange)="patch({ size: $event })"></label> }
      }
    </div>
    <div class="card"><div class="row"><h3>Önizleme</h3><span class="spacer"></span><button type="button" (click)="restart()">Yeniden başlat</button></div>
      @switch (g.template) {
        @case ('memory') {
          <div class="memory" role="grid" aria-label="Hafıza kartları">
            @for (card of deck(); track card.key; let i = $index) {
              <button type="button" class="mcard" [class.open]="open().includes(i) || solved().includes(card.pair)" [class.solved]="solved().includes(card.pair)"
                (click)="flip(i)" [attr.aria-label]="open().includes(i) || solved().includes(card.pair) ? card.text : 'Kapalı kart ' + (i + 1)">
                {{ open().includes(i) || solved().includes(card.pair) ? card.text : '?' }}</button>
            }
          </div>
          <p role="status">{{ solved().length === (g.pairs ?? []).length && solved().length ? 'Bütün çiftler bulundu (' + moves() + ' hamle).' : moves() + ' hamle' }}</p> }
        @case ('flashcards') {
          @if ((g.cards ?? []).length) { @let c = g.cards![cardIndex() % g.cards!.length];
            <button type="button" class="flash" (click)="flipped.set(!flipped())" [attr.aria-label]="flipped() ? 'Arka yüz: ' + c.back : 'Ön yüz: ' + c.front">{{ flipped() ? c.back : c.front }}</button>
            <div class="row"><button type="button" (click)="next(-1)">Önceki</button><span>{{ cardIndex() % g.cards!.length + 1 }} / {{ g.cards!.length }}</span><button type="button" (click)="next(1)">Sonraki</button></div> } }
        @case ('wordSearch') { @let w = grid();
          <div class="grid" [style.grid-template-columns]="'repeat(' + w.grid.length + ', 2rem)'">
            @for (row of w.grid; track $index; let r = $index) { @for (ch of row; track $index; let c = $index) {
              <button type="button" class="cell" [class.found]="isFound(r, c)" [class.picked]="isPicked(r, c)" (click)="pickCell(r, c)">{{ ch }}</button> } }
          </div>
          <p>Bulunacaklar: @for (p of w.placed; track p.word) { <span [class.done]="found().includes(p.word)">{{ p.word }} </span> }</p>
          @if (w.missed.length) { <p role="alert">Sığmayan sözcükler: {{ w.missed.join(', ') }}. Tabloyu büyütün ya da sözcükleri kısaltın.</p> } }
      }
    </div>
  </div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.ge{display:grid;gap:.75rem}.card{padding:1rem;border:1px solid var(--ui-brand-soft);border-radius:.75rem;display:grid;gap:.5rem}h3{margin:0}
    .row{display:flex;flex-wrap:wrap;gap:.5rem;align-items:center}.grow{flex:1}.spacer{flex:1}label{display:grid;gap:.25rem}
    input,select,textarea,button{font:inherit;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.4rem .6rem;min-height:40px;background:transparent;color:inherit;box-sizing:border-box}
    button{cursor:pointer}.pair{display:grid;grid-template-columns:1fr auto 1fr auto;gap:.5rem;align-items:center}
    .memory{display:grid;grid-template-columns:repeat(auto-fill,minmax(7rem,1fr));gap:.5rem}
    .mcard{min-height:5rem;font-size:1rem;background:var(--ui-brand);color:var(--ui-on-brand,#fff);transition:transform .15s}
    .mcard.open{background:transparent;color:inherit}.mcard.solved{border-color:var(--ui-success,#15803d);opacity:.8}
    .flash{min-height:10rem;font-size:1.4rem;width:100%}.grid{display:grid;gap:2px;user-select:none}
    .cell{min-height:2rem;width:2rem;padding:0;font-weight:600}.cell.picked{background:var(--ui-brand-soft)}.cell.found{background:var(--ui-success,#15803d);color:#fff}
    .done{text-decoration:line-through;color:var(--ui-text-muted)}.muted{color:var(--ui-text-muted)}[role=alert]{color:var(--ui-danger)}
    @media (prefers-reduced-motion: reduce){.mcard{transition:none}}`]
})
export class GameEditorComponent {
  readonly value = input.required<GameBody>();
  readonly resolve = input<AssetResolver>(() => Promise.reject());
  readonly changed = output<GameBody>();
  readonly templates = GAME_TEMPLATES;
  readonly seed = signal(1);
  readonly description = computed(() => GAME_TEMPLATES.find(t => t[0] === this.value().template)?.[2] ?? '');
  // Memory
  readonly deck = computed(() => {
    const random = seeded(this.seed());
    const cards = (this.value().pairs ?? []).flatMap((p, i) => [{ key: `${i}a`, pair: i, text: p.a || '—' }, { key: `${i}b`, pair: i, text: p.b || '—' }]);
    for (let i = cards.length - 1; i > 0; i--) { const j = Math.floor(random() * (i + 1)); [cards[i], cards[j]] = [cards[j], cards[i]]; }
    return cards;
  });
  readonly open = signal<number[]>([]);
  readonly solved = signal<number[]>([]);
  readonly moves = signal(0);
  // Flashcards
  readonly cardIndex = signal(0);
  readonly flipped = signal(false);
  // Word search
  readonly grid = computed(() => wordGrid(this.value().words ?? [], this.value().size ?? 12, this.seed()));
  readonly found = signal<string[]>([]);
  readonly picked = signal<[number, number][]>([]);

  patch(change: Partial<GameBody>) { this.changed.emit({ ...this.value(), ...change }); this.restart(false); }
  changeTemplate(template: GameBody['template']) {
    if (template === this.value().template) return;
    this.changed.emit({ ...newGameBody(template), instructions: this.value().instructions, timeLimitSeconds: this.value().timeLimitSeconds });
    this.restart();
  }
  setPair(i: number, side: 'a' | 'b', text: string) { this.patch({ pairs: (this.value().pairs ?? []).map((p, k) => k === i ? { ...p, [side]: text } : p) }); }
  setCard(i: number, side: 'front' | 'back', text: string) { this.patch({ cards: (this.value().cards ?? []).map((c, k) => k === i ? { ...c, [side]: text } : c) }); }
  add(field: 'pairs' | 'cards', item: object) { this.patch({ [field]: [...((this.value()[field] as object[] | undefined) ?? []), item] }); }
  removeAt(field: 'pairs' | 'cards', i: number) { this.patch({ [field]: ((this.value()[field] as object[] | undefined) ?? []).filter((_, k) => k !== i) }); }
  lines(text: string) { return text.split('\n').map(x => x.trim()).filter(Boolean).slice(0, 20); }

  restart(reseed = true) {
    if (reseed) this.seed.update(s => s + 1);
    this.open.set([]); this.solved.set([]); this.moves.set(0); this.cardIndex.set(0); this.flipped.set(false); this.found.set([]); this.picked.set([]);
  }

  flip(i: number) {
    const deck = this.deck(); const open = this.open();
    if (this.solved().includes(deck[i].pair)) return;
    // Two unmatched cards are open: the next click closes them and opens the clicked one.
    if (open.length === 2) { this.open.set([i]); return; }
    if (open.includes(i)) return;
    const next = [...open, i]; this.open.set(next);
    if (next.length === 2) {
      this.moves.update(m => m + 1);
      if (deck[next[0]].pair === deck[next[1]].pair) { this.solved.update(s => [...s, deck[i].pair]); this.open.set([]); }
    }
  }

  next(by: number) { const n = (this.value().cards ?? []).length; this.cardIndex.set(((this.cardIndex() + by) % n + n) % n); this.flipped.set(false); }

  isFound(r: number, c: number) { return this.grid().placed.some(p => this.found().includes(p.word) && p.cells.some(([x, y]) => x === r && y === c)); }
  isPicked(r: number, c: number) { return this.picked().some(([x, y]) => x === r && y === c); }
  /** Two clicks mark a word: its first and last letter. */
  pickCell(r: number, c: number) {
    const picked = [...this.picked(), [r, c] as [number, number]];
    if (picked.length < 2) { this.picked.set(picked); return; }
    const [[r1, c1], [r2, c2]] = picked;
    const hit = this.grid().placed.find(p => { const a = p.cells[0], b = p.cells[p.cells.length - 1];
      return (a[0] === r1 && a[1] === c1 && b[0] === r2 && b[1] === c2) || (a[0] === r2 && a[1] === c2 && b[0] === r1 && b[1] === c1); });
    if (hit && !this.found().includes(hit.word)) this.found.update(f => [...f, hit.word]);
    this.picked.set([]);
  }
}
