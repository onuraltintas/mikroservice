import { Component, ElementRef, OnDestroy, ViewEncapsulation, afterNextRender, effect, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { DomSanitizer, SafeHtml } from '@angular/platform-browser';
import { Editor, Node, mergeAttributes } from '@tiptap/core';
import StarterKit from '@tiptap/starter-kit';
import Subscript from '@tiptap/extension-subscript';
import Superscript from '@tiptap/extension-superscript';
import Highlight from '@tiptap/extension-highlight';
import { TableKit } from '@tiptap/extension-table';
import Mathematics from '@tiptap/extension-mathematics';
import katex from 'katex';
import 'katex/contrib/mhchem';
import { JsonDoc } from './content-studio.service';

/**
 * KaTeX's styles and fonts are copied to /vendor/katex at build time and linked only when the studio first shows a formula,
 * so the rest of the panel does not load them.
 */
export function ensureKatexStyles() {
  if (typeof document === 'undefined' || document.getElementById('katex-styles')) return;
  const link = document.createElement('link');
  link.id = 'katex-styles'; link.rel = 'stylesheet'; link.href = new URL('vendor/katex/katex.min.css', document.baseURI).href;
  document.head.appendChild(link);
}

/** Resolves an asset id to an address an img tag can show (the studio's object URLs). */
export type AssetResolver = (assetId: string) => Promise<string>;

declare module '@tiptap/core' {
  interface Commands<ReturnType> { premiseList: { togglePremiseList: () => ReturnType } }
}

/** I, II, III statements of a "premise" question (öncül listesi): a list the server knows as premiseList. */
const PremiseList = Node.create({
  name: 'premiseList', group: 'block list', content: 'listItem+',
  parseHTML: () => [{ tag: 'ol[data-premise]' }],
  renderHTML: ({ HTMLAttributes }) => ['ol', mergeAttributes(HTMLAttributes, { 'data-premise': '', class: 'premise-list' }), 0],
  addCommands() {
    return { togglePremiseList: () => ({ commands }) => commands.toggleList(this.name, 'listItem') };
  }
});

/** A gap in the text (attrs.id): the part's interaction says what goes in it. */
const Gap = Node.create({
  name: 'gap', group: 'inline', inline: true, atom: true,
  addAttributes: () => ({ id: { default: null } }),
  parseHTML: () => [{ tag: 'span[data-gap]', getAttrs: el => ({ id: (el as HTMLElement).dataset['gap'] }) }],
  renderHTML: ({ HTMLAttributes }) => ['span', { 'data-gap': HTMLAttributes['id'], class: 'gap-chip', 'aria-label': `Boşluk ${HTMLAttributes['id']}` }, `[${HTMLAttributes['id']}]`]
});

/** A word or sentence the student can mark (attrs.id, attrs.text). */
const Hottext = Node.create({
  name: 'hottext', group: 'inline', inline: true, atom: true,
  addAttributes: () => ({ id: { default: null }, text: { default: '' } }),
  parseHTML: () => [{ tag: 'span[data-hottext]', getAttrs: el => ({ id: (el as HTMLElement).dataset['hottext'], text: el.textContent ?? '' }) }],
  renderHTML: ({ HTMLAttributes }) => ['span', { 'data-hottext': HTMLAttributes['id'], class: 'hottext-chip', title: `İşaretlenebilir: ${HTMLAttributes['id']}` }, HTMLAttributes['text']]
});

/** The gap and hottext ids of a document, in reading order. */
export function slotsOf(node: unknown, kind: 'gap' | 'hottext', into: { id: string; text?: string }[] = []) {
  if (node && typeof node === 'object') {
    const n = node as { type?: string; attrs?: Record<string, unknown>; content?: unknown[] };
    if (n.type === kind && typeof n.attrs?.['id'] === 'string') into.push({ id: n.attrs['id'] as string, text: n.attrs['text'] as string | undefined });
    for (const child of n.content ?? []) slotsOf(child, kind, into);
  }
  return into;
}

/** An uploaded image (attrs.assetId, alt, width %): the bytes are the content service's, shown through the resolver. */
export function assetImage(resolve: AssetResolver) {
  return Node.create({
    name: 'image', group: 'block', atom: true, draggable: true,
    addAttributes: () => ({ assetId: { default: null }, alt: { default: '' }, width: { default: 100 } }),
    parseHTML: () => [{ tag: 'figure[data-asset-id]', getAttrs: el => ({ assetId: (el as HTMLElement).dataset['assetId'], alt: (el as HTMLElement).dataset['alt'] ?? '' }) }],
    renderHTML: ({ HTMLAttributes }) => ['figure', { 'data-asset-id': HTMLAttributes['assetId'], 'data-alt': HTMLAttributes['alt'] }],
    addNodeView: () => ({ node }) => {
      const figure = document.createElement('figure'); figure.className = 'studio-image';
      const img = document.createElement('img'); img.alt = node.attrs['alt'] ?? ''; img.style.width = `${node.attrs['width'] ?? 100}%`;
      const caption = document.createElement('figcaption'); caption.textContent = node.attrs['alt'] ? `Alternatif metin: ${node.attrs['alt']}` : 'Alternatif metin yazılmamış';
      figure.append(img, caption);
      if (node.attrs['assetId']) resolve(node.attrs['assetId']).then(url => img.src = url).catch(() => caption.textContent = 'Görsel yüklenemedi');
      return { dom: figure };
    }
  });
}

/** The extensions the server's rich text accepts (RichText.cs): nothing else can be typed or pasted in. */
export function richTextExtensions(resolve: AssetResolver) {
  return [
    StarterKit.configure({ code: false, codeBlock: false, strike: false, link: false, heading: { levels: [3, 4] } }),
    Subscript, Superscript, Highlight, TableKit.configure({ table: { resizable: false } }), PremiseList, Gap, Hottext, assetImage(resolve),
    Mathematics.configure({ katexOptions: { throwOnError: false } })
  ];
}

/**
 * ADR-002 F1: the rich text editor of stems, choices, solutions and contexts (Tiptap; KaTeX with mhchem for formulas).
 * Emits the document as the server stores it.
 */
@Component({
  selector: 'app-rich-text', standalone: true, encapsulation: ViewEncapsulation.None,
  template: `<div class="rt" [class.compact]="compact()">
    <div class="rt-bar" role="toolbar" [attr.aria-label]="label() + ' biçim araçları'">
      <button type="button" (click)="run('toggleBold')" [class.on]="is('bold')" aria-label="Kalın" title="Kalın"><b>K</b></button>
      <button type="button" (click)="run('toggleItalic')" [class.on]="is('italic')" aria-label="İtalik" title="İtalik"><i>İ</i></button>
      <button type="button" (click)="run('toggleUnderline')" [class.on]="is('underline')" aria-label="Altı çizili" title="Altı çizili"><u>A</u></button>
      <button type="button" (click)="run('toggleSuperscript')" aria-label="Üst simge" title="Üst simge">x²</button>
      <button type="button" (click)="run('toggleSubscript')" aria-label="Alt simge" title="Alt simge">x₂</button>
      <button type="button" (click)="run('toggleHighlight')" aria-label="Vurgula" title="Vurgula">▮</button>
      @if (!compact()) {
        <button type="button" (click)="run('toggleBulletList')" aria-label="Madde listesi" title="Madde listesi">•</button>
        <button type="button" (click)="run('toggleOrderedList')" aria-label="Numaralı liste" title="Numaralı liste">1.</button>
        <button type="button" (click)="run('togglePremiseList')" aria-label="Öncül listesi (I, II, III)" title="Öncül listesi">I.</button>
        <button type="button" (click)="table()" aria-label="Tablo ekle" title="Tablo">▦</button>
      }
      <button type="button" (click)="math(false)" aria-label="Satır içi formül" title="Formül (LaTeX; kimya için \\ce{})">∑</button>
      @if (!compact()) { <button type="button" (click)="math(true)" aria-label="Formül bloğu" title="Formül bloğu">∑▭</button> }
      @if (imagePicker()) { <button type="button" (click)="image()" aria-label="Görsel ekle" title="Görsel">🖼</button> }
      @if (slotTools() === 'gap') { <button type="button" class="slot" (click)="gap()" title="İmlecin olduğu yere boşluk koyar">Boşluk ekle</button> }
      @if (slotTools() === 'hottext') { <button type="button" class="slot" (click)="hottext()" title="Seçili sözcüğü ya da cümleyi öğrencinin işaretleyebileceği yer yapar">Seçimi işaretlenebilir yap</button> }
    </div>
    <div #host class="rt-body" [attr.aria-label]="label()"></div>
  </div>`,
  styles: [`.rt{border:1px solid var(--ui-brand-soft);border-radius:.5rem;background:var(--ui-surface,#fff)}
    .rt-bar{display:flex;flex-wrap:wrap;gap:.15rem;padding:.25rem;border-bottom:1px solid var(--ui-brand-soft)}
    .rt-bar button{min-width:36px;min-height:36px;border:0;background:transparent;border-radius:.3rem;cursor:pointer;font:inherit}
    .rt-bar button.on,.rt-bar button:hover{background:var(--ui-brand-soft)}
    .rt-body .ProseMirror{min-height:5rem;padding:.6rem .75rem;outline:none}.rt.compact .rt-body .ProseMirror{min-height:2.4rem}
    .rt-body .ProseMirror:focus-visible{box-shadow:inset 0 0 0 2px var(--ui-brand)}
    .rt-body table{border-collapse:collapse}.rt-body td,.rt-body th{border:1px solid var(--ui-brand-soft);padding:.25rem .5rem;min-width:3rem}
    .rt-bar button.slot{border:1px solid var(--ui-brand);padding:0 .5rem}
    .gap-chip{display:inline-block;min-width:3rem;border-bottom:2px solid var(--ui-brand);text-align:center;font-size:.85rem;color:var(--ui-brand);margin:0 .15rem}
    .hottext-chip{background:var(--ui-brand-soft);border-radius:.25rem;padding:0 .15rem}
    .premise-list{list-style:upper-roman}.studio-image img{max-width:100%;display:block}.studio-image figcaption{font-size:.8rem;color:var(--ui-text-muted)}`]
})
export class RichTextComponent implements OnDestroy {
  readonly value = input<JsonDoc | null | undefined>(null);
  readonly label = input('Metin');
  readonly compact = input(false);
  readonly resolve = input<AssetResolver>(() => Promise.reject());
  /** Opens the asset picker; resolves with the chosen asset id and alternative text, or null. */
  readonly imagePicker = input<(() => Promise<{ assetId: string; alt: string } | null>) | null>(null);
  /** Shows the button that puts gaps in the text, or the one that marks hottext, when the answer type uses them. */
  readonly slotTools = input<'gap' | 'hottext' | null>(null);
  readonly changed = output<JsonDoc>();
  private readonly host = viewChild.required<ElementRef<HTMLElement>>('host');
  private editor?: Editor;
  private readonly tick = signal(0);
  private lastEmitted = '';

  constructor() {
    afterNextRender(() => {
      ensureKatexStyles();
      this.editor = new Editor({
        element: this.host().nativeElement, extensions: richTextExtensions(id => this.resolve()(id)),
        content: (this.value() as object) ?? { type: 'doc', content: [] },
        onUpdate: ({ editor }) => { const doc = editor.getJSON() as JsonDoc; this.lastEmitted = JSON.stringify(doc); this.changed.emit(doc); },
        onSelectionUpdate: () => this.tick.update(x => x + 1)
      });
    });
    effect(() => {
      const value = this.value();
      untracked(() => {
        if (!this.editor || JSON.stringify(value) === this.lastEmitted) return;
        this.editor.commands.setContent((value as object) ?? { type: 'doc', content: [] }, { emitUpdate: false });
      });
    });
  }

  is(mark: string) { this.tick(); return this.editor?.isActive(mark) ?? false; }

  run(command: string) {
    const chain = this.editor?.chain().focus() as unknown as Record<string, () => { run(): boolean }> | undefined;
    chain?.[command]?.().run();
  }

  table() { this.editor?.chain().focus().insertTable({ rows: 2, cols: 2, withHeaderRow: false }).run(); }

  math(block: boolean) {
    const latex = window.prompt(block ? 'Formül (LaTeX). Kimya için \\ce{H2O}, birim için \\pu{5 m/s}' : 'Satır içi formül (LaTeX)');
    if (!latex?.trim()) return;
    const chain = this.editor?.chain().focus();
    (block ? chain?.insertBlockMath({ latex }) : chain?.insertInlineMath({ latex }))?.run();
  }

  async image() {
    const picked = await this.imagePicker()?.();
    if (picked) this.editor?.chain().focus().insertContent({ type: 'image', attrs: { assetId: picked.assetId, alt: picked.alt, width: 100 } }).run();
  }

  /** The next free id of a kind (g1, g2… or h1, h2…). */
  private nextId(kind: 'gap' | 'hottext') {
    const used = new Set(slotsOf(this.editor?.getJSON(), kind).map(x => x.id));
    let n = 1; const prefix = kind === 'gap' ? 'g' : 'h';
    while (used.has(prefix + n)) n++;
    return prefix + n;
  }

  gap() { this.editor?.chain().focus().insertContent({ type: 'gap', attrs: { id: this.nextId('gap') } }).run(); }

  hottext() {
    const editor = this.editor; if (!editor) return;
    const { from, to } = editor.state.selection;
    const text = editor.state.doc.textBetween(from, to, ' ').trim();
    if (!text) { window.alert('Önce işaretlenebilir olacak sözcüğü ya da cümleyi seçin.'); return; }
    editor.chain().focus().insertContentAt({ from, to }, { type: 'hottext', attrs: { id: this.nextId('hottext'), text } }).run();
  }

  ngOnDestroy() { this.editor?.destroy(); }
}

/**
 * The same document as read-only HTML for previews (KaTeX for formulas). Every text is escaped; only KaTeX's own markup is
 * inserted as is.
 */
@Component({
  selector: 'app-rich-view', standalone: true, encapsulation: ViewEncapsulation.None,
  template: `<div class="rv" [innerHTML]="html()"></div>`,
  styles: [`.rv .premise-list{list-style:upper-roman}.rv img{max-width:100%}.rv table{border-collapse:collapse}.rv td,.rv th{border:1px solid var(--ui-brand-soft);padding:.25rem .5rem}
    .rv .gap{display:inline-block;min-width:4rem;border-bottom:2px solid var(--ui-brand);margin:0 .2rem}
    .rv .hottext{border-bottom:1px dotted var(--ui-brand);cursor:pointer}`]
})
export class RichViewComponent {
  private readonly sanitizer = inject(DomSanitizer);
  readonly doc = input<unknown>(null);
  readonly resolve = input<AssetResolver | null>(null);
  readonly html = signal<SafeHtml>('');
  private readonly host = inject(ElementRef<HTMLElement>);

  constructor() {
    afterNextRender(() => ensureKatexStyles());
    effect(() => {
      this.html.set(this.sanitizer.bypassSecurityTrustHtml(renderDoc(this.doc())));
      const resolve = this.resolve();
      queueMicrotask(() => {
        if (!resolve) return;
        for (const img of Array.from((this.host.nativeElement as HTMLElement).querySelectorAll('img[data-asset-id]')) as HTMLImageElement[])
          resolve(img.dataset['assetId']!).then(url => img.src = url).catch(() => img.alt = 'Görsel yüklenemedi');
      });
    });
  }
}

const escape = (text: unknown) => String(text ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]!);
const tex = (latex: unknown, display: boolean) => {
  try { return katex.renderToString(String(latex ?? ''), { throwOnError: false, displayMode: display }); } catch { return escape(latex); }
};

