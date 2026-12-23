import { Component, DestroyRef, inject, input, output, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ContentItemRow, ContentStudioService, JsonDoc } from './content-studio.service';
import { AssetResolver, RichTextComponent } from './rich-text';
import { problemText } from './studio-ui';

export type LessonBlock = { id: string; type: 'text'; content: JsonDoc } | { id: string; type: 'content'; contentId: string; versionNo: number };
export type LessonBody = { objectives?: JsonDoc; blocks: LessonBlock[] };

export const TYPE_NAMES: Record<string, string> = { Question: 'Soru', Stimulus: 'Ortak metin', AssessmentForm: 'Test', Video: 'Video', Audio: 'Ses',
  Document: 'PDF', H5P: 'H5P', Html5Activity: 'HTML5 etkinlik', Game: 'Oyun' };

/** ADR-002 F3: a lesson page: objectives, then text blocks and published content (videos, PDFs, questions, tests…) in order. */
@Component({
  selector: 'app-lesson-editor', standalone: true, imports: [FormsModule, RichTextComponent],
  template: `@let b = value();
  <div class="le">
    <div class="card"><h3>Kazanımlar ve amaç</h3><app-rich-text label="Amaç" [compact]="true" [value]="b.objectives" [resolve]="resolve()" (changed)="patch({ objectives: $event })" /></div>
    @for (block of b.blocks; track block.id; let i = $index) {
      <div class="card">
        <div class="row"><strong>{{ i + 1 }}. {{ block.type === 'text' ? 'Metin' : 'İçerik' }}</strong><span class="spacer"></span>
          <button type="button" class="ghost" (click)="move(i, -1)" [disabled]="i === 0" aria-label="Yukarı">↑</button>
          <button type="button" class="ghost" (click)="move(i, 1)" [disabled]="i === b.blocks.length - 1" aria-label="Aşağı">↓</button>
          <button type="button" class="ghost" (click)="remove(i)" aria-label="Bloğu kaldır">✕</button></div>
        @if (block.type === 'text') {
          <app-rich-text [label]="(i + 1) + '. metin'" [value]="block.content" [resolve]="resolve()" (changed)="setText(i, $event)" />
        } @else {
          <p>{{ titles()[block.contentId] ?? block.contentId }} <small>sürüm {{ block.versionNo }}</small></p>
        }
      </div>
    }
    <div class="row"><button type="button" (click)="addText()">Metin ekle</button><button type="button" (click)="searching.set(!searching()); search()">İçerik ekle</button></div>
    @if (searching()) {
      <div class="card"><div class="row"><label class="grow">Yayımlanmış içeriklerde ara<input type="search" [(ngModel)]="query" (ngModelChange)="search()"></label>
        <label>Tür<select [(ngModel)]="type" (ngModelChange)="search()">@for (t of types; track t[0]) { <option [value]="t[0]">{{ t[1] }}</option> }</select></label></div>
        <ul class="pick">@for (r of results(); track r.id) { <li><button type="button" (click)="addContent(r)">{{ r.title }} <small>{{ typeName(r.type) }} · sürüm {{ r.publishedVersionNo }}</small></button></li> }
          @empty { <li class="muted">Sonuç yok.</li> }</ul></div>
    }
    @if (error()) { <p role="alert">{{ error() }}</p> }
  </div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.le{display:grid;gap:.75rem}.card{padding:1rem;border:1px solid var(--ui-brand-soft);border-radius:.75rem;display:grid;gap:.5rem}h3{margin:0}
    .row{display:flex;flex-wrap:wrap;gap:.5rem;align-items:end}.grow{flex:1;min-width:12rem}.spacer{flex:1}label{display:grid;gap:.25rem}
    input,select,button{font:inherit;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.4rem .6rem;min-height:40px;background:transparent;color:inherit}
    button{cursor:pointer}.ghost{border-color:transparent}.pick{list-style:none;padding:0;display:grid;gap:.2rem;max-height:16rem;overflow:auto}
    .pick button{width:100%;text-align:left}.muted,small{color:var(--ui-text-muted)}[role=alert]{color:var(--ui-danger)}`]
})
export class LessonEditorComponent {
  private readonly studio = inject(ContentStudioService);
  private readonly destroy = inject(DestroyRef);
  readonly value = input.required<LessonBody>();
  readonly resolve = input<AssetResolver>(() => Promise.reject());
  readonly knownTitles = input<Record<string, string>>({});
  readonly changed = output<LessonBody>();
  readonly results = signal<ContentItemRow[]>([]);
  readonly searching = signal(false);
  readonly error = signal('');
  private readonly added = signal<Record<string, string>>({});
  readonly types = Object.entries(TYPE_NAMES);
  query = ''; type = 'Video';

  titles(): Record<string, string | undefined> { return { ...this.knownTitles(), ...this.added() }; }
  typeName(t: string) { return TYPE_NAMES[t] ?? t; }
  patch(change: Partial<LessonBody>) { this.changed.emit({ ...this.value(), ...change }); }
  private blocks(map: (list: LessonBlock[]) => LessonBlock[]) { this.patch({ blocks: map([...this.value().blocks]) }); }
  private nextId() { const used = new Set(this.value().blocks.map(b => b.id)); let n = this.value().blocks.length + 1; while (used.has('b' + n)) n++; return 'b' + n; }
  addText() { this.blocks(list => [...list, { id: this.nextId(), type: 'text', content: { type: 'doc', content: [] } }]); }
  addContent(row: ContentItemRow) {
    if (!row.publishedVersionNo) return;
    this.added.set({ ...this.added(), [row.id]: row.title });
    this.blocks(list => [...list, { id: this.nextId(), type: 'content', contentId: row.id, versionNo: row.publishedVersionNo! }]);
  }
  setText(i: number, content: JsonDoc) { this.blocks(list => list.map((b, k) => k === i && b.type === 'text' ? { ...b, content } : b)); }
  move(i: number, by: number) { this.blocks(list => { const [x] = list.splice(i, 1); list.splice(i + by, 0, x); return list; }); }
  remove(i: number) { this.blocks(list => list.filter((_, k) => k !== i)); }
  search() {
    this.studio.items({ type: this.type, status: 'Published', search: this.query.trim() || null, pageSize: 30 }).pipe(takeUntilDestroyed(this.destroy))
      .subscribe({ next: p => this.results.set(p.items.filter(x => x.publishedVersionNo && !x.isRetired)), error: e => this.error.set(problemText(e)) });
  }
}
