import { Component, computed, effect, input, output, signal, ChangeDetectionStrategy } from '@angular/core';
import { AssetResolver } from './rich-text';

export type Region = { id: string; shape: 'rect' | 'circle' | 'polygon'; coords: number[] };
export type Target = { id: string; x: number; y: number } & Record<string, unknown>;

/**
 * ADR-002 F1: an image with regions drawn on it (hotspot) or label boxes placed on it (image labelling). Coordinates are
 * 0–1 of the image's width and height, so they survive resizing. Rectangles are drawn by dragging; a click places a label.
 * Each region and label can also be typed in by number, so the tool works without a mouse.
 */
@Component({
  selector: 'app-image-regions', standalone: true,
  template: `<div class="ir">
    @if (url()) {
      <div class="stage" (pointerdown)="down($event)" (pointermove)="drag($event)" (pointerup)="up($event)" (pointerleave)="cancel()">
        <img [src]="url()" [alt]="alt()" draggable="false">
        <svg viewBox="0 0 1 1" preserveAspectRatio="none" aria-hidden="true">
          @for (r of regions(); track r.id) {
            @if (r.shape === 'rect') { <rect [attr.x]="r.coords[0]" [attr.y]="r.coords[1]" [attr.width]="r.coords[2] - r.coords[0]" [attr.height]="r.coords[3] - r.coords[1]" [class.on]="marked().includes(r.id)" /> }
            @else if (r.shape === 'circle') { <ellipse [attr.cx]="r.coords[0]" [attr.cy]="r.coords[1]" [attr.rx]="r.coords[2]" [attr.ry]="r.coords[2]" [class.on]="marked().includes(r.id)" /> }
            @else { <polygon [attr.points]="points(r)" [class.on]="marked().includes(r.id)" /> }
          }
          @if (draft(); as d) { <rect class="draft" [attr.x]="min(d[0], d[2])" [attr.y]="min(d[1], d[3])" [attr.width]="abs(d[2] - d[0])" [attr.height]="abs(d[3] - d[1])" /> }
        </svg>
        @for (r of regions(); track r.id) { <span class="label" [style.left.%]="r.coords[0] * 100" [style.top.%]="r.coords[1] * 100">{{ r.id }}</span> }
        @for (t of targets(); track t.id) { <span class="target" [style.left.%]="t.x * 100" [style.top.%]="t.y * 100">{{ t.id }}</span> }
      </div>
      <p class="hint">{{ mode() === 'regions' ? 'Bölge çizmek için görselin üzerinde sürükleyin.' : 'Etiket kutusu koymak için görselin üzerine tıklayın.' }}</p>
    } @else { <p class="hint">Önce görsel seçin.</p> }
  </div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.stage{position:relative;display:inline-block;max-width:100%;touch-action:none;cursor:crosshair;user-select:none}
    .stage img{display:block;max-width:100%}.stage svg{position:absolute;inset:0;width:100%;height:100%;pointer-events:none}
    rect,ellipse,polygon{fill:color-mix(in srgb,var(--ui-brand) 15%,transparent);stroke:var(--ui-brand);stroke-width:.004;vector-effect:non-scaling-stroke}
    .on{fill:color-mix(in srgb,var(--ui-success,#15803d) 30%,transparent);stroke:var(--ui-success,#15803d)}.draft{stroke-dasharray:4 2}
    .label,.target{position:absolute;transform:translate(2px,2px);font-size:.75rem;background:var(--ui-surface,#fff);border:1px solid var(--ui-brand);border-radius:.25rem;padding:0 .25rem;pointer-events:none}
    .target{transform:translate(-50%,-50%);border-style:dashed}.hint{color:var(--ui-text-muted);font-size:.9rem}`]
})
export class ImageRegionsComponent {
  readonly assetId = input<string | null>(null);
  readonly alt = input('');
  readonly resolve = input<AssetResolver | null>(null);
  readonly mode = input<'regions' | 'targets'>('regions');
  readonly regions = input<Region[]>([]);
  readonly targets = input<Target[]>([]);
  readonly marked = input<string[]>([]);
  readonly drawn = output<number[]>();
  readonly placed = output<{ x: number; y: number }>();
  readonly url = signal<string | null>(null);
  readonly draft = signal<number[] | null>(null);
  private start: number[] | null = null;
  readonly min = Math.min; readonly abs = Math.abs;
  readonly hasImage = computed(() => !!this.assetId());

  constructor() {
    effect(() => {
      const id = this.assetId(); const resolve = this.resolve();
      if (!id || !resolve) { this.url.set(null); return; }
      resolve(id).then(url => this.url.set(url)).catch(() => this.url.set(null));
    });
  }

  points(r: Region) { const p: string[] = []; for (let i = 0; i + 1 < r.coords.length; i += 2) p.push(`${r.coords[i]},${r.coords[i + 1]}`); return p.join(' '); }

  private at(event: PointerEvent) {
    const box = (event.currentTarget as HTMLElement).getBoundingClientRect();
    const clamp = (v: number) => Math.round(Math.min(1, Math.max(0, v)) * 1000) / 1000;
    return [clamp((event.clientX - box.left) / (box.width || 1)), clamp((event.clientY - box.top) / (box.height || 1))];
  }

  down(event: PointerEvent) {
    if (this.mode() === 'targets') { const [x, y] = this.at(event); this.placed.emit({ x, y }); return; }
    this.start = this.at(event); this.draft.set([...this.start, ...this.start]);
    (event.currentTarget as HTMLElement).setPointerCapture?.(event.pointerId);
  }
  drag(event: PointerEvent) { if (this.start) this.draft.set([...this.start, ...this.at(event)]); }
  up(event: PointerEvent) {
    if (!this.start) return;
    const [x1, y1] = this.start; const [x2, y2] = this.at(event);
    this.start = null; this.draft.set(null);
    if (Math.abs(x2 - x1) < 0.01 || Math.abs(y2 - y1) < 0.01) return;
    this.drawn.emit([Math.min(x1, x2), Math.min(y1, y2), Math.max(x1, x2), Math.max(y1, y2)]);
  }
  cancel() { this.start = null; this.draft.set(null); }
}
