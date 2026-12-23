import { Component, ElementRef, OnDestroy, afterNextRender, computed, effect, input, output, signal, untracked, viewChild, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';

export type Board = { xMin: number; xMax: number; yMin: number; yMax: number; grid?: boolean; axes?: boolean };
/**
 * What the student must draw (question/1 plot and geometry). Points are [x, y]; a circle is its centre and radius; a function
 * or parabola may also be an expression in x. The player compares within the part's tolerance.
 */
export type Expected = { kind: string; points?: number[][]; center?: number[]; radius?: number; expression?: string };

/** How many clicks each kind takes, and its Turkish name. */
export const DRAW_KINDS: Record<string, { label: string; clicks: number }> = {
  point: { label: 'Nokta', clicks: 1 }, line: { label: 'Doğru', clicks: 2 }, segment: { label: 'Doğru parçası', clicks: 2 }, ray: { label: 'Işın', clicks: 2 },
  circle: { label: 'Çember (merkez, üstünde nokta)', clicks: 2 }, parabola: { label: 'Parabol (tepe, üstünde nokta)', clicks: 2 },
  function: { label: 'Fonksiyon (ifade)', clicks: 0 }, polygon: { label: 'Çokgen (ilk noktaya dönerek bitir)', clicks: -1 },
  angle: { label: 'Açı (kol, köşe, kol)', clicks: 3 }, midpoint: { label: 'Orta nokta (iki uç)', clicks: 2 },
  perpendicular: { label: 'Dikme (doğru iki nokta, geçtiği nokta)', clicks: 3 }, parallel: { label: 'Paralel (doğru iki nokta, geçtiği nokta)', clicks: 3 }
};

type JXGBoard = { create: (type: string, parents: unknown[], attrs?: object) => unknown; on: (event: string, handler: (e: Event) => void) => void;
  getUsrCoordsOfMouse: (e: Event) => number[]; suspendUpdate: () => void; unsuspendUpdate: () => void; removeObject: (o: unknown) => void; objectsList: unknown[] };
type JXGLib = { JSXGraph: { initBoard: (el: HTMLElement | string, attrs: object) => JXGBoard; freeBoard: (b: JXGBoard) => void } };

/**
 * ADR-002 F1: the drawing window and the expected drawing of plot and geometry questions, on a JSXGraph board. Clicks on the
 * board place points (snapped to 0.5); each object can also be typed in as numbers.
 */
@Component({
  selector: 'app-board-editor', standalone: true, imports: [FormsModule],
  template: `<div class="be">
    <div class="win">
      <label>x en küçük<input type="number" step="any" [ngModel]="board().xMin" (ngModelChange)="setBoard({ xMin: $event })"></label>
      <label>x en büyük<input type="number" step="any" [ngModel]="board().xMax" (ngModelChange)="setBoard({ xMax: $event })"></label>
      <label>y en küçük<input type="number" step="any" [ngModel]="board().yMin" (ngModelChange)="setBoard({ yMin: $event })"></label>
      <label>y en büyük<input type="number" step="any" [ngModel]="board().yMax" (ngModelChange)="setBoard({ yMax: $event })"></label>
      <label class="check"><input type="checkbox" [checked]="board().grid !== false" (change)="setBoard({ grid: $any($event.target).checked })">Kareli</label>
      <label class="check"><input type="checkbox" [checked]="board().axes !== false" (change)="setBoard({ axes: $any($event.target).checked })">Eksenler</label>
    </div>
    <div class="tools" role="group" aria-label="Çizim aracı">
      @for (k of kinds(); track k[0]) { <button type="button" [class.on]="tool() === k[0]" [attr.aria-pressed]="tool() === k[0]" (click)="choose(k[0])">{{ k[1].label }}</button> }
    </div>
    @if (tool() === 'function') {
      <div class="row"><label>f(x) =<input [(ngModel)]="expression" placeholder="x^2 - 2*x + 1" spellcheck="false"></label>
        <button type="button" (click)="addFunction()" [disabled]="!expression.trim()">Ekle</button></div>
    } @else if (tool()) { <p class="hint">{{ DRAW_KINDS[tool()!].label }}: tahtaya tıklayın{{ clicks().length ? ' (' + clicks().length + ' nokta seçildi)' : '' }}.
      @if (tool() === 'polygon' && clicks().length >= 3) { <button type="button" (click)="finishPolygon()">Çokgeni bitir</button> }</p> }
    <div #host class="board" [attr.aria-label]="'Çizim alanı, ' + expected().length + ' beklenen nesne'"></div>
    <ol class="list">
      @for (e of expected(); track $index; let i = $index) {
        <li><span>{{ DRAW_KINDS[e.kind]?.label ?? e.kind }}: <code>{{ describe(e) }}</code></span>
          <button type="button" class="ghost" (click)="remove(i)" [attr.aria-label]="(i + 1) + '. nesneyi kaldır'">✕</button></li>
      } @empty { <li class="hint">Öğrencinin çizmesi beklenen nesne yok.</li> }
    </ol>
  </div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.be{display:grid;gap:.5rem}.win{display:grid;grid-template-columns:repeat(auto-fit,minmax(7rem,1fr));gap:.5rem;align-items:end}
    label{display:grid;gap:.2rem}.check{display:flex;align-items:center;gap:.3rem}.tools{display:flex;flex-wrap:wrap;gap:.25rem}
    input,button{font:inherit;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.35rem .5rem;min-height:40px;background:transparent}
    .tools button.on{background:var(--ui-brand);color:var(--ui-on-brand,#fff)}.ghost{border-color:transparent}
    .board{width:100%;max-width:32rem;aspect-ratio:1;border:1px solid var(--ui-brand-soft);border-radius:.4rem}
    .list{margin:0;padding-left:1.2rem}.list li{display:flex;justify-content:space-between;gap:.5rem;align-items:center}
    .hint{color:var(--ui-text-muted);font-size:.9rem;margin:0}.row{display:flex;gap:.5rem;align-items:end}`]
})
export class BoardEditorComponent implements OnDestroy {
  readonly DRAW_KINDS = DRAW_KINDS;
  readonly board = input<Board>({ xMin: -10, xMax: 10, yMin: -10, yMax: 10 });
  readonly expected = input<Expected[]>([]);
  /** The kinds this question type accepts (the server's list). */
  readonly allowed = input<string[]>(Object.keys(DRAW_KINDS));
  readonly boardChanged = output<Board>();
  readonly expectedChanged = output<Expected[]>();
  readonly tool = signal<string | null>(null);
  readonly clicks = signal<number[][]>([]);
  readonly kinds = computed(() => Object.entries(DRAW_KINDS).filter(([k]) => this.allowed().includes(k)));
  expression = '';
  private readonly host = viewChild.required<ElementRef<HTMLElement>>('host');
  private lib?: JXGLib;
  private jxg?: JXGBoard;

