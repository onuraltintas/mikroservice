import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { environment } from '../../../environments/environment';
import { STUDIO_STYLES } from './studio-ui';

/** ADR-004 L4.3: a student's "Bildir" (learning-service). */
export interface ContentReportRow { id: string; contentId: string; versionNo: number; reason: string; note: string | null; status: string; createdAt: string; closedAt: string | null; resolution: string | null }
/** ADR-004 L4.1: a teacher or kurum item offered to the platform (content-service). */
export interface SuggestionRow { id: string; title: string; type: string; publishedVersionNo: number | null; ownerType: string; libraryName: string; suggestedAt: string }

/**
 * ADR-004 L4.1–L4.3: the editors' queue. Students' reports about content (closed with a note once handled) and the teacher
 * and kurum items offered to the platform (opened in the studio, where an editor copies what the platform takes).
 */
@Component({
  selector: 'app-content-queue', standalone: true, imports: [FormsModule, RouterLink],
  template: `<section class="studio" aria-labelledby="q-title">
    <div class="row"><h2 id="q-title">İçerik kuyruğu</h2><span class="spacer"></span><a class="button" routerLink="/dashboard/icerik">İçerik Stüdyosu</a></div>
    <p class="muted">Öğrencilerin bildirdiği içerikler ve öğretmenlerin platforma önerdikleri burada.</p>
    @if (error()) { <p role="alert" class="error">{{ error() }}</p> }
    @if (message()) { <p role="status" class="ok">{{ message() }}</p> }

    <h3>Öğrenci bildirimleri</h3>
    <table class="table"><thead><tr><th scope="col">İçerik</th><th scope="col">Neden</th><th scope="col">Açıklama</th><th scope="col">Tarih</th><th scope="col"></th></tr></thead><tbody>
      @for (r of reports(); track r.id) {
        <tr><td><a [routerLink]="['/dashboard/icerik', r.contentId]">Sürüm {{ r.versionNo }}</a></td><td>{{ r.reason }}</td><td>{{ r.note ?? '—' }}</td><td>{{ date(r.createdAt) }}</td>
          <td><label class="sr-only" [for]="'res-' + r.id">Ne yapıldı</label>
            <input [id]="'res-' + r.id" [name]="'res-' + r.id" maxlength="1000" placeholder="Ne yapıldı (isteğe bağlı)" [(ngModel)]="notes[r.id]">
            <button type="button" (click)="close(r)" [disabled]="busy()">Kapat</button></td></tr>
      } @empty { <tr><td colspan="5" class="muted">Açık bildirim yok.</td></tr> }
    </tbody></table>

    <h3>Platforma önerilenler</h3>
    <table class="table"><thead><tr><th scope="col">İçerik</th><th scope="col">Tür</th><th scope="col">Kütüphane</th><th scope="col">Önerildiği gün</th></tr></thead><tbody>
      @for (s of suggestions(); track s.id) {
        <tr><td><a [routerLink]="['/dashboard/icerik', s.id]">{{ s.title }}</a></td><td>{{ s.type }}</td>
          <td>{{ s.ownerType === 'Teacher' ? 'Öğretmen' : 'Kurum' }}: {{ s.libraryName }}</td><td>{{ date(s.suggestedAt) }}</td></tr>
      } @empty { <tr><td colspan="4" class="muted">Önerilen içerik yok.</td></tr> }
    </tbody></table>
  </section>`,
  styles: [STUDIO_STYLES + `.table{width:100%;border-collapse:collapse}.table th,.table td{text-align:left;padding:.5rem;border-bottom:1px solid var(--ui-border);vertical-align:top}
    .table td input{min-width:12rem}.sr-only{position:absolute;width:1px;height:1px;overflow:hidden;clip:rect(0 0 0 0)}`]
})
export class ContentQueuePage implements OnInit {
  private readonly http = inject(HttpClient);
  readonly reports = signal<ContentReportRow[]>([]);
  readonly suggestions = signal<SuggestionRow[]>([]);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  notes: Record<string, string> = {};

  ngOnInit(): void {
    this.http.get<ContentReportRow[]>(`${environment.apiUrl}/learning/v1/editor/reports`).subscribe({
      next: rows => this.reports.set(rows), error: () => this.error.set('Bildirimler yüklenemedi. Sayfayı yenileyip yeniden deneyin.') });
    this.http.get<SuggestionRow[]>(`${environment.apiUrl}/content/v1/suggestions`).subscribe({
      next: rows => this.suggestions.set(rows), error: () => this.suggestions.set([]) });
  }

  date(value: string): string { return new Date(value).toLocaleString('tr-TR', { dateStyle: 'medium', timeStyle: 'short' }); }

  close(row: ContentReportRow): void {
    this.busy.set(true); this.error.set(''); this.message.set('');
    this.http.post<ContentReportRow>(`${environment.apiUrl}/learning/v1/editor/reports/${row.id}/close`, { resolution: this.notes[row.id]?.trim() || null }).subscribe({
      next: () => { this.busy.set(false); this.reports.update(list => list.filter(r => r.id !== row.id)); this.message.set('Bildirim kapatıldı.'); },
      error: () => { this.busy.set(false); this.error.set('Bildirim kapatılamadı. Yeniden deneyin.'); }
    });
  }
}
