import { Component, DestroyRef, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { finalize } from 'rxjs';
import { CurriculumImportPreview, CurriculumImportResult, CurriculumManagementService } from '../../../core/services/curriculum-management.service';

/**
 * ADR-003 A4 (09.12.2026): "Toplu müfredat aktarımı". A curriculum-tree/v1 JSON file (lessons, units, topics and sub-topics
 * with their study minutes) is previewed first; it is applied only with the preview's fingerprint and a reason. New records
 * come in inactive; nothing is moved, deactivated or deleted. Outcomes come with their official programmes, not from here.
 */
/** FileReader works in every browser and test environment (Blob.text is missing in some). */
function readText(file: Blob): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result ?? ''));
    reader.onerror = () => reject(reader.error);
    reader.readAsText(file, 'utf-8');
  });
}

@Component({
  selector: 'app-coaching-curriculum-import', standalone: true, imports: [FormsModule],
  template: `<section class="import" aria-labelledby="import-title">
    <h2 id="import-title">Toplu müfredat aktarımı</h2>
    <p>Ders, ünite, konu ve alt konuları tek dosyayla ekleyin ya da güncelleyin. Yeni kayıtlar <strong>pasif</strong> gelir; kontrol ettikten sonra
      "Dersler, konular ve kazanımlar" sayfasından aktif edin. Aktarım kayıt taşımaz, pasife almaz, silmez. Kazanımlar resmî programlarıyla birlikte eklenir.</p>
    <p><button type="button" class="link" (click)="downloadTemplate()">Örnek dosyayı indir</button> (biçim: <code>curriculum-tree/v1</code>, JSON)</p>
    <label class="file">Dosya<input type="file" accept="application/json,.json" (change)="pick($event)" [disabled]="busy()"></label>
    @if (fileName()) { <p>Seçilen dosya: {{ fileName() }}</p> }
    @if (error()) { <p role="alert">{{ error() }}</p> }
    @if (busy()) { <p role="status">İşleniyor…</p> }
    @if (preview(); as p) {
      <section class="preview" aria-labelledby="preview-title">
        <h3 id="preview-title">Önizleme, kaynak: <code [textContent]="p.source"></code></h3>
        <table><thead><tr><th scope="col"></th><th scope="col">Yeni</th><th scope="col">Değişen</th><th scope="col">Aynı</th></tr></thead><tbody>
          <tr><th scope="row">Ders</th><td>{{ p.lessons.new }}</td><td>{{ p.lessons.changed }}</td><td>{{ p.lessons.unchanged }}</td></tr>
          <tr><th scope="row">Ünite</th><td>{{ p.units.new }}</td><td>{{ p.units.changed }}</td><td>{{ p.units.unchanged }}</td></tr>
          <tr><th scope="row">Konu</th><td>{{ p.topics.new }}</td><td>{{ p.topics.changed }}</td><td>{{ p.topics.unchanged }}</td></tr>
        </tbody></table>
        @if (p.issues.length) {
          <div role="alert"><h4>Düzeltilmesi gerekenler ({{ p.issues.length }})</h4>
            <ul>@for (issue of p.issues; track $index) { <li><code>{{ issue.path }}</code>: {{ issue.message }}</li> }</ul></div>
        }
        @if (p.changes.length) {
          <h4>Değişiklikler ({{ p.totalChanges }}{{ p.totalChanges > p.changes.length ? ', ilk ' + p.changes.length + ' tanesi' : '' }})</h4>
          <ul class="changes">@for (c of p.changes; track $index) {
            <li><span class="tag" [class.new]="c.action === 'New'">{{ c.action === 'New' ? 'Yeni' : 'Değişti' }}</span> {{ c.path }}
              @if (c.before) { <small>{{ c.before }} → {{ c.after }}</small> }</li>
          }</ul>
        } @else if (!p.issues.length) { <p>Dosyadaki her şey müfredatta zaten aynı. Aktarılacak değişiklik yok.</p> }
        @if (p.canApply && p.totalChanges) {
          <form (ngSubmit)="apply()"><label>İşlem gerekçesi<textarea name="reason" required minlength="5" maxlength="500" [(ngModel)]="reason"></textarea></label>
            <button type="submit" [disabled]="busy() || reason.trim().length < 5">{{ p.totalChanges }} değişikliği aktar</button></form>
        }
      </section>
    }
    @if (result(); as r) {
      <p role="status" class="done">Aktarıldı: değişiklik paketi #{{ r.changeSet }}. Yeni kayıtlar pasif; "Dersler, konular ve kazanımlar" sayfasından kontrol edip aktif edin.</p>
    }
  </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.import{padding:1rem;border:1px solid var(--ui-brand-soft);border-radius:.75rem}label{display:grid;gap:.3rem;margin:.5rem 0}
    input,textarea,button{font:inherit;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.5rem;min-height:44px;max-width:100%;box-sizing:border-box}
    textarea{min-height:5rem;width:100%}button{cursor:pointer}button:disabled{opacity:.5}.link{border:0;background:none;text-decoration:underline;padding:0;min-height:auto;color:var(--ui-brand)}
    table{border-collapse:collapse}th,td{border-bottom:1px solid var(--ui-brand-soft);padding:.35rem .75rem;text-align:left}td{font-variant-numeric:tabular-nums}
    .changes{max-height:24rem;overflow:auto;padding-left:1rem}.tag{font-size:.8rem;border:1px solid var(--ui-brand-soft);border-radius:.3rem;padding:0 .3rem}
    .tag.new{border-color:var(--ui-brand)}small{display:block;color:var(--ui-text-muted)}[role=alert]{color:var(--ui-danger)}.done{color:var(--ui-success,inherit)}`]
})
export class CoachingCurriculumImportComponent {
  private readonly curriculum = inject(CurriculumManagementService);
  private readonly destroyRef = inject(DestroyRef);
  readonly preview = signal<CurriculumImportPreview | null>(null);
  readonly result = signal<CurriculumImportResult | null>(null);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  readonly fileName = signal<string | null>(null);
  private pkg: unknown = null;
  reason = '';

