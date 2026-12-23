import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { environment } from '../../../environments/environment';
import { STUDIO_STYLES } from './studio-ui';

/** ADR-004 L4.3: a student's "Bildir" (learning-service). */
export interface ContentReportRow { id: string; contentId: string; versionNo: number; reason: string; note: string | null; status: string; createdAt: string; closedAt: string | null; resolution: string | null }
/** ADR-004 L4.1: a teacher or kurum item offered to the platform (content-service). */
export interface SuggestionRow { id: string; title: string; type: string; publishedVersionNo: number | null; ownerType: string; libraryName: string; suggestedAt: string }

interface Paged<T> { items: T[]; total: number; page: number; pageSize: number }
const REASONS = ['Hatalı bilgi', 'Yanlış cevap anahtarı', 'Uygunsuz içerik', 'Açılmıyor', 'Diğer'];
const TYPES: Record<string, string> = { Question: 'Soru', Lesson: 'Ders sayfası', Stimulus: 'Okuma metni', Video: 'Video', Document: 'Belge' };
const PAGE_SIZE = 20;

/**
 * ADR-004 L4.1–L4.3: the editors' queue, a page at a time. Reports are narrowed by reason and a part of the note (open
 * or closed ones); suggestions by owner, type and a part of the title or the library's name.
 * Students' reports about content (closed with a note once handled) and the teacher
 * and kurum items offered to the platform (opened in the studio, where an editor copies what the platform takes).
 */