  constructor() {
    afterNextRender(async () => {
      try { this.lib = (await import('jsxgraph')).default as unknown as JXGLib; this.draw(); } catch { /* numbers still editable */ }
    });
    effect(() => { this.board(); this.expected(); this.clicks(); untracked(() => this.draw()); });
  }

  setBoard(change: Partial<Board>) { this.boardChanged.emit({ ...this.board(), ...change }); }
  choose(kind: string) { this.tool.set(this.tool() === kind ? null : kind); this.clicks.set([]); }
  remove(index: number) { this.expectedChanged.emit(this.expected().filter((_, i) => i !== index)); }
  addFunction() { this.add({ kind: 'function', expression: this.expression.trim() }); this.expression = ''; }

  describe(e: Expected) {
    if (e.expression) return `y = ${e.expression}`;
    if (e.center) return `merkez (${e.center.join(', ')}), r = ${e.radius}`;
    return (e.points ?? []).map(p => `(${p.join(', ')})`).join(' ');
  }

  /** A click on the board: one more point for the chosen tool, and the object once it has its points. */
  click(point: number[]) {
    const kind = this.tool(); if (!kind || kind === 'function') return;
    const clicks = [...this.clicks(), point]; const need = DRAW_KINDS[kind].clicks;
    if (kind === 'polygon') {
      const first = clicks[0];
      if (clicks.length > 3 && first[0] === point[0] && first[1] === point[1]) { this.add({ kind, points: clicks.slice(0, -1) }); return; }
      this.clicks.set(clicks); return;
    }
    if (clicks.length < need) { this.clicks.set(clicks); return; }
    if (kind === 'circle') { const [c, p] = clicks; this.add({ kind, center: c, radius: Math.round(Math.hypot(p[0] - c[0], p[1] - c[1]) * 1000) / 1000 }); }
    else this.add({ kind, points: clicks });
  }
  finishPolygon() { if (this.clicks().length >= 3) this.add({ kind: 'polygon', points: this.clicks() }); }

