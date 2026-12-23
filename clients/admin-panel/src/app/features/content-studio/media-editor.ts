import { Component, DestroyRef, ElementRef, OnDestroy, computed, effect, inject, input, output, signal, untracked, viewChild, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom } from 'rxjs';
import { DomSanitizer } from '@angular/platform-browser';
import { AuthService } from '../../core/auth/auth.service';
import { ContentStudioService, JsonDoc, MediaJob } from './content-studio.service';
import { AssetResolver, RichTextComponent } from './rich-text';
import { problemText } from './studio-ui';

export type MediaKind = 'Video' | 'Audio' | 'Document';
type Chapter = { at: number; title: string };
type Caption = { lang: string; label?: string; assetId: string };
export type MediaBody = { assetId?: string; poster?: { assetId: string; alt: string }; captions?: Caption[]; chapters?: Chapter[];
  description?: JsonDoc; transcript?: JsonDoc };

const ACCEPT: Record<MediaKind, string> = { Video: 'video/mp4', Audio: 'audio/mpeg,audio/mp4,.mp3,.m4a', Document: 'application/pdf' };

/** "1:05" ↔ 65 seconds. */
export function toSeconds(text: string): number | null {
  const parts = text.trim().split(':').map(Number);
  if (!parts.length || parts.some(x => !Number.isFinite(x) || x < 0)) return null;
  return parts.reduce((sum, x) => sum * 60 + x, 0);
}
export function clock(seconds: number) {
  const s = Math.floor(seconds % 60), m = Math.floor(seconds / 60) % 60, h = Math.floor(seconds / 3600);
  return (h ? `${h}:${String(m).padStart(2, '0')}` : String(m)) + ':' + String(s).padStart(2, '0');
}

/**
 * ADR-002 F3: video (HLS made by the content worker, played with hls.js), podcast/audio and PDF documents: the file, its
 * description, chapters, captions (video) and transcript.
 */