@Component({
  selector: 'app-content-queue', standalone: true, imports: [FormsModule, RouterLink],
  template: `<section class="studio" aria-labelledby="q-title">
    <div class="row"><h2 id="q-title">İçerik kuyruğu</h2><span class="spacer"></span><a class="button" routerLink="/dashboard/icerik">İçerik Stüdyosu</a></div>
    <p class="muted">Öğrencilerin bildirdiği içerikler ve öğretmenlerin platforma önerdikleri burada.</p>
    @if (error()) { <p role="alert" class="error">{{ error() }}</p> }
    @if (message()) { <p role="status" class="ok">{{ message() }}</p> }

    <h3 id="q-reports">Öğrenci bildirimleri</h3>
    <form class="filters" role="search" aria-labelledby="q-reports" (ngSubmit)="loadReports(1)">
      <label>Gösterilen<select name="reportClosed" [ngModel]="closed()" (ngModelChange)="closed.set($event); loadReports(1)">
        <option [ngValue]="false">Açık bildirimler</option><option [ngValue]="true">Kapatılanlar</option></select></label>
      <label>Neden<select name="reportReason" [ngModel]="reason()" (ngModelChange)="reason.set($event); loadReports(1)">
        <option value="">Bütün nedenler</option>@for (r of reasons; track r) { <option [value]="r">{{ r }}</option> }</select></label>
      <label>Açıklamada ara<input type="search" name="reportSearch" maxlength="100" autocomplete="off" placeholder="Açıklamanın bir parçası" [ngModel]="reportSearch()" (ngModelChange)="reportSearch.set($event); later(reports1)"></label>
      @if (reportsFiltered()) { <button type="button" (click)="clearReports()">Süzgeçleri temizle</button> }
    </form>
    <table class="table"><thead><tr><th scope="col">İçerik</th><th scope="col">Neden</th><th scope="col">Açıklama</th><th scope="col">Tarih</th>
      <th scope="col">{{ closed() ? 'Ne yapıldı' : 'İşlem' }}</th></tr></thead><tbody>
      @for (r of reports(); track r.id) {
        <tr><td><a [routerLink]="['/dashboard/icerik', r.contentId]">Sürüm {{ r.versionNo }}</a></td><td>{{ r.reason }}</td><td>{{ r.note ?? '—' }}</td><td>{{ date(r.createdAt) }}</td>
          @if (closed()) { <td>{{ r.resolution ?? '—' }}@if (r.closedAt) { <br><small class="muted">{{ date(r.closedAt) }}</small> }</td> }
          @else {
            <td><label class="sr-only" [for]="'res-' + r.id">Ne yapıldı</label>
              <input [id]="'res-' + r.id" [name]="'res-' + r.id" maxlength="1000" placeholder="Ne yapıldı (isteğe bağlı)" [(ngModel)]="notes[r.id]">
              <button type="button" (click)="close(r)" [disabled]="busy()">Kapat</button></td>
          }</tr>
      } @empty { <tr><td colspan="5" class="muted">{{ reportsFiltered() ? 'Bu süzgeçlere uyan bildirim yok.' : closed() ? 'Kapatılmış bildirim yok.' : 'Açık bildirim yok.' }}</td></tr> }
    </tbody></table>
    @if (reportTotal()) {
      <nav class="pager" aria-label="Bildirim sayfaları">
        @if (pages(reportTotal()) > 1) { <button type="button" [disabled]="reportPage() <= 1" (click)="loadReports(reportPage() - 1)">Önceki</button> }
        <span role="status">{{ range(reportPage(), reportTotal()) }}</span>
        @if (pages(reportTotal()) > 1) { <button type="button" [disabled]="reportPage() >= pages(reportTotal())" (click)="loadReports(reportPage() + 1)">Sonraki</button> }
      </nav>
    }

    <h3 id="q-suggestions">Platforma önerilenler</h3>
    <form class="filters" role="search" aria-labelledby="q-suggestions" (ngSubmit)="loadSuggestions(1)">
      <label>Kimden<select name="suggestionOwner" [ngModel]="owner()" (ngModelChange)="owner.set($event); loadSuggestions(1)">
        <option value="">Öğretmen ve kurum</option><option value="Teacher">Öğretmen</option><option value="Institution">Kurum</option></select></label>
      <label>Tür<select name="suggestionType" [ngModel]="type()" (ngModelChange)="type.set($event); loadSuggestions(1)">
        <option value="">Bütün türler</option>@for (t of typeKeys; track t) { <option [value]="t">{{ typeName(t) }}</option> }</select></label>
      <label>Başlıkta ya da kütüphanede ara<input type="search" name="suggestionSearch" maxlength="100" autocomplete="off" placeholder="Adın bir parçası" [ngModel]="suggestionSearch()" (ngModelChange)="suggestionSearch.set($event); later(suggestions1)"></label>
      @if (suggestionsFiltered()) { <button type="button" (click)="clearSuggestions()">Süzgeçleri temizle</button> }
    </form>
    <table class="table"><thead><tr><th scope="col">İçerik</th><th scope="col">Tür</th><th scope="col">Kütüphane</th><th scope="col">Önerildiği gün</th></tr></thead><tbody>
      @for (s of suggestions(); track s.id) {
        <tr><td><a [routerLink]="['/dashboard/icerik', s.id]">{{ s.title }}</a></td><td>{{ typeName(s.type) }}</td>
          <td>{{ s.ownerType === 'Teacher' ? 'Öğretmen' : 'Kurum' }}: {{ s.libraryName }}</td><td>{{ date(s.suggestedAt) }}</td></tr>
      } @empty { <tr><td colspan="4" class="muted">{{ suggestionsFiltered() ? 'Bu süzgeçlere uyan öneri yok.' : 'Önerilen içerik yok.' }}</td></tr> }
    </tbody></table>
    @if (suggestionTotal()) {
      <nav class="pager" aria-label="Öneri sayfaları">
        @if (pages(suggestionTotal()) > 1) { <button type="button" [disabled]="suggestionPage() <= 1" (click)="loadSuggestions(suggestionPage() - 1)">Önceki</button> }
        <span role="status">{{ range(suggestionPage(), suggestionTotal()) }}</span>
        @if (pages(suggestionTotal()) > 1) { <button type="button" [disabled]="suggestionPage() >= pages(suggestionTotal())" (click)="loadSuggestions(suggestionPage() + 1)">Sonraki</button> }
      </nav>
    }
  </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [STUDIO_STYLES + `.table{width:100%;border-collapse:collapse}.table th,.table td{text-align:left;padding:.5rem;border-bottom:1px solid var(--ui-border);vertical-align:top}
    .table td input{min-width:12rem}.sr-only{position:absolute;width:1px;height:1px;overflow:hidden;clip:rect(0 0 0 0)}
    .filters{display:grid;gap:.75rem;grid-template-columns:repeat(auto-fit,minmax(12rem,1fr));align-items:end;margin-bottom:.5rem}.filters label{display:grid;gap:.25rem}
    .filters input,.filters select,.filters button,.pager button{min-height:44px}
    .pager{display:flex;flex-wrap:wrap;gap:.75rem;align-items:center;justify-content:flex-end;margin-top:.5rem}`]
})
export class ContentQueuePage implements OnInit {
  private readonly http = inject(HttpClient);
  private timer: ReturnType<typeof setTimeout> | undefined;
  readonly reasons = REASONS;
  readonly typeKeys = Object.keys(TYPES);
  readonly reports = signal<ContentReportRow[]>([]);
  readonly reportTotal = signal(0);
  readonly reportPage = signal(1);
  readonly closed = signal(false);
  readonly reason = signal('');
  readonly reportSearch = signal('');
  readonly reportsFiltered = computed(() => !!(this.reason() || this.reportSearch().trim()));
  readonly suggestions = signal<SuggestionRow[]>([]);
  readonly suggestionTotal = signal(0);
  readonly suggestionPage = signal(1);
  readonly owner = signal('');
  readonly type = signal('');
  readonly suggestionSearch = signal('');
  readonly suggestionsFiltered = computed(() => !!(this.owner() || this.type() || this.suggestionSearch().trim()));
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  notes: Record<string, string> = {};
  readonly reports1 = () => this.loadReports(1);
  readonly suggestions1 = () => this.loadSuggestions(1);

  ngOnInit(): void { this.loadReports(1); this.loadSuggestions(1); }

  date(value: string): string { return new Date(value).toLocaleString('tr-TR', { dateStyle: 'medium', timeStyle: 'short' }); }
  typeName(type: string): string { return TYPES[type] ?? type; }
  pages(total: number): number { return Math.max(1, Math.ceil(total / PAGE_SIZE)); }
  range(page: number, total: number): string {
    const pages = this.pages(total);
    return `${(page - 1) * PAGE_SIZE + 1}–${Math.min(total, page * PAGE_SIZE)} / ${total} kayıt` + (pages > 1 ? `, sayfa ${page} / ${pages}` : '');
  }
  /** Runs a search a moment after the editor stops typing. */
  later(action: () => void): void { clearTimeout(this.timer); this.timer = setTimeout(action, 300); }
  clearReports(): void { this.reason.set(''); this.reportSearch.set(''); this.loadReports(1); }
  clearSuggestions(): void { this.owner.set(''); this.type.set(''); this.suggestionSearch.set(''); this.loadSuggestions(1); }

  loadReports(page: number): void {
    const params: Record<string, string> = { page: String(page), pageSize: String(PAGE_SIZE) };
    if (this.closed()) params['closed'] = 'true';
    if (this.reason()) params['reason'] = this.reason();
    if (this.reportSearch().trim()) params['search'] = this.reportSearch().trim();
    this.http.get<Paged<ContentReportRow>>(`${environment.apiUrl}/learning/v1/editor/reports`, { params }).subscribe({
      next: result => {
        // The last report of the last page was just closed: step back instead of showing an empty page.
        if (!result.items.length && result.total > 0 && page > 1) { this.loadReports(this.pages(result.total)); return; }
        this.reports.set(result.items); this.reportTotal.set(result.total); this.reportPage.set(result.page);
      }, error: () => this.error.set('Bildirimler yüklenemedi. Sayfayı yenileyip yeniden deneyin.') });
  }

  loadSuggestions(page: number): void {
    const params: Record<string, string> = { page: String(page), pageSize: String(PAGE_SIZE) };
    if (this.owner()) params['ownerType'] = this.owner();
    if (this.type()) params['type'] = this.type();
    if (this.suggestionSearch().trim()) params['search'] = this.suggestionSearch().trim();
    this.http.get<Paged<SuggestionRow>>(`${environment.apiUrl}/content/v1/suggestions`, { params }).subscribe({
      next: result => { this.suggestions.set(result.items); this.suggestionTotal.set(result.total); this.suggestionPage.set(result.page); },
      error: () => { this.suggestions.set([]); this.suggestionTotal.set(0); } });
  }

  close(row: ContentReportRow): void {
    this.busy.set(true); this.error.set(''); this.message.set('');
    this.http.post<ContentReportRow>(`${environment.apiUrl}/learning/v1/editor/reports/${row.id}/close`, { resolution: this.notes[row.id]?.trim() || null }).subscribe({
      next: () => { this.busy.set(false); this.message.set('Bildirim kapatıldı.'); this.loadReports(this.reportPage()); },
      error: () => { this.busy.set(false); this.error.set('Bildirim kapatılamadı. Yeniden deneyin.'); }
    });
  }
}
