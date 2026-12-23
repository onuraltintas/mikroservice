import { Component, ElementRef, OnDestroy, afterNextRender, input, output, signal, viewChild, ChangeDetectionStrategy } from '@angular/core';

type Ketcher = { getSmiles: () => Promise<string>; setMolecule: (structure: string) => Promise<void>; editor: { subscribe: (event: string, handler: () => void) => unknown } };
type Root = { render: (node: unknown) => void; unmount: () => void };

/** Ketcher's styles, copied to /vendor/ketcher at build time and linked when the drawing editor first opens. */
function ensureKetcherStyles() {
  if (document.getElementById('ketcher-styles')) return;
  const link = document.createElement('link');
  link.id = 'ketcher-styles'; link.rel = 'stylesheet'; link.href = new URL('vendor/ketcher/index.css', document.baseURI).href;
  document.head.appendChild(link);
}

/** The module's own exports, or a CommonJS module's exports from under `default`. */
export function commonJs<T extends object>(module: T): T {
  const inner = (module as { default?: unknown }).default;
  return inner && typeof inner === 'object' && Object.keys(module).every(key => key === 'default' || key === '__esModule') ? inner as T : module;
}

/**
 * ADR-002 F1: Ketcher, the molecule drawing editor (Apache-2.0), with its chemistry engine (Indigo) running in the browser.
 * It is a React application: React, Ketcher and Indigo load only when an author opens the drawing editor. The drawing is
 * given back as SMILES, the form the answer is stored in.
 */
@Component({
  selector: 'app-ketcher-editor', standalone: true,
  template: `<div class="ke">
    @if (state() === 'loading') { <p role="status">Çizim düzenleyicisi yükleniyor… (ilk açılışta biraz sürebilir)</p> }
    @if (state() === 'failed') { <p role="alert">Çizim düzenleyicisi açılamadı. Molekülü SMILES olarak yazabilirsiniz.</p> }
    <div #host class="host" [class.hidden]="state() === 'failed'"></div>
  </div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.host{height:28rem;border:1px solid var(--ui-brand-soft);border-radius:.4rem;overflow:hidden;position:relative}.hidden{display:none}`]
})
export class KetcherEditorComponent implements OnDestroy {
  readonly smiles = input('');
  readonly changed = output<string>();
  readonly state = signal<'loading' | 'ready' | 'failed'>('loading');
  private readonly host = viewChild.required<ElementRef<HTMLElement>>('host');
  private root?: Root;
  private ketcher?: Ketcher;

  constructor() {
    afterNextRender(async () => {
      try {
        const g = globalThis as { process?: { env: Record<string, string> } };
        g.process ??= { env: {} }; g.process.env ??= {};
        ensureKetcherStyles();
        // React and react-dom are CommonJS: in the production bundle their exports sit under `default` (the browser test of
        // 09.12.2026 found createRoot missing); the ES modules come as they are.
        const [reactModule, domModule, ketcherReact, standalone] = await Promise.all([
          import('react'), import('react-dom/client'), import('ketcher-react'), import('ketcher-standalone')
        ]);
        const react = commonJs(reactModule); const dom = commonJs(domModule);
        const provider = new standalone.StandaloneStructServiceProvider();
        this.root = dom.createRoot(this.host().nativeElement) as Root;
        this.root.render(react.createElement(ketcherReact.Editor as never, {
          staticResourcesUrl: '', structServiceProvider: provider, errorHandler: () => undefined, disableMacromoleculesEditor: true,
          onInit: async (ketcher: Ketcher) => {
            this.ketcher = ketcher;
            // Ketcher's own code reads window.ketcher (its paste message); its standalone app sets it the same way.
            (globalThis as { ketcher?: Ketcher }).ketcher = ketcher;
            if (this.smiles()) { try { await ketcher.setMolecule(this.smiles()); } catch { /* an unreadable start leaves an empty canvas */ } }
            ketcher.editor.subscribe('change', async () => { try { this.changed.emit(await ketcher.getSmiles()); } catch { /* mid-edit */ } });
            this.state.set('ready');
          }
        } as never));
      } catch (error) {
        console.error('Ketcher could not start', error);
        this.state.set('failed');
      }
    });
  }

  ngOnDestroy() {
    this.root?.unmount();
    const g = globalThis as { ketcher?: Ketcher };
    if (g.ketcher === this.ketcher) delete g.ketcher;
  }
}