@Component({
  selector: 'app-media-editor', standalone: true, imports: [FormsModule, RichTextComponent],
  template: `@let b = value();
  <div class="me">
    <div class="card">
      <div class="row"><h3>{{ kind() === 'Video' ? 'Video' : kind() === 'Audio' ? 'Ses' : 'PDF belge' }}</h3><span class="spacer"></span>
        <label class="upload">{{ b.assetId ? 'Dosyayı değiştir' : 'Dosya yükle' }}<input type="file" [accept]="accept()" (change)="upload($event, 'main')" [disabled]="busy()"></label></div>
      @if (busy()) { <p role="status">Yükleniyor… büyük dosyalarda birkaç dakika sürebilir.</p> }
      @if (error()) { <p role="alert">{{ error() }}</p> }
      @if (!b.assetId) { <p class="muted">{{ kind() === 'Video' ? 'MP4 video (en çok 4 GB). Yüklenince içerik işçisi HLS sürümlerini hazırlar.' : kind() === 'Audio' ? 'MP3 ya da M4A ses (en çok 200 MB).' : 'PDF (en çok 50 MB).' }}</p> }
      @if (kind() === 'Video' && b.assetId) {
        @if (job(); as j) {
          <p [attr.role]="j.status === 'Failed' ? 'alert' : 'status'">{{ jobText(j) }}
            @if (j.status === 'Failed') { <button type="button" (click)="retry()">Yeniden dene</button> }</p>
        }
        <video #player class="player" controls playsinline [hidden]="job()?.status !== 'Done'" aria-label="Video önizlemesi"></video>
      }
      @if (kind() !== 'Video' && fileUrl()) {
        @if (kind() === 'Audio') { <audio controls [src]="fileUrl()" aria-label="Ses önizlemesi"></audio> }
        @else { <iframe class="pdf" [src]="safePdf()" title="PDF önizlemesi"></iframe> }
      }
    </div>
    @if (kind() === 'Video') {
      <div class="card"><h3>Kapak görseli ve altyazılar</h3>
        <div class="row"><label class="upload">{{ b.poster ? 'Kapağı değiştir' : 'Kapak görseli' }}<input type="file" accept="image/png,image/jpeg,image/webp" (change)="upload($event, 'poster')"></label>
          @if (b.poster) { <label class="grow">Kapağın alternatif metni<input [ngModel]="b.poster.alt" (ngModelChange)="patch({ poster: { assetId: b.poster.assetId, alt: $event } })"></label> }</div>
        @for (c of b.captions ?? []; track $index; let i = $index) {
          <div class="row"><label>Dil<input maxlength="10" [ngModel]="c.lang" (ngModelChange)="setCaption(i, { lang: $event })"></label>
            <label class="grow">Etiket<input maxlength="40" [ngModel]="c.label" (ngModelChange)="setCaption(i, { label: $event })"></label>
            <button type="button" (click)="removeCaption(i)" aria-label="Altyazıyı kaldır">✕</button></div>
        }
        <label class="upload">Altyazı ekle (WebVTT)<input type="file" accept=".vtt,text/vtt" (change)="upload($event, 'caption')"></label>
      </div>
    }
    @if (kind() !== 'Document') {
      <div class="card"><h3>Bölümler</h3>
        @for (c of b.chapters ?? []; track $index; let i = $index) {
          <div class="row"><label>Başlangıç<input [ngModel]="clock(c.at)" (change)="setChapterTime(i, $any($event.target).value)" placeholder="0:00" aria-label="Başlangıç (dk:sn)"></label>
            <label class="grow">Ad<input maxlength="120" [ngModel]="c.title" (ngModelChange)="setChapter(i, { title: $event })"></label>
            @if (kind() === 'Video') { <button type="button" (click)="seek(c.at)">Git</button> }
            <button type="button" (click)="removeChapter(i)" aria-label="Bölümü kaldır">✕</button></div>
        }
        <button type="button" (click)="addChapter()">Bölüm ekle{{ kind() === 'Video' ? ' (oynatıcının anından)' : '' }}</button>
      </div>
    }
    <div class="card"><h3>Açıklama</h3><app-rich-text label="Açıklama" [compact]="true" [value]="b.description" [resolve]="resolve()" (changed)="patch({ description: $event })" /></div>
    @if (kind() !== 'Document') {
      <div class="card"><h3>Döküm (metin hâli)</h3><p class="muted">İşitme engelli öğrenciler ve arama için konuşmanın yazılı hâli.</p>
        <app-rich-text label="Döküm" [value]="b.transcript" [resolve]="resolve()" (changed)="patch({ transcript: $event })" /></div>
    }
  </div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.me{display:grid;gap:.75rem}.card{padding:1rem;border:1px solid var(--ui-brand-soft);border-radius:.75rem;display:grid;gap:.5rem}
    .row{display:flex;flex-wrap:wrap;gap:.5rem;align-items:end}.grow{flex:1;min-width:12rem}.spacer{flex:1}label{display:grid;gap:.25rem}h3{margin:0}
    input,button{font:inherit;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.4rem .6rem;min-height:40px;box-sizing:border-box;background:transparent;color:inherit}
    button{cursor:pointer}.upload{display:inline-flex;align-items:center;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.4rem .7rem;cursor:pointer;min-height:40px}
    .upload input{position:absolute;opacity:0;width:1px;height:1px}.upload:focus-within{outline:2px solid var(--ui-brand)}
    .player{width:100%;max-height:60vh;background:#000;border-radius:.4rem}.pdf{width:100%;height:70vh;border:1px solid var(--ui-brand-soft)}audio{width:100%}
    .muted{color:var(--ui-text-muted)}[role=alert]{color:var(--ui-danger)}`]
})
export class MediaEditorComponent implements OnDestroy {
  private readonly studio = inject(ContentStudioService);
  private readonly auth = inject(AuthService);
  private readonly destroy = inject(DestroyRef);
  private readonly sanitizer = inject(DomSanitizer);
  readonly kind = input.required<MediaKind>();
  readonly value = input.required<MediaBody>();
  readonly libraryId = input.required<string>();
  readonly resolve = input<AssetResolver>(() => Promise.reject());
  readonly changed = output<MediaBody>();
  readonly busy = signal(false);
  readonly error = signal('');
  readonly job = signal<MediaJob | null>(null);
  readonly fileUrl = signal<string | null>(null);
  readonly accept = computed(() => ACCEPT[this.kind()]);
  readonly safePdf = computed(() => this.fileUrl() ? this.sanitizer.bypassSecurityTrustResourceUrl(this.fileUrl()!) : null);
  readonly clock = clock;
  private readonly player = viewChild<ElementRef<HTMLVideoElement>>('player');
  private hls?: { destroy: () => void };
  private poll?: ReturnType<typeof setTimeout>;
  private loadedAsset = '';

  constructor() {
    effect(() => {
      const asset = this.value().assetId; const kind = this.kind();
      untracked(() => { if (asset && asset !== this.loadedAsset) { this.loadedAsset = asset; this.load(kind, asset); } });
    });
  }

