import { Component, ElementRef, ViewEncapsulation, afterNextRender, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { DomSanitizer, SafeHtml } from '@angular/platform-browser';
import katex from 'katex';
import 'katex/contrib/mhchem';

// The read-only side of the rich text (no editor), so the student apps render documents without loading the editor.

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

/**
 * The same document as read-only HTML for previews (KaTeX for formulas). Every text is escaped; only KaTeX's own markup is
 * inserted as is.
 */
@Component({
  selector: 'app-rich-view', standalone: true, encapsulation: ViewEncapsulation.None,
  template: `<div class="rv" [innerHTML]="html()"></div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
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
