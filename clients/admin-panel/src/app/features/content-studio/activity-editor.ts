import { Component, DestroyRef, computed, effect, inject, input, output, signal, untracked, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom } from 'rxjs';
import { ContentStudioService, JsonDoc } from './content-studio.service';
import { AssetResolver, RichTextComponent } from './rich-text';
import { problemText } from './studio-ui';

export type ActivityBody = { assetId?: string; aspectRatio?: string; description?: JsonDoc };
type PackageInfo = { kind: 'Html5' | 'H5P'; entryFile: string; fileCount: number; totalBytes: number; mainLibrary: string | null; title: string | null };

/**
 * ADR-002 F4: an HTML5 activity (ZIP with index.html) or an H5P file. The package is unpacked by the content service and its
 * preview runs from the sandbox origin, in an iframe without same-origin rights, through a signed address that expires.
 */
@Component({
  selector: 'app-activity-editor', standalone: true, imports: [FormsModule, RichTextComponent],
  template: `@let b = value();
  <div class="ae">
    <div class="card">
      <div class="row"><h3>{{ kind() === 'H5P' ? 'H5P etkinliği' : 'HTML5 etkinliği' }}</h3><span class="spacer"></span>
        <label class="upload">{{ b.assetId ? 'Paketi değiştir' : 'Paket yükle' }}<input type="file" [accept]="kind() === 'H5P' ? '.h5p' : '.zip,application/zip'" (change)="upload($event)" [disabled]="busy()"></label></div>
      <p class="muted">{{ kind() === 'H5P' ? 'Lumi ya da başka bir H5P aracında hazırlanan .h5p dosyası (en çok 200 MB).' : 'Kökünde index.html olan ZIP (en çok 200 MB). Sunucu betiği, çalıştırılabilir dosya ya da paket dışına çıkan yol kabul edilmez.' }}</p>
      @if (busy()) { <p role="status">Yükleniyor ve paket denetleniyor…</p> }
      @if (error()) { <p role="alert">{{ error() }}</p> }
      @if (info(); as p) { <p>{{ p.title ?? (p.kind === 'H5P' ? 'H5P' : p.entryFile) }}{{ p.mainLibrary ? ' · ' + p.mainLibrary : '' }} · {{ p.fileCount }} dosya · {{ size(p.totalBytes) }}</p>
        @if (wrongKind()) { <p role="alert">Bu paket {{ p.kind === 'H5P' ? 'bir H5P dosyası' : 'bir HTML5 paketi' }}; içerik türüyle uyuşmuyor.</p> } }
      @if (kind() === 'Html5') {
        <label>En-boy oranı<select [ngModel]="b.aspectRatio ?? '16:9'" (ngModelChange)="patch({ aspectRatio: $event })">
          @for (r of ratios; track r) { <option [value]="r">{{ r }}</option> }</select></label>
      }
      @if (b.assetId) { <div class="row"><button type="button" (click)="preview()">{{ frame() ? 'Önizlemeyi yenile' : 'Önizle' }}</button>
        @if (frame()) { <button type="button" (click)="frame.set(null)">Önizlemeyi kapat</button> }</div> }
      @if (frame(); as url) {
        <div class="stage" [style.aspect-ratio]="ratio()"><iframe [src]="url" title="Etkinlik önizlemesi" sandbox="allow-scripts allow-popups allow-forms allow-modals"
          allow="fullscreen; autoplay" referrerpolicy="no-referrer"></iframe></div>
        <p class="muted">Etkinlik ayrı bir alan adından, panelin oturumuna erişemeyen bir çerçevede çalışır.</p>
      }
    </div>
    <div class="card"><h3>Açıklama</h3><app-rich-text label="Açıklama" [compact]="true" [value]="b.description" [resolve]="resolve()" (changed)="patch({ description: $event })" /></div>
  </div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.ae{display:grid;gap:.75rem}.card{padding:1rem;border:1px solid var(--ui-brand-soft);border-radius:.75rem;display:grid;gap:.5rem}h3{margin:0}
    .row{display:flex;flex-wrap:wrap;gap:.5rem;align-items:center}.spacer{flex:1}label{display:grid;gap:.25rem}
    select,button{font:inherit;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.4rem .6rem;min-height:40px;background:transparent;color:inherit;cursor:pointer}
    .upload{display:inline-flex;align-items:center;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.4rem .7rem;cursor:pointer;min-height:40px}
    .upload input{position:absolute;opacity:0;width:1px;height:1px}.upload:focus-within{outline:2px solid var(--ui-brand)}
    .stage{width:100%;max-height:75vh;border:1px solid var(--ui-brand-soft);border-radius:.4rem;overflow:hidden}.stage iframe{width:100%;height:100%;border:0}
    .muted{color:var(--ui-text-muted)}[role=alert]{color:var(--ui-danger)}`]
})
export class ActivityEditorComponent {
  private readonly studio = inject(ContentStudioService);
  private readonly sanitizer = inject(DomSanitizer);
  private readonly destroy = inject(DestroyRef);
  readonly kind = input.required<'Html5' | 'H5P'>();
  readonly value = input.required<ActivityBody>();
  readonly libraryId = input.required<string>();
  readonly resolve = input<AssetResolver>(() => Promise.reject());
  readonly changed = output<ActivityBody>();
  readonly info = signal<PackageInfo | null>(null);
  readonly frame = signal<SafeResourceUrl | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly ratios = ['16:9', '4:3', '1:1', '9:16'];
  readonly ratio = computed(() => this.kind() === 'H5P' ? '16 / 10' : (this.value().aspectRatio ?? '16:9').replace(':', ' / '));
  readonly wrongKind = computed(() => !!this.info() && this.info()!.kind !== this.kind());
  private loaded = '';

  constructor() {
    effect(() => {
      const asset = this.value().assetId;
      untracked(() => { if (asset && asset !== this.loaded) { this.loaded = asset; this.loadInfo(asset); } });
    });
  }

  patch(change: Partial<ActivityBody>) { this.changed.emit({ ...this.value(), ...change }); }
  size(bytes: number) { return bytes > 1024 * 1024 ? (bytes / 1024 / 1024).toFixed(1) + ' MB' : Math.ceil(bytes / 1024) + ' KB'; }

  async upload(event: Event) {
    const input = event.target as HTMLInputElement; const file = input.files?.[0]; input.value = '';
    if (!file) return;
    this.busy.set(true); this.error.set(''); this.frame.set(null);
    try { const asset = await firstValueFrom(this.studio.upload(this.libraryId(), file)); this.patch({ assetId: asset.id }); }
    catch (e) { this.error.set(problemText(e, 'Paket yüklenemedi.')); } finally { this.busy.set(false); }
  }

  preview() {
    const asset = this.value().assetId; if (!asset) return;
    this.studio.sandboxUrl(asset).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: r => this.frame.set(this.sanitizer.bypassSecurityTrustResourceUrl(r.url)), error: e => this.error.set(problemText(e, 'Önizleme adresi alınamadı.'))
    });
  }

  private loadInfo(asset: string) {
    this.info.set(null);
    this.studio.package(asset).pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: p => this.info.set(p), error: () => this.error.set('Bu dosya bir etkinlik paketi değil.') });
  }
}