  private add(entry: Expected) { this.clicks.set([]); this.expectedChanged.emit([...this.expected(), entry]); }

  private draw() {
    const lib = this.lib; if (!lib) return;
    const b = this.board(); if (!(b.xMin < b.xMax && b.yMin < b.yMax)) return;
    if (this.jxg) lib.JSXGraph.freeBoard(this.jxg);
    const el = this.host().nativeElement; el.id ||= 'board-' + Math.random().toString(36).slice(2, 8);
    const board = lib.JSXGraph.initBoard(el, { boundingbox: [b.xMin, b.yMax, b.xMax, b.yMin], axis: b.axes !== false, grid: b.grid !== false,
      showCopyright: false, showNavigation: false, keepAspectRatio: false, pan: { enabled: false }, zoom: { enabled: false } });
    this.jxg = board;
    const pt = (p: number[], name = '') => board.create('point', p, { name, fixed: true, size: 3 });
    for (const e of this.expected()) {
      const ps = (e.points ?? []).map(p => pt(p));
      switch (e.kind) {
        case 'point': case 'midpoint': break;
        case 'line': case 'segment': case 'ray':
          board.create(e.kind === 'ray' ? 'line' : e.kind === 'segment' ? 'segment' : 'line', ps, e.kind === 'ray' ? { straightFirst: false } : {}); break;
        case 'polygon': if (ps.length >= 3) board.create('polygon', ps); break;
        case 'angle': if (ps.length === 3) board.create('angle', ps); break;
        case 'circle': if (e.center) board.create('circle', [pt(e.center), e.radius ?? 1]); break;
        case 'perpendicular': case 'parallel':
          if (ps.length === 3) { const l = board.create('line', [ps[0], ps[1]], { dash: 2 }); board.create(e.kind, [l, ps[2]]); } break;
        case 'parabola': if (ps.length === 2) {
          const [[h, k], [x, y]] = e.points!; const a = x === h ? 0 : (y - k) / ((x - h) ** 2);
          board.create('functiongraph', [(t: number) => a * (t - h) ** 2 + k]); } break;
        case 'function': if (e.expression) { try { board.create('functiongraph', [e.expression]); } catch { /* shown in the list */ } } break;
      }
    }
    for (const c of this.clicks()) board.create('point', c, { name: '', fixed: true, size: 4, color: '#999' });
    board.on('down', (event: Event) => {
      const [, x, y] = board.getUsrCoordsOfMouse(event).length === 3 ? board.getUsrCoordsOfMouse(event) : [1, ...board.getUsrCoordsOfMouse(event)];
      this.click([Math.round(x * 2) / 2, Math.round(y * 2) / 2]);
    });
  }

  ngOnDestroy() { if (this.jxg && this.lib) this.lib.JSXGraph.freeBoard(this.jxg); }
}