  async pick(event: Event) {
    const file = (event.target as HTMLInputElement).files?.[0];
    this.preview.set(null); this.result.set(null); this.error.set(null); this.pkg = null;
    if (!file) return;
    this.fileName.set(file.name);
    if (file.size > 20 * 1024 * 1024) { this.error.set('Dosya 20 MB’den büyük olamaz.'); return; }
    try { this.pkg = JSON.parse(await readText(file)); }
    catch { this.error.set('Dosya geçerli bir JSON değil.'); return; }
    this.run(this.curriculum.previewImport(this.pkg), p => this.preview.set(p));
  }

  apply() {
    const p = this.preview();
    if (!p || !this.pkg || this.reason.trim().length < 5) return;
    this.run(this.curriculum.applyImport(this.pkg, p.fingerprint, this.reason.trim()), r => { this.result.set(r); this.preview.set(null); this.reason = ''; });
  }

  downloadTemplate() {
    this.curriculum.importTemplate().pipe(takeUntilDestroyed(this.destroyRef)).subscribe(template => {
      const url = URL.createObjectURL(new Blob([JSON.stringify(template, null, 2)], { type: 'application/json' }));
      const a = document.createElement('a'); a.href = url; a.download = 'mufredat-ornek.json'; a.click(); URL.revokeObjectURL(url);
    });
  }

  private run<T>(request: import('rxjs').Observable<T>, done: (value: T) => void) {
    this.busy.set(true); this.error.set(null);
    request.pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.busy.set(false))).subscribe({
      next: done,
      error: e => this.error.set(e?.status === 409
        ? 'Dosya ya da müfredat önizlemeden sonra değişti. Dosyayı yeniden seçip önizleyin.'
        : e?.error?.detail ?? e?.error?.message ?? 'İşlem tamamlanamadı. Yeniden deneyin.')
    });
  }
}
