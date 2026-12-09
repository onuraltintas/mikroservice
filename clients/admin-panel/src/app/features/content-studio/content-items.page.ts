import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ContentItemPage, ContentLibrary, ContentMe, ContentStatus, ContentStudioService, STATUS_LABELS } from './content-studio.service';
import { STUDIO_STYLES, problemText } from './studio-ui';

const TYPE_LABELS: Record<string, string> = { Question: 'Soru', Stimulus: 'Ortak metin', AssessmentForm: 'Test / deneme', Video: 'Video', Audio: 'Ses',
  Document: 'PDF', Lesson: 'Ders sayfası', Html5Activity: 'HTML5 etkinlik', H5P: 'H5P', Game: 'Oyun' };

/** ADR-002 F1: İçerik Stüdyosu's question list. The filters stay in the address so a list can be shared or come back to. */
@Component({
  selector: 'app-content-items', standalone: true, imports: [FormsModule, RouterLink, DatePipe],
  template: `<section class="studio" aria-labelledby="items-title">
    <div class="row"><h2 id="items-title">İçerik Stüdyosu</h2><span class="spacer"></span>
      @if (me()?.canAuthor) {
        <a class="button" routerLink="/dashboard/icerik/ice-aktar">Excel'den aktar</a>
        @if (me()?.canManageLibraries) { <a class="button" routerLink="/dashboard/icerik/sablonlar">Şablonlar</a> }
        <details class="more"><summary class="button">Yeni içerik…</summary><div class="menu">
          <a routerLink="/dashboard/icerik/yeni" [queryParams]="{ tur: 'video' }">Video</a><a routerLink="/dashboard/icerik/yeni" [queryParams]="{ tur: 'ses' }">Ses / podcast</a>
          <a routerLink="/dashboard/icerik/yeni" [queryParams]="{ tur: 'belge' }">PDF belge</a><a routerLink="/dashboard/icerik/yeni" [queryParams]="{ tur: 'ders-sayfasi' }">Ders sayfası</a>
          <a routerLink="/dashboard/icerik/yeni" [queryParams]="{ tur: 'h5p' }">H5P etkinliği</a><a routerLink="/dashboard/icerik/yeni" [queryParams]="{ tur: 'html5' }">HTML5 etkinliği</a>
          <a routerLink="/dashboard/icerik/yeni" [queryParams]="{ tur: 'oyun' }">Oyun (şablon)</a></div></details>
        <a class="button" routerLink="/dashboard/icerik/yeni" [queryParams]="{ tur: 'test' }">Yeni test</a>
        <a class="button" routerLink="/dashboard/icerik/yeni" [queryParams]="{ tur: 'ortak-metin' }">Yeni ortak metin</a>
        <a class="button primary" routerLink="/dashboard/icerik/yeni">Yeni soru</a>
      }
    </div>
    <form class="card row" role="search" (ngSubmit)="search()">
      <label>Ara<input name="q" type="search" [(ngModel)]="filters.search" placeholder="Başlıkta ara"></label>
      <label>Kütüphane<select name="lib" [(ngModel)]="filters.libraryId"><option [ngValue]="null">Hepsi</option>
        @for (l of libraries(); track l.id) { <option [ngValue]="l.id">{{ l.name }}</option> }</select></label>
      <label>Tür<select name="type" [(ngModel)]="filters.type"><option value="Question">Sorular</option><option value="Stimulus">Ortak metinler</option><option value="AssessmentForm">Testler ve denemeler</option>
        <option value="Video">Videolar</option><option value="Audio">Ses ve podcast</option><option value="Document">PDF belgeler</option><option value="Lesson">Ders sayfaları</option>
        <option value="Html5Activity">HTML5 etkinlikleri</option><option value="H5P">H5P etkinlikleri</option><option value="Game">Oyunlar</option></select></label>
      <label>Durum<select name="status" [(ngModel)]="filters.status"><option [ngValue]="null">Hepsi</option>
        @for (s of statuses; track s[0]) { <option [ngValue]="s[0]">{{ s[1] }}</option> }</select></label>
      <label>Sınıf<select name="grade" [(ngModel)]="filters.grade"><option [ngValue]="null">Hepsi</option>
        @for (g of grades; track g) { <option [ngValue]="g">{{ g }}. sınıf</option> }</select></label>
      <label>Zorluk<select name="difficulty" [(ngModel)]="filters.difficulty"><option [ngValue]="null">Hepsi</option>
        @for (d of [1,2,3,4,5]; track d) { <option [ngValue]="d">{{ d }}</option> }</select></label>
      <button type="submit" class="primary">Listele</button>
      @if (filtered()) { <button type="button" (click)="clear()">Süzgeçleri temizle</button> }
    </form>
    @if (error()) { <p role="alert">{{ error() }}</p> }
    @if (loading()) { <p role="status">Yükleniyor…</p> }
    @if (page(); as p) {
      <div class="card">
        <p class="muted" role="status">{{ p.total }} içerik{{ p.total > p.items.length ? ', ' + ((p.page - 1) * p.pageSize + 1) + '–' + ((p.page - 1) * p.pageSize + p.items.length) + ' gösteriliyor' : '' }}</p>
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
                <td class="num">{{ i.difficulty ?? '—' }}</td>
                <td class="num">{{ (i.updatedAt ?? i.createdAt) | date: 'dd.MM.yyyy HH:mm' }}</td>
              </tr>
            }</tbody>
          </table></div>
          <nav class="row" aria-label="Sayfalar">
            <button type="button" (click)="go(p.page - 1)" [disabled]="p.page <= 1">Önceki</button>
            <span>Sayfa {{ p.page }} / {{ pages() }}</span>
            <button type="button" (click)="go(p.page + 1)" [disabled]="p.page >= pages()">Sonraki</button>
          </nav>
        } @else {
          <p>{{ filtered() ? 'Bu süzgeçlere uyan içerik yok.' : 'Henüz içerik yok.' }}
            @if (me()?.canAuthor && !filtered()) { <a routerLink="/dashboard/icerik/yeni">İlk soruyu yazın</a> ya da <a routerLink="/dashboard/icerik/ice-aktar">Excel'den aktarın</a>. }</p>
        }
      </div>
    }
  </section>`,
  styles: [STUDIO_STYLES + `.scroll{overflow-x:auto}.more{position:relative}.more summary{list-style:none}
    .more .menu{position:absolute;right:0;z-index:2;display:grid;background:var(--ui-surface,#fff);border:1px solid var(--ui-brand-soft);border-radius:.4rem;min-width:12rem}
    .more .menu a{padding:.6rem .8rem;color:inherit}.more .menu a:hover{background:var(--ui-brand-soft)}`]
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
