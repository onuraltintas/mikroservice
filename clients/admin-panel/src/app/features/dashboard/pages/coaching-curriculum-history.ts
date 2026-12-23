import { DatePipe } from '@angular/common';
import { Component, DestroyRef, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { finalize } from 'rxjs';
import { CurriculumChangeSetDetail, CurriculumChangeSetSummary, CurriculumManagementService } from '../../../core/services/curriculum-management.service';

/** Turkish names of the curriculum lists a change set touches. */
export const CURRICULUM_LISTS: Record<string, string> = {
  exams: 'Sınavlar', versions: 'Program sürümleri', lessons: 'Dersler', units: 'Üniteler', topics: 'Konular', officialEditions: 'Resmî programlar',
  officialTopics: 'Program konuları', outcomes: 'Kazanımlar', outcomeSources: 'Kazanım kaynakları', topicOutcomes: 'Konu–kazanım bağlantıları',
  yksScopes: 'YKS kapsamı', editionLessonBindings: 'Program–ders bağları', examSessions: 'Sınav oturumları', durationEstimates: 'Süre tahminleri',
  topicOutcomeShares: 'Süre payları'
};

/**
 * ADR-003 A4 (09.12.2026): "Müfredat değişiklik geçmişi". Every edit, bulk import and content pack is one change set in the
 * curriculum service; this lists them newest first and shows the rows of one.
 */
@Component({
  selector: 'app-coaching-curriculum-history', standalone: true, imports: [FormsModule, DatePipe],
  template: `<section class="history" aria-labelledby="history-title">
    <h2 id="history-title">Müfredat değişiklik geçmişi</h2>
    <p>Müfredattaki her düzenleme, toplu aktarım ve içerik paketi burada tek kayıt olarak görünür. Kayıtlar değiştirilemez.</p>
    <form class="filters" (ngSubmit)="load(1)">
      <label>Gerekçe ya da özet içinde ara<input name="search" maxlength="200" [(ngModel)]="search"></label>
      <label>Liste<select name="list" [(ngModel)]="list"><option value="">Hepsi</option>
        @for (entry of lists; track entry[0]) { <option [value]="entry[0]">{{ entry[1] }}</option> }</select></label>
      <button type="submit" [disabled]="loading()">Ara</button>
    </form>
    @if (error()) { <p role="alert">{{ error() }}</p> }
    @if (loading()) { <p role="status">Geçmiş yükleniyor…</p> }
    @if (!loading() && !error() && !items().length) { <p>Bu ölçütlere uyan değişiklik yok.</p> }
    <ol class="sets">@for (item of items(); track item.sequence) {
      <li>
        <button type="button" class="set" [attr.aria-expanded]="open()?.summary?.sequence === item.sequence" (click)="toggle(item)">
          <span class="seq">#{{ item.sequence }}</span>
          <span class="when">{{ item.publishedAt | date: 'dd.MM.yyyy HH:mm' }}</span>
          <span class="what">{{ item.summary }}</span>
          <span class="counts">{{ counts(item) }}</span>
        </button>
        @if (open()?.summary?.sequence === item.sequence) {
          <div class="rows">
            @if (open()!.rows.length) {
              <table><thead><tr><th scope="col">Liste</th><th scope="col">İşlem</th><th scope="col">Kayıt</th><th scope="col">Durum</th></tr></thead><tbody>
                @for (row of open()!.rows; track $index) {
                  <tr><td>{{ label(row.list) }}</td><td>{{ row.action === 'Delete' ? 'Kaldırıldı' : 'Eklendi / değişti' }}</td>
                    <td>{{ row.name || row.key }}</td><td>{{ row.isActive === null ? '' : row.isActive ? 'Aktif' : 'Pasif' }}</td></tr>
                }
              </tbody></table>
              @if (open()!.truncated) { <p>İlk 500 kayıt gösteriliyor.</p> }
            } @else { <p>Bu kayıtta satır ayrıntısı yok (eski biçim).</p> }
          </div>
        }
      </li>
    }</ol>
    <nav class="pages" aria-label="Sayfalar">
      <button type="button" [disabled]="loading() || page <= 1" (click)="load(page - 1)">Önceki</button>
      <span>{{ page }} / {{ pages() }}</span>
      <button type="button" [disabled]="loading() || page >= pages()" (click)="load(page + 1)">Sonraki</button>
    </nav>
  </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.history{padding:1rem;border:1px solid var(--ui-brand-soft);border-radius:.75rem}.filters{display:flex;flex-wrap:wrap;gap:.75rem;align-items:end}
    label{display:grid;gap:.3rem}input,select,button{font:inherit;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.5rem;min-height:44px}
    button{cursor:pointer}button:disabled{opacity:.5}.sets{list-style:none;padding:0;display:grid;gap:.5rem}
    .set{width:100%;display:grid;grid-template-columns:auto auto 1fr auto;gap:.75rem;text-align:left;background:transparent}
    .seq{font-variant-numeric:tabular-nums;font-weight:600}.counts{color:var(--ui-text-muted)}.rows{padding:.5rem 0 1rem;overflow-x:auto}
    table{border-collapse:collapse;width:100%}th,td{border-bottom:1px solid var(--ui-brand-soft);padding:.35rem .5rem;text-align:left}
    .pages{display:flex;gap:.75rem;align-items:center;margin-top:1rem}[role=alert]{color:var(--ui-danger)}
    @media (max-width:640px){.set{grid-template-columns:1fr}}`]
})
export class CoachingCurriculumHistoryComponent implements OnInit {
  private readonly curriculum = inject(CurriculumManagementService);
  private readonly destroyRef = inject(DestroyRef);
  readonly lists = Object.entries(CURRICULUM_LISTS);
  readonly items = signal<CurriculumChangeSetSummary[]>([]);
  readonly open = signal<CurriculumChangeSetDetail | null>(null);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly pages = signal(1);
  search = ''; list = ''; page = 1;

  ngOnInit() { this.load(1); }

  load(page: number) {
    this.loading.set(true); this.error.set(null); this.open.set(null);
    this.curriculum.changeSets({ search: this.search.trim(), list: this.list, page, pageSize: 25 })
      .pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.loading.set(false))).subscribe({
        next: r => { this.items.set(r.items); this.page = r.page; this.pages.set(Math.max(1, Math.ceil(r.total / r.pageSize))); },
        error: e => this.error.set(e?.error?.detail ?? e?.error?.message ?? 'Değişiklik geçmişi yüklenemedi. Yeniden deneyin.')
      });
  }

  toggle(item: CurriculumChangeSetSummary) {
    if (this.open()?.summary.sequence === item.sequence) { this.open.set(null); return; }
    this.curriculum.changeSet(item.sequence).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: detail => this.open.set(detail),
      error: () => this.error.set('Değişiklik ayrıntısı yüklenemedi.')
    });
  }

  label(list: string) { return CURRICULUM_LISTS[list] ?? list; }

  counts(item: CurriculumChangeSetSummary) {
    const parts = Object.entries(item.upserts).map(([list, n]) => `${n} ${this.label(list).toLocaleLowerCase('tr')}`);
    const removed = Object.values(item.deletes).reduce((a, b) => a + b, 0);
    if (removed) parts.push(`${removed} bağlantı kaldırıldı`);
    return parts.join(', ') || (item.kind === 'baseline' ? 'İlk aktarım' : '');
  }
}