  patch(change: Partial<MediaBody>) { this.changed.emit({ ...this.value(), ...change }); }
  setCaption(i: number, change: Partial<Caption>) { this.patch({ captions: (this.value().captions ?? []).map((c, k) => k === i ? { ...c, ...change } : c) }); }
  removeCaption(i: number) { const list = (this.value().captions ?? []).filter((_, k) => k !== i); this.patch({ captions: list.length ? list : undefined }); }
  private chapters() { return this.value().chapters ?? []; }
  setChapter(i: number, change: Partial<Chapter>) { this.patch({ chapters: this.chapters().map((c, k) => k === i ? { ...c, ...change } : c) }); }
  setChapterTime(i: number, text: string) {
    const at = toSeconds(text);
    if (at === null) { this.error.set('Başlangıcı dk:sn biçiminde yazın (ör. 1:05).'); return; }
    this.patch({ chapters: this.chapters().map((c, k) => k === i ? { ...c, at } : c).sort((a, b) => a.at - b.at) });
  }
  addChapter() {
    const at = Math.floor(this.player()?.nativeElement.currentTime ?? 0);
    const used = new Set(this.chapters().map(c => c.at)); let t = at; while (used.has(t)) t++;
    this.patch({ chapters: [...this.chapters(), { at: t, title: '' }].sort((a, b) => a.at - b.at) });
  }
  removeChapter(i: number) { const list = this.chapters().filter((_, k) => k !== i); this.patch({ chapters: list.length ? list : undefined }); }
  seek(at: number) { const v = this.player()?.nativeElement; if (v) { v.currentTime = at; void v.play?.(); } }

  jobText(j: MediaJob) {
    switch (j.status) {
      case 'Queued': return j.attempts ? `Yeniden denenecek (${j.attempts}. deneme yarıda kaldı: ${j.error ?? ''}).` : 'Video sırada; içerik işçisi HLS sürümlerini hazırlayacak.';
      case 'Running': return 'Video işleniyor…';
      case 'Done': return `Hazır: ${j.renditions.join(', ')}${j.durationSeconds ? ' · ' + clock(j.durationSeconds) : ''}.`;
      default: return `Video işlenemedi: ${j.error ?? 'bilinmeyen hata'}.`;
    }
  }

  async upload(event: Event, slot: 'main' | 'poster' | 'caption') {
    const input = event.target as HTMLInputElement; const file = input.files?.[0]; input.value = '';
    if (!file) return;
    this.busy.set(true); this.error.set('');
    try {
      const asset = await firstValueFrom(this.studio.upload(this.libraryId(), file));
      if (slot === 'main') { this.job.set(null); this.patch({ assetId: asset.id }); }
      else if (slot === 'poster') this.patch({ poster: { assetId: asset.id, alt: this.value().poster?.alt ?? '' } });
      else {
        const captions = this.value().captions ?? [];
        const lang = captions.some(c => c.lang === 'tr') ? 'en' : 'tr';
        this.patch({ captions: [...captions, { lang, label: lang === 'tr' ? 'Türkçe' : 'English', assetId: asset.id }] });
      }
    } catch (e) { this.error.set(problemText(e, 'Dosya yüklenemedi.')); } finally { this.busy.set(false); }
  }

  retry() {
    const asset = this.value().assetId; if (!asset) return;
    this.studio.retryMedia(asset).pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: j => { this.job.set(j); this.watch(asset); }, error: e => this.error.set(problemText(e)) });
  }

  private load(kind: MediaKind, asset: string) {
    clearTimeout(this.poll); this.hls?.destroy(); this.hls = undefined; this.fileUrl.set(null);
    if (kind === 'Video') this.watch(asset);
    else this.studio.assetUrl(asset).pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: url => this.fileUrl.set(url), error: () => this.error.set('Dosya okunamadı.') });
  }

  /** Asks the worker's state every 5 seconds until the video is ready or has failed, then starts the player. */
  private watch(asset: string) {
    clearTimeout(this.poll);
    this.studio.mediaJob(asset).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: j => {
        this.job.set(j);
        if (j.status === 'Done') void this.play(asset);
        else if (j.status !== 'Failed' && asset === this.value().assetId) this.poll = setTimeout(() => this.watch(asset), 5000);
      },
      error: () => this.error.set('Videonun işlenme durumu okunamadı.')
    });
  }

  private async play(asset: string) {
    const video = this.player()?.nativeElement; if (!video) return;
    const url = new URL(this.studio.hlsUrl(asset), document.baseURI).href;
    const Hls = (await import('hls.js')).default;
    if (!Hls.isSupported()) { this.error.set('Bu tarayıcı videoyu oynatamıyor (Media Source desteği yok).'); return; }
    this.hls?.destroy();
    // Every playlist and segment request carries the session's token, as the studio's other calls do.
    const hls = new Hls({ xhrSetup: (xhr: XMLHttpRequest) => { const token = this.auth.getToken(); if (token) xhr.setRequestHeader('Authorization', `Bearer ${token}`); } });
    hls.loadSource(url); hls.attachMedia(video);
    this.hls = hls;
  }

  ngOnDestroy() { clearTimeout(this.poll); this.hls?.destroy(); }
}
