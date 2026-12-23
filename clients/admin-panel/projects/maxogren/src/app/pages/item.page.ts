import { Component, DestroyRef, ElementRef, computed, effect, inject, input, signal, viewChild, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { RouterLink } from '@angular/router';
import { RichViewComponent } from '../../../../../src/app/features/content-studio/rich-view';
import { ItemDelivery, LearningApi, MediaLink, Note, REPORT_REASONS, TeacherAnswerCheck } from '../learning-api';
import { QuestionPlayerComponent, Responses } from '../question-player';
import { problem } from '../session';

/** Seconds counted between two study reports (the server counts at most five minutes of one). */
const REPORT_EVERY_MS = 30_000;

/**
 * İçerik: plays one item of a topic (video, audio, document, lesson page, HTML5 or H5P activity, flashcards) and keeps the
 * study record: where the video stopped, time spent, finished. Notes may carry the video's second.
 */
@Component({
  selector: 'mo-item', standalone: true, imports: [FormsModule, RouterLink, RichViewComponent, QuestionPlayerComponent],
  template: `@if (item(); as it) {
      <nav class="crumbs" aria-label="Konum"><a [routerLink]="['/konu', it.topicId]">Konuya dön</a></nav>
      <div class="row head"><h1>{{ it.content.title }}</h1><span class="spacer"></span>
        @if (!ogretmen()) { <button type="button" (click)="toggleFavorite()" [attr.aria-pressed]="!!favoriteId()">{{ favoriteId() ? 'Takipten çıkar' : 'Takibe al' }}</button> }
        <button type="button" class="ghost" (click)="reporting.set(!reporting())" [attr.aria-expanded]="reporting()">Bildir</button></div>
      @if (ogretmen()) { <p class="muted">Öğretmeninin hazırladığı içerik.</p> }
      @if (reporting()) {
        <form class="card report" (ngSubmit)="sendReport(it)" aria-labelledby="report-title">
          <h2 id="report-title">Bu içerikte bir sorun mu var?</h2>
          <label>Neden<select name="reason" [(ngModel)]="reportReason" required>
            <option value="" disabled>Seç</option>@for (r of reasons; track r) { <option [value]="r">{{ r }}</option> }</select></label>
          <label>Açıklama (isteğe bağlı)<textarea name="reportNote" rows="3" maxlength="1000" [(ngModel)]="reportNote"></textarea></label>
          <div class="row"><button type="submit" class="primary" [disabled]="!reportReason">Gönder</button>
            <button type="button" (click)="reporting.set(false)">Vazgeç</button></div>
        </form>
      }
      @if (reported()) { <p class="ok" role="status">Bildirimin editörlere ulaştı. Teşekkürler!</p> }
      @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
      <div class="layout">
        <div class="player card">
          @switch (it.content.type) {
            @case ('Video') {
              <video #video controls playsinline preload="metadata" [attr.poster]="poster()" (pause)="report(false)" (ended)="report(true)"
                (loadedmetadata)="resume()" aria-label="Konu anlatımı videosu">
                @for (c of captions(); track c.url) { <track kind="captions" [src]="c.url" [attr.srclang]="c.lang" [label]="c.label"> }
              </video>
              @if (chapters().length) { <ol class="chapters">@for (c of chapters(); track c.at) {
                <li><button type="button" class="ghost" (click)="seek(c.at)">{{ clock(c.at) }} · {{ c.title }}</button></li> }</ol> }
            }
            @case ('Audio') { <audio #audio controls preload="metadata" [src]="fileUrl()" (timeupdate)="onTime($event)" (loadedmetadata)="resume()" (pause)="report(false)" (ended)="report(true)" aria-label="Sesli anlatım"></audio> }
            @case ('Document') {
              @if (documentUrl(); as url) { <iframe class="doc" [src]="url" title="Belge"></iframe> } @else { <p class="muted" role="status">Belge yükleniyor…</p> }
            }
            @case ('Html5Activity') { @if (sandboxUrl(); as url) { <iframe class="activity" [src]="url" sandbox="allow-scripts" title="Etkileşimli etkinlik"></iframe> } }
            @case ('H5P') { @if (sandboxUrl(); as url) { <iframe class="activity" [src]="url" sandbox="allow-scripts" title="Etkileşimli etkinlik"></iframe> } }
            @case ('Question') {
              <div class="reading">
                <mo-question [value]="body()" [responses]="answers()" key="tq" [resolve]="resolver" [readonly]="!!grade()" (changed)="answers.set($event); check.set(null)" />
                @if (ogretmen()) {
                  @if (grade(); as g) {
                    <div class="ok" role="status" data-testid="answer-grade"><strong>Öğretmenin değerlendirdi: %{{ g.gradePercent }}</strong>
                      @if (g.gradeNote) { <p>{{ g.gradeNote }}</p> }</div>
                  } @else {
                    <div class="row actions"><button type="button" class="primary" [disabled]="checking() || !answered()" (click)="checkAnswer(it)">{{ manual() ? 'Cevabımı öğretmenime gönder' : 'Cevabımı kontrol et' }}</button></div>
                    @if (check(); as c) {
                      <p role="status" [class.ok]="c.correct || c.needsManual" [class.alert]="!c.correct && !c.needsManual" data-testid="answer-check">
                        {{ c.needsManual ? 'Cevabın öğretmenine gitti. Değerlendirince bildirim alırsın; o zamana kadar değiştirip yeniden gönderebilirsin.' : c.correct ? 'Doğru!' : 'Olmadı. Bir daha düşün ve yeniden dene.' }}</p>
                    }
                  }
                }
              </div>
            }
            @case ('Lesson') {
              <div class="reading">
                @if (body()['objectives']) { <div class="objectives"><h2>Bu derste</h2><app-rich-view [doc]="body()['objectives']" [resolve]="resolver" /></div> }
                @for (b of blocks(); track b.id) {
                  @if (b.type === 'text') { <app-rich-view [doc]="b.content" [resolve]="resolver" /> }
                  @else { <p class="muted">Bu bölümdeki içeriği konu sayfasında bulabilirsin.</p> }
                }
              </div>
            }
            @case ('Game') {
              @if (cards().length) {
                <div class="flash" role="group" aria-label="Kartlar">
                  <button type="button" class="card flip" (click)="flipped.set(!flipped())" [attr.aria-label]="flipped() ? 'Kartın ön yüzünü göster' : 'Kartın arka yüzünü göster'">
                    {{ flipped() ? cards()[card()].back : cards()[card()].front }}</button>
                  <div class="row"><button type="button" (click)="nextCard(-1)" [disabled]="card() === 0">Önceki</button>
                    <span class="muted">{{ card() + 1 }} / {{ cards().length }}</span>
                    <button type="button" (click)="nextCard(1)" [disabled]="card() === cards().length - 1">Sonraki</button></div>
                </div>
              } @else { <p class="muted">Bu oyun maxöğren'de yakında oynanabilecek.</p> }
            }
            @default { <p class="muted">Bu içerik türü burada henüz gösterilemiyor.</p> }
          }
          @if (body()['description']) { <div class="reading description"><app-rich-view [doc]="body()['description']" [resolve]="resolver" /></div> }
          <div class="row actions">
            @if (!ogretmen() && it.content.type !== 'Video' && it.content.type !== 'Audio') {
              <button type="button" class="primary" (click)="report(true)" [disabled]="completed()">{{ completed() ? 'Bitirdin' : 'Bitirdim' }}</button>
            } @else if (completed()) { <span class="chip done">Bitirdin</span> }
            <span class="spacer"></span>
            @if (!ogretmen()) {
            <span class="muted" id="rate-label">Bu içeriği puanla</span>
            <div class="stars" role="radiogroup" aria-labelledby="rate-label">
              @for (n of [1, 2, 3, 4, 5]; track n) {
                <button type="button" class="ghost star" role="radio" [attr.aria-checked]="stars() === n" [attr.aria-label]="n + ' yıldız'"
                  [class.on]="stars() >= n" (click)="rate(n)">★</button>
              }
            </div>
            }
          </div>
        </div>
        @if (!ogretmen()) {
        <aside class="card notes" aria-labelledby="notes-title">
          <h2 id="notes-title">Notlarım</h2>
          <form (ngSubmit)="addNote()" class="note-form">
            <label>Not<textarea name="note" rows="3" maxlength="2000" [(ngModel)]="noteText"></textarea></label>
            <div class="row"><button type="submit" [disabled]="!noteText.trim()">Not ekle</button>
              @if (it.content.type === 'Video' || it.content.type === 'Audio') { <span class="muted">{{ clock(currentSecond()) }} anına</span> }</div>
          </form>
          <ul class="note-list">
            @for (n of notes(); track n.id) {
              <li>@if (n.atSeconds !== null) { <button type="button" class="ghost" (click)="seek(n.atSeconds!)">{{ clock(n.atSeconds!) }}</button> }
                <span>{{ n.text }}</span><button type="button" class="ghost" (click)="removeNote(n)" aria-label="Notu sil">Sil</button></li>
            } @empty { <li class="muted">Henüz notun yok.</li> }
          </ul>
        </aside>
        }
      </div>
    } @else if (error()) { <p class="alert" role="alert">{{ error() }}</p> } @else { <p class="muted" role="status">İçerik yükleniyor…</p> }`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.head h1{margin:0}.layout{display:grid;gap:16px;grid-template-columns:minmax(0,1fr) 320px;align-items:start;margin-top:16px}
    @media (max-width:900px){.layout{grid-template-columns:1fr}}
    video,audio{width:100%;border-radius:var(--ds-radius-control);background:#000}audio{background:transparent}
    .doc{width:100%;height:75vh;border:0;border-radius:var(--ds-radius-control)}.activity{width:100%;aspect-ratio:16/9;border:0;border-radius:var(--ds-radius-control)}
    .chapters{display:flex;flex-wrap:wrap;gap:4px;padding:0;list-style:none}.actions{margin-top:16px}.description{margin-top:16px}
    .report{display:grid;gap:10px;margin-top:12px;max-width:560px}
    .star{font-size:22px;color:var(--ds-field);padding:4px 8px;min-width:44px}.star.on{color:var(--ds-accent)}
    .notes h2{margin-top:0}.note-list{list-style:none;padding:0;margin:12px 0 0;display:grid;gap:8px}.note-list li{display:flex;gap:8px;align-items:baseline;flex-wrap:wrap}
    .note-list li span{flex:1}.flash{display:grid;gap:12px;justify-items:center}.flip{min-height:180px;width:min(100%,460px);font-size:22px;justify-content:center}`]
})
export class ItemPage {
  private readonly api = inject(LearningApi);
  private readonly sanitizer = inject(DomSanitizer);
  private readonly destroyRef = inject(DestroyRef);
  readonly id = input.required<string>();
  /** ADR-004 L4.3: ?ogretmen=<topic>: an item a teacher wrote for the topic (no study record, notes or rating). */
  readonly ogretmen = input<string | undefined>();
  readonly item = signal<ItemDelivery | null>(null);
  readonly reporting = signal(false);
  /** A teacher's question: the student's answer and what the server said about it. */
  readonly answers = signal<Responses>({});
  readonly check = signal<TeacherAnswerCheck | null>(null);
  readonly checking = signal(false);
  readonly answered = computed(() => Object.keys(this.answers()).length > 0);
  /** An open-ended question: the answer goes to the teacher instead of being checked. */
  readonly manual = computed(() => ((this.body()['parts'] as { interaction?: { type?: string } }[] | undefined) ?? []).some(part => part.interaction?.type === 'essay'));
  /** The teacher's grade of the student's open-ended answer; the answer is closed once it is there. */
  readonly grade = computed(() => { const mine = this.item()?.answer; return mine?.gradedAt ? mine : null; });
  readonly reported = signal(false);
  readonly reasons = REPORT_REASONS;
  reportReason = ''; reportNote = '';
  readonly error = signal('');
  readonly notes = signal<Note[]>([]);
  readonly stars = signal(0);
  readonly completed = signal(false);
  readonly favoriteId = signal<string | null>(null);
  readonly documentUrl = signal<SafeResourceUrl | null>(null);
  readonly currentSecond = signal(0);
  readonly card = signal(0);
  readonly flipped = signal(false);
  noteText = '';
  private readonly video = viewChild<ElementRef<HTMLVideoElement>>('video');
  private readonly audio = viewChild<ElementRef<HTMLAudioElement>>('audio');
  private resumeAt: number | null = null;
  private lastReport = Date.now();
  private timer?: ReturnType<typeof setInterval>;
  private hls?: { destroy: () => void };
  private objectUrl: string | null = null;

  readonly body = computed(() => (this.item()?.content.body ?? {}) as Record<string, unknown>);
  readonly links = computed(() => new Map((this.item()?.media ?? []).map(link => [link.assetId, link])));
  readonly blocks = computed(() => (this.body()['blocks'] as { id: string; type: string; content?: unknown }[] | undefined) ?? []);
  readonly chapters = computed(() => (this.body()['chapters'] as { at: number; title: string }[] | undefined) ?? []);
  readonly cards = computed(() => (this.body()['template'] === 'flashcards' ? (this.body()['cards'] as { front: string; back: string }[] | undefined) : null) ?? []);
  readonly captions = computed(() => ((this.body()['captions'] as { lang: string; label: string; assetId: string }[] | undefined) ?? [])
    .map(c => ({ ...c, url: this.links().get(c.assetId)?.url })).filter(c => !!c.url));
  readonly poster = computed(() => this.link(((this.body()['poster'] as { assetId?: string } | undefined)?.assetId))?.url ?? null);
  readonly fileUrl = computed(() => this.link(this.body()['assetId'] as string | undefined)?.url ?? '');
  readonly sandboxUrl = computed(() => {
    const url = this.link(this.body()['assetId'] as string | undefined)?.url;
    return url ? this.sanitizer.bypassSecurityTrustResourceUrl(url) : null;
  });
  readonly resolver = (assetId: string) => {
    const url = this.links().get(assetId)?.url;
    return url ? Promise.resolve(url) : Promise.reject(new Error('missing'));
  };

  constructor() {
    effect(() => this.load(this.id()));
    effect(() => {
      const element = this.video()?.nativeElement;
      const link = this.link(this.body()['assetId'] as string | undefined);
      if (element && link) void this.attachVideo(element, link);
    });
    effect(() => {
      const it = this.item();
      if (it?.content.type === 'Document' && this.fileUrl()) void this.loadDocument(this.fileUrl());
    });
    this.timer = setInterval(() => { if (this.playing()) this.report(false); }, REPORT_EVERY_MS);
    this.destroyRef.onDestroy(() => {
      clearInterval(this.timer);
      this.report(false);
      this.hls?.destroy();
      if (this.objectUrl) URL.revokeObjectURL(this.objectUrl);
    });
  }

  onTime(event: Event): void { this.currentSecond.set((event.target as HTMLMediaElement).currentTime); }

  clock(seconds: number): string {
    const s = Math.max(0, Math.floor(seconds));
    return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
  }

  seek(seconds: number): void {
    const element = this.media();
    if (element) { element.currentTime = seconds; void element.play().catch(() => undefined); }
  }

  resume(): void {
    const element = this.media();
    if (element && this.resumeAt && this.resumeAt > 5 && (!element.duration || this.resumeAt < element.duration - 5)) element.currentTime = this.resumeAt;
  }

  /** Reports time spent since the last report, the position, and whether the student finished. */
  checkAnswer(it: ItemDelivery): void {
    const topic = this.ogretmen();
    if (!topic) return;
    this.checking.set(true); this.error.set('');
    this.api.checkTeacherAnswer(topic, it.content.contentId, this.answers()).subscribe({
      next: c => { this.checking.set(false); this.check.set(c); },
      error: e => { this.checking.set(false); this.error.set(problem(e, 'Cevabın kontrol edilemedi.')); }
    });
  }

  sendReport(it: ItemDelivery): void {
    this.api.reportContent(it.content.contentId, it.content.versionNo, this.reportReason, this.reportNote.trim()).subscribe({
      next: () => { this.reporting.set(false); this.reported.set(true); this.reportReason = ''; this.reportNote = ''; },
      error: e => this.error.set(problem(e, 'Bildirim gönderilemedi.'))
    });
  }

  report(completed: boolean): void {
    if (this.ogretmen()) return;
    const it = this.item();
    if (!it) return;
    const element = this.media();
    const position = element ? Math.floor(element.currentTime) : null;
    const nearEnd = !!element && element.duration > 0 && element.currentTime >= element.duration * 0.9;
    const finish = completed || nearEnd;
    const spent = Math.min(300, Math.round((Date.now() - this.lastReport) / 1000));
    this.lastReport = Date.now();
    if (!finish && spent < 5 && position === null) return;
    this.api.study(it.itemId, position, spent, finish).subscribe({
      next: record => { if (record.completedAt) this.completed.set(true); },
      error: () => undefined
    });
  }

  addNote(): void {
    const it = this.item(); const text = this.noteText.trim();
    if (!it || !text) return;
    const timed = it.content.type === 'Video' || it.content.type === 'Audio';
    this.api.addNote(it.itemId, text, timed ? Math.floor(this.currentSecond()) : null).subscribe({
      next: note => { this.notes.update(list => [...list, note].sort((a, b) => (a.atSeconds ?? 1e9) - (b.atSeconds ?? 1e9))); this.noteText = ''; },
      error: e => this.error.set(problem(e, 'Not eklenemedi.'))
    });
  }

  removeNote(note: Note): void {
    this.api.removeNote(note.id).subscribe({ next: () => this.notes.update(list => list.filter(n => n.id !== note.id)), error: e => this.error.set(problem(e)) });
  }

  rate(stars: number): void {
    const it = this.item();
    if (it) this.api.rate(it.itemId, stars).subscribe({ next: () => this.stars.set(stars), error: e => this.error.set(problem(e)) });
  }

  toggleFavorite(): void {
    const current = this.favoriteId();
    if (current) this.api.removeFavorite(current).subscribe({ next: () => this.favoriteId.set(null), error: e => this.error.set(problem(e)) });
    else this.api.addFavorite('Item', this.id()).subscribe({ next: f => this.favoriteId.set(f.id), error: e => this.error.set(problem(e)) });
  }

  nextCard(step: number): void { this.card.update(i => Math.min(Math.max(0, i + step), this.cards().length - 1)); this.flipped.set(false); }

  private load(id: string): void {
    this.item.set(null); this.error.set(''); this.completed.set(false); this.documentUrl.set(null); this.card.set(0);
    this.answers.set({}); this.check.set(null);
    this.lastReport = Date.now();
    const teacherTopic = this.ogretmen();
    if (teacherTopic) {
      this.api.teacherItem(teacherTopic, id).subscribe({ next: it => {
        this.item.set(it);
        // What the student answered before comes back with how it was scored.
        if (it.answer) { this.answers.set((it.answer.response.parts ?? {}) as Responses); this.check.set({ score: 0, max: 0, needsManual: it.answer.needsManual, correct: it.answer.correct }); }
      }, error: e => this.error.set(problem(e, 'İçerik açılamadı.')) });
      return;
    }
    this.api.item(id).subscribe({
      next: it => {
        this.item.set(it);
        this.report(false);
        this.api.topicProgress(it.topicId).subscribe({ next: p => {
          const record = p.items.find(row => row.itemId === id);
          this.resumeAt = record?.positionSeconds ?? null;
          this.completed.set(!!record?.completedAt);
          this.resume();
        }, error: () => undefined });
        this.api.notes({ itemId: id }).subscribe({ next: notes => this.notes.set(notes), error: () => undefined });
        this.api.favorites().subscribe({ next: list => this.favoriteId.set(list.find(f => f.kind === 'Item' && f.targetId === id)?.id ?? null), error: () => undefined });
      },
      error: e => this.error.set(problem(e, 'İçerik açılamadı.'))
    });
  }

  private link(assetId: string | undefined): MediaLink | undefined { return assetId ? this.links().get(assetId) : undefined; }

  private media(): HTMLMediaElement | null { return this.video()?.nativeElement ?? this.audio()?.nativeElement ?? null; }

  private playing(): boolean { const element = this.media(); return !!element && !element.paused; }

  private async attachVideo(element: HTMLVideoElement, link: MediaLink): Promise<void> {
    element.ontimeupdate = () => this.currentSecond.set(element.currentTime);
    this.hls?.destroy(); this.hls = undefined;
    if (link.kind !== 'hls' || element.canPlayType('application/vnd.apple.mpegurl')) { element.src = link.url; return; }
    const Hls = (await import('hls.js')).default;
    if (!Hls.isSupported()) { this.error.set('Bu tarayıcı videoyu oynatamıyor. Güncel bir tarayıcı dene.'); return; }
    const hls = new Hls();
    hls.loadSource(link.url);
    hls.attachMedia(element);
    this.hls = hls;
  }

  private async loadDocument(url: string): Promise<void> {
    try {
      const response = await fetch(url);
      if (!response.ok) throw new Error();
      const blob = await response.blob();
      if (this.objectUrl) URL.revokeObjectURL(this.objectUrl);
      this.objectUrl = URL.createObjectURL(blob);
      this.documentUrl.set(this.sanitizer.bypassSecurityTrustResourceUrl(this.objectUrl));
    } catch { this.error.set('Belge yüklenemedi. Sayfayı yenileyip yeniden dene.'); }
  }
}
