import { Component, DestroyRef, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ContentItemPage, ContentLibrary, ContentMe, ContentStatus, ContentStudioService, STATUS_LABELS } from './content-studio.service';
import { StudioSettingsComponent } from './studio-settings';
import { STUDIO_STYLES, problemText } from './studio-ui';
import { DIFFICULTY_LABELS } from './curriculum-stages';

const TYPE_LABELS: Record<string, string> = { Question: 'Soru', Stimulus: 'Ortak metin', AssessmentForm: 'Test / deneme', Video: 'Video', Audio: 'Ses',
  Document: 'PDF', Lesson: 'Ders sayfası', Html5Activity: 'HTML5 etkinlik', H5P: 'H5P', Game: 'Oyun' };

/** ADR-002 F1: İçerik Stüdyosu's question list. The filters stay in the address so a list can be shared or come back to. */
@Component({
  selector: 'app-content-items', standalone: true, imports: [FormsModule, RouterLink, DatePipe, StudioSettingsComponent],
  template: `<section class="studio" aria-labelledby="items-title">
    <header class="top">
      <div><h2 id="items-title">İçerik Stüdyosu</h2>
        <p class="muted lead">Soruları, testleri ve etkinlikleri burada yazar, inceler ve yayımlarsınız.</p></div>
      <span class="spacer"></span>
      @if (me()?.canAuthor) {
        <div class="acts">
          <a class="button" routerLink="/dashboard/icerik/ice-aktar">Excel'den aktar</a>
          @if (me()?.canManageLibraries) { <a class="button" routerLink="/dashboard/icerik/sablonlar">Şablonlar</a> }
          <details class="more" #more><summary class="button">Yeni içerik <span aria-hidden="true">▾</span></summary>
            <div class="menu" role="menu" aria-label="Yeni içerik türleri">
              @for (n of newKinds; track n.label) {
                <a role="menuitem" routerLink="/dashboard/icerik/yeni" [queryParams]="n.tur ? { tur: n.tur } : {}" [attr.data-tone]="n.tone" (click)="more.open = false">
                  <span class="ico" aria-hidden="true">{{ n.icon }}</span><span><strong>{{ n.label }}</strong><small>{{ n.hint }}</small></span></a>
              }
            </div></details>
          <a class="button primary" routerLink="/dashboard/icerik/yeni">+ Yeni soru</a>
        </div>
      }
    </header>
    @if (me()?.canManageLibraries) { <app-studio-settings /> }
    <nav class="types" aria-label="İçerik türü">
      @for (t of typeTabs; track t[0]) {
        <button type="button" class="type" [attr.aria-pressed]="filters.type === t[0]" (click)="filters.type = t[0]; search()">{{ t[1] }}</button>
      }
    </nav>
    <form class="card filters" role="search" (ngSubmit)="search()">
      <label class="q">Ara<span class="search"><input name="q" type="search" [(ngModel)]="filters.search" placeholder="Başlıkta ara ve Enter’a basın"></span></label>
      <label>Kütüphane<select name="lib" [(ngModel)]="filters.libraryId" (ngModelChange)="search()"><option [ngValue]="null">Hepsi</option>
        @for (l of libraries(); track l.id) { <option [ngValue]="l.id">{{ l.name }}</option> }</select></label>
      <label>Durum<select name="status" [(ngModel)]="filters.status" (ngModelChange)="search()"><option [ngValue]="null">Hepsi</option>
        @for (s of statuses; track s[0]) { <option [ngValue]="s[0]">{{ s[1] }}</option> }</select></label>
      <label>Sınıf<select name="grade" [(ngModel)]="filters.grade" (ngModelChange)="search()"><option [ngValue]="null">Hepsi</option>
        @for (g of grades; track g) { <option [ngValue]="g">{{ g }}. sınıf</option> }</select></label>
      <label>Zorluk<select name="difficulty" [(ngModel)]="filters.difficulty" (ngModelChange)="search()"><option [ngValue]="null">Hepsi</option>
        @for (d of difficulties; track $index) { <option [ngValue]="$index + 1">{{ $index + 1 }} · {{ d }}</option> }</select></label>
      <div class="fbtns"><button type="submit" class="primary">Ara</button>
        @if (filtered()) { <button type="button" class="quiet" (click)="clear()">Temizle</button> }</div>
    </form>
    @if (error()) { <p role="alert">{{ error() }}</p> }
    @if (loading()) { <p role="status">Yükleniyor…</p> }
    @if (page(); as p) {
      <div class="card">
        <p class="muted count" aria-live="polite">{{ p.total }} içerik{{ p.total > p.items.length ? ', ' + ((p.page - 1) * p.pageSize + 1) + '–' + ((p.page - 1) * p.pageSize + p.items.length) + ' gösteriliyor' : '' }}</p>
        @if (p.items.length) {
          <div class="scroll"><table>
            <thead><tr><th scope="col">Başlık</th><th scope="col">Tür</th><th scope="col">Durum</th><th scope="col">Ders · konu</th>
              <th scope="col">Kazanım</th><th scope="col">Zorluk</th><th scope="col">Güncellendi</th></tr></thead>
            <tbody>@for (i of p.items; track i.id) {
              <tr>
                <td><a [routerLink]="['/dashboard/icerik', i.id]">{{ i.title }}</a><br><small>Sürüm {{ i.latestVersionNo }}{{ i.publishedVersionNo ? ' · yayında: ' + i.publishedVersionNo : '' }}</small></td>
                <td>{{ typeLabel(i.type) }}</td>
                <td><span class="badge" [class]="'badge ' + i.latestStatus">{{ statusLabel(i.latestStatus) }}</span></td>
                <td>{{ i.lessonName ?? '—' }}@if (i.topicPath) { <br><small>{{ i.topicPath }}</small> }</td>
                <td>{{ i.primaryOutcomeCode ?? '—' }}</td>
                <td>@if (i.difficulty) { <span class="diff" [attr.data-level]="i.difficulty" [title]="difficulties[i.difficulty - 1]"><i></i><i></i><i></i><i></i><i></i><span class="sr-only">{{ i.difficulty }} · {{ difficulties[i.difficulty - 1] }}</span></span> } @else { — }</td>
                <td class="num">{{ (i.updatedAt ?? i.createdAt) | date: 'dd.MM.yyyy HH:mm' }}</td>
              </tr>
            }</tbody>
          </table></div>
          @if (pages() > 1) { <nav class="row" aria-label="Sayfalar">
            <button type="button" (click)="go(p.page - 1)" [disabled]="p.page <= 1">Önceki</button>
            <span>Sayfa {{ p.page }} / {{ pages() }}</span>
            <button type="button" (click)="go(p.page + 1)" [disabled]="p.page >= pages()">Sonraki</button>
          </nav> }
        } @else {
          <div class="empty"><span class="ico" aria-hidden="true">✎</span>
            <p><strong>{{ filtered() ? 'Bu süzgeçlere uyan içerik yok.' : 'Henüz içerik yok.' }}</strong><br>
              <span class="muted">{{ filtered() ? 'Süzgeçleri gevşetin ya da temizleyin.' : 'İlk soruyu yazarak ya da Excel’den aktararak başlayın.' }}</span></p>
            @if (filtered()) { <button type="button" (click)="clear()">Süzgeçleri temizle</button> }
            @else if (me()?.canAuthor) { <div class="row"><a class="button primary" routerLink="/dashboard/icerik/yeni">İlk soruyu yaz</a><a class="button" routerLink="/dashboard/icerik/ice-aktar">Excel'den aktar</a></div> }
          </div>
        }
      </div>
    }
  </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [STUDIO_STYLES + `
    .top{display:flex;flex-wrap:wrap;gap:.75rem 1rem;align-items:flex-start}.lead{margin:.25rem 0 0}.acts{display:flex;flex-wrap:wrap;gap:.5rem;align-items:center}
    .types{display:flex;gap:.35rem;overflow-x:auto;padding:.3rem;border-radius:12px;background:var(--ds-soft);width:max-content;max-width:100%}
    .type{min-height:40px;border:0;border-radius:9px;background:transparent;font-weight:500;white-space:nowrap}
    .type:hover:not(:disabled){transform:none;box-shadow:none}
    .type[aria-pressed=true]{background:var(--ds-surface);box-shadow:var(--ds-shadow);font-weight:700}
    .filters{display:grid;grid-template-columns:minmax(14rem,2fr) repeat(4,minmax(9rem,1fr)) auto;gap:.75rem;align-items:end}
    @media (max-width: 1100px){.filters{grid-template-columns:repeat(auto-fit,minmax(11rem,1fr))}.filters .q{grid-column:1/-1}}
    .fbtns{display:flex;gap:.4rem}
    .search{position:relative;display:block}.search input{width:100%;padding-left:2.4rem!important}
    .search::before{content:'';position:absolute;left:.85rem;top:50%;width:.7rem;height:.7rem;border:2px solid var(--ds-muted);border-radius:999px;transform:translateY(-60%)}
    .search::after{content:'';position:absolute;left:1.55rem;top:58%;width:.4rem;height:2px;background:var(--ds-muted);transform:rotate(45deg)}
    .scroll{overflow-x:auto}
    td a{color:var(--ds-text);font-weight:600;text-decoration:none}td a:hover{text-decoration:underline}
    .diff{display:inline-flex;gap:3px;align-items:center}.diff i{width:6px;height:14px;border-radius:3px;background:var(--ds-line)}
    .diff[data-level='1'] i:nth-child(-n+1),.diff[data-level='2'] i:nth-child(-n+2){background:var(--ds-success)}
    .diff[data-level='3'] i:nth-child(-n+3){background:var(--ds-warning)}
    .diff[data-level='4'] i:nth-child(-n+4),.diff[data-level='5'] i:nth-child(-n+5){background:var(--ds-danger)}
    .empty{display:grid;justify-items:center;text-align:center;gap:.6rem;padding:2rem 1rem}.empty p{margin:0}
    .empty .ico{display:grid;place-items:center;width:3rem;height:3rem;border-radius:999px;background:var(--ds-warning-soft);color:var(--ds-warning);font-size:1.3rem}
    .more{position:relative}.more summary{list-style:none}.more summary::-webkit-details-marker{display:none}
    .more .menu{position:absolute;right:0;top:calc(100% + .4rem);z-index:5;display:grid;grid-template-columns:repeat(2,minmax(13rem,1fr));gap:.25rem;padding:.5rem;
      background:var(--ds-surface);border-radius:14px;box-shadow:var(--ds-shadow-hover,var(--ui-shadow-lg));min-width:28rem}
    @media (max-width: 640px){.more .menu{grid-template-columns:1fr;min-width:16rem}}
    .menu a{--tone:var(--ds-muted);--tone-soft:var(--ds-soft);display:flex;gap:.6rem;align-items:center;padding:.55rem .65rem;border-radius:10px;color:var(--ds-text);text-decoration:none;min-height:44px}
    .menu a:hover,.menu a:focus-visible{background:var(--ds-soft)}
    .menu a[data-tone=info]{--tone:var(--ds-info);--tone-soft:var(--ds-info-soft)}.menu a[data-tone=violet]{--tone:var(--ds-violet);--tone-soft:var(--ds-violet-soft)}
    .menu a[data-tone=success]{--tone:var(--ds-success);--tone-soft:var(--ds-success-soft)}.menu a[data-tone=orange]{--tone:var(--ds-orange);--tone-soft:var(--ds-orange-soft)}
    .menu a[data-tone=honey]{--tone:var(--ds-warning);--tone-soft:var(--ds-warning-soft)}
    .menu .ico{display:grid;place-items:center;width:2.2rem;height:2.2rem;border-radius:10px;background:var(--tone-soft);color:var(--tone);font-weight:700;flex:none}
    .menu strong{display:block;font-size:.9rem}.menu small{display:block}
  `]
})
export class ContentItemsPage implements OnInit {
  private readonly studio = inject(ContentStudioService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  readonly me = signal<ContentMe | null>(null);
  readonly libraries = signal<ContentLibrary[]>([]);
  readonly page = signal<ContentItemPage | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly statuses = Object.entries(STATUS_LABELS);
  readonly grades = Array.from({ length: 12 }, (_, i) => i + 1);
  readonly difficulties = DIFFICULTY_LABELS;
  readonly typeTabs: [string, string][] = [['Question', 'Sorular'], ['Stimulus', 'Ortak metinler'], ['AssessmentForm', 'Testler'], ['Video', 'Videolar'],
    ['Audio', 'Ses'], ['Document', 'PDF'], ['Lesson', 'Ders sayfaları'], ['Html5Activity', 'HTML5'], ['H5P', 'H5P'], ['Game', 'Oyunlar']];
  readonly newKinds = [
    { label: 'Soru', hint: 'Çoktan seçmeliden çizime', icon: '?', tone: 'info', tur: '' },
    { label: 'Test ya da deneme', hint: 'Sorulardan kurulur', icon: '≡', tone: 'violet', tur: 'test' },
    { label: 'Ortak metin', hint: 'Birden çok sorunun metni', icon: '¶', tone: 'honey', tur: 'ortak-metin' },
    { label: 'Ders sayfası', hint: 'Anlatım ve örnekler', icon: '▤', tone: 'success', tur: 'ders-sayfasi' },
    { label: 'Video', hint: 'MP4, otomatik HLS', icon: '▶', tone: 'orange', tur: 'video' },
    { label: 'Ses / podcast', hint: 'MP3, M4A', icon: '♪', tone: 'orange', tur: 'ses' },
    { label: 'PDF belge', hint: 'Korumalı görüntüleyici', icon: 'P', tone: 'neutral', tur: 'belge' },
    { label: 'H5P etkinliği', hint: 'Ayrı adreste çalışır', icon: 'H', tone: 'violet', tur: 'h5p' },
    { label: 'HTML5 etkinliği', hint: 'index.html olan ZIP', icon: '<>', tone: 'info', tur: 'html5' },
    { label: 'Oyun', hint: 'Şablondan', icon: '★', tone: 'success', tur: 'oyun' }
  ];
  filters: { search: string; type: string; libraryId: string | null; status: ContentStatus | null; grade: number | null; difficulty: number | null; page: number } =
    { search: '', type: 'Question', libraryId: null, status: null, grade: null, difficulty: null, page: 1 };

  ngOnInit() {
    this.studio.me().pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: x => this.me.set(x), error: () => undefined });
    this.studio.libraries().pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: x => this.libraries.set(x), error: () => undefined });
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroy)).subscribe(q => {
      const num = (k: string) => q.get(k) && Number.isFinite(+q.get(k)!) ? +q.get(k)! : null;
      this.filters = { search: q.get('q') ?? '', type: ['Stimulus', 'AssessmentForm', 'Video', 'Audio', 'Document', 'Lesson', 'Html5Activity', 'H5P', 'Game'].includes(q.get('type') ?? '') ? q.get('type')! : 'Question', libraryId: q.get('library'), status: q.get('status') as ContentStatus | null, grade: num('grade'),
        difficulty: num('difficulty'), page: Math.max(1, num('page') ?? 1) };
      this.load();
    });
  }

  filtered() { const f = this.filters; return !!(f.search || f.libraryId || f.status || f.grade || f.difficulty); }
  pages() { const p = this.page(); return p ? Math.max(1, Math.ceil(p.total / p.pageSize)) : 1; }
  typeLabel(type: string) { return TYPE_LABELS[type] ?? type; }
  statusLabel(status: ContentStatus) { return STATUS_LABELS[status] ?? status; }
  search() { this.navigate({ ...this.filters, page: 1 }); }
  clear() { this.navigate({ search: '', type: this.filters.type, libraryId: null, status: null, grade: null, difficulty: null, page: 1 }); }
  go(page: number) { this.navigate({ ...this.filters, page }); }

  private navigate(f: typeof this.filters) {
    this.router.navigate([], { relativeTo: this.route, queryParams: { q: f.search || null, type: f.type !== 'Question' ? f.type : null, library: f.libraryId, status: f.status, grade: f.grade,
      difficulty: f.difficulty, page: f.page > 1 ? f.page : null } });
  }

  private load() {
    const f = this.filters;
    this.loading.set(true); this.error.set('');
    this.studio.items({ search: f.search || null, libraryId: f.libraryId, status: f.status, grade: f.grade, difficulty: f.difficulty, type: f.type,
      page: f.page, pageSize: 50 }).pipe(takeUntilDestroyed(this.destroy))
      .subscribe({ next: p => { this.page.set(p); this.loading.set(false); }, error: e => { this.error.set(problemText(e)); this.loading.set(false); } });
  }
}