/** A rich text document (the server's node set) as HTML. */
export function renderDoc(node: unknown): string {
  if (!node || typeof node !== 'object') return '';
  const n = node as { type?: string; text?: string; attrs?: Record<string, unknown>; content?: unknown[]; marks?: { type: string }[] };
  const inner = () => (n.content ?? []).map(renderDoc).join('');
  switch (n.type) {
    case 'doc': return inner();
    case 'paragraph': return `<p>${inner()}</p>`;
    case 'heading': return `<h${n.attrs?.['level'] === 4 ? 4 : 3}>${inner()}</h${n.attrs?.['level'] === 4 ? 4 : 3}>`;
    case 'bulletList': return `<ul>${inner()}</ul>`;
    case 'orderedList': return `<ol>${inner()}</ol>`;
    case 'premiseList': return `<ol class="premise-list">${inner()}</ol>`;
    case 'listItem': return `<li>${inner()}</li>`;
    case 'blockquote': return `<blockquote>${inner()}</blockquote>`;
    case 'table': return `<table><tbody>${inner()}</tbody></table>`;
    case 'tableRow': return `<tr>${inner()}</tr>`;
    case 'tableCell': return `<td>${inner()}</td>`;
    case 'tableHeader': return `<th>${inner()}</th>`;
    case 'horizontalRule': return '<hr>';
    case 'hardBreak': return '<br>';
    case 'inlineMath': return tex(n.attrs?.['latex'], false);
    case 'blockMath': return `<div class="math-block">${tex(n.attrs?.['latex'], true)}</div>`;
    case 'image': return `<figure><img data-asset-id="${escape(n.attrs?.['assetId'])}" alt="${escape(n.attrs?.['alt'])}" style="width:${Number(n.attrs?.['width'] ?? 100)}%"></figure>`;
    case 'gap': return `<span class="gap" data-gap="${escape(n.attrs?.['id'])}" aria-label="Boşluk ${escape(n.attrs?.['id'])}"></span>`;
    case 'hottext': return `<span class="hottext" data-hottext="${escape(n.attrs?.['id'])}">${escape(n.attrs?.['text'])}</span>`;
    case 'graph': return `<figure class="graph">[Grafik: ${escape(n.attrs?.['alt'])}]</figure>`;
    case 'molecule': return `<figure class="molecule">[Molekül: ${escape(n.attrs?.['alt'])}]</figure>`;
    case 'audio': return `<p>[Ses: ${escape(n.attrs?.['alt'] ?? '')}]</p>`;
    case 'text': {
      let text = escape(n.text);
      for (const mark of n.marks ?? []) {
        const tag = ({ bold: 'strong', italic: 'em', underline: 'u', superscript: 'sup', subscript: 'sub', highlight: 'mark' } as Record<string, string>)[mark.type];
        if (tag) text = `<${tag}>${text}</${tag}>`;
      }
      return text;
    }
    default: return inner();
  }
}
