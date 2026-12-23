import { Component, DestroyRef, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Classification, ContentLibrary, ContentStudioService, ImportPreview, emptyClassification } from './content-studio.service';
import { ClassificationPickerComponent } from './classification-picker';
import { STUDIO_STYLES, downloadBlob, problemText } from './studio-ui';

/**
 * ADR-002 F1: questions from an Excel file. Every row lands in the lesson (and unit, topic) chosen here, as a draft; the file is
 * previewed first and imported only as a whole, with the preview's fingerprint.
 */
@Component({
  selector: 'app-content-import', standalone: true, imports: [FormsModule, RouterLink, ClassificationPickerComponent],
  template: `<section class="studio" aria-labelledby="import-title">
    <div class="row"><h2 id="import-title">Soru aktarımı (Excel, QTI)</h2><span class="spacer"></span><a class="button" routerLink="/dashboard/icerik">Listeye dön</a></div>
    <div class="card row" role="radiogroup" aria-label="Dosya biçimi">
      <label class="check"><input type="radio" name="format" [checked]="format === 'excel'" (change)="format = 'excel'; reset()">Excel</label>
      <label class="check"><input type="radio" name="format" [checked]="format === 'qti'" (change)="format = 'qti'; reset()">QTI 3.0 (başka sistemlerden)</label>
    </div>
    @if (format === 'qti') {
      <div class="card"><p>QTI 3.0 soru dosyası (item XML) ya da paketi (ZIP). Seçmeli ve yazılı yanıtlı sorular taslak olarak gelir; alınamayanlar nedeniyle listelenir.</p></div>
    } @else {
    <div class="card">
      <p>Tek seçimli, çok seçimli, doğru-yanlış ve kısa yanıtlı soruları bir Excel dosyasıyla toplu ekleyin (en çok 300 satır, 5 MB). Sorular <strong>taslak</strong>
        olarak gelir; incelemeye göndermeden önce düzenleyicide gözden geçirin. Dosyada bir hata varsa hiçbir satır aktarılmaz.</p>
      <button type="button" (click)="template()">Örnek Excel dosyasını indir</button>
    </div>
    }
    <div class="card row">
      <label>Kütüphane<select [(ngModel)]="libraryId" (ngModelChange)="reset()"><option [ngValue]="null">Seçin</option>
        @for (l of libraries(); track l.id) { <option [ngValue]="l.id">{{ l.name }}</option> }</select></label>
    </div>
    <app-classification-picker [value]="placement()" (changed)="placement.set($event); reset()" />
    <div class="card row">
      @if (format === 'qti') {
        <label>QTI dosyası<input type="file" accept=".zip,.xml,application/zip,application/xml,text/xml" (change)="pick($event)" [disabled]="busy()"></label>
        <button type="button" class="primary" (click)="importQti()" [disabled]="busy() || !file || !libraryId || !placement().lessonId">Taslak olarak al</button>
      } @else {
        <label>Excel dosyası<input type="file" accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" (change)="pick($event)" [disabled]="busy()"></label>
        <button type="button" class="primary" (click)="previewFile()" [disabled]="busy() || !file || !libraryId || !placement().lessonId">Önizle</button>
      }
    </div>
    @if (error()) { <p role="alert">{{ error() }}</p> }
    @if (busy()) { <p role="status">İşleniyor…</p> }
    @if (preview(); as p) {
      <div class="card">
        <h3>Önizleme: {{ p.ready }} / {{ p.total }} satır hazır</h3>
        <div class="scroll"><table><thead><tr><th scope="col">Satır</th><th scope="col">Başlık</th><th scope="col">Tür</th><th scope="col">Şık</th><th scope="col">Kazanım</th><th scope="col">Sorunlar</th></tr></thead>
          <tbody>@for (r of p.rows; track r.row) { <tr [class.bad]="r.issues.length"><td class="num">{{ r.row }}</td><td>{{ r.title }}</td><td>{{ r.type }}</td>
            <td class="num">{{ r.choices || '—' }}</td><td>{{ r.outcomeCode ?? '—' }}</td>
            <td>@if (r.issues.length) { <ul class="issues">@for (i of r.issues; track $index) { <li>{{ i }}</li> }</ul> } @else { <span class="ok">Hazır</span> }</td></tr> }</tbody></table></div>
        @if (p.canImport) { <div class="row"><span class="spacer"></span><button type="button" class="primary" (click)="importFile()" [disabled]="busy()">{{ p.total }} soruyu taslak olarak aktar</button></div> }
        @else { <p role="alert">Önce işaretli satırları düzeltip dosyayı yeniden seçin.</p> }
      </div>
    }
    @if (skipped().length) { <div class="card" role="status"><h3>Alınamayanlar</h3><ul>@for (k of skipped(); track $index) { <li><strong>{{ k.title }}</strong>: {{ k.problem }}</li> }</ul></div> }
    @if (created(); as c) { <p role="status" class="ok">{{ c }} soru taslak olarak eklendi. <a routerLink="/dashboard/icerik" [queryParams]="{ status: 'Draft' }">Taslakları görün</a></p> }
  </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [STUDIO_STYLES + `.scroll{overflow-x:auto}tr.bad td{background:color-mix(in srgb,var(--ui-danger) 6%,transparent)}`]
})
export class ContentImportPage implements OnInit {
  private readonly studio = inject(ContentStudioService);
  private readonly destroy = inject(DestroyRef);
  readonly libraries = signal<ContentLibrary[]>([]);
  readonly placement = signal<Classification>(emptyClassification());
  readonly preview = signal<ImportPreview | null>(null);
  readonly created = signal<number | null>(null);
  readonly skipped = signal<{ title: string; problem: string }[]>([]);
  format: 'excel' | 'qti' = 'excel';
  readonly busy = signal(false);
  readonly error = signal('');
  libraryId: string | null = null;
  file: File | null = null;

  ngOnInit() {
    this.studio.libraries().pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: list => { const active = list.filter(x => x.isActive); this.libraries.set(active); if (active.length === 1) this.libraryId = active[0].id; },
      error: e => this.error.set(problemText(e))
    });
  }

  reset() { this.preview.set(null); this.created.set(null); this.skipped.set([]); }

  importQti() {
    this.call(form => this.studio.importQti(form), r => { this.created.set(r.created || null); this.skipped.set(r.skipped); });
  }
  pick(event: Event) { this.file = (event.target as HTMLInputElement).files?.[0] ?? null; this.reset(); this.error.set(''); }

  template() {
    this.studio.importTemplate().pipe(takeUntilDestroyed(this.destroy))
      .subscribe({ next: blob => downloadBlob(blob, 'soru-aktarim-ornegi.xlsx'), error: e => this.error.set(problemText(e)) });
  }

  previewFile() {
    this.call(form => this.studio.previewImport(form), p => this.preview.set(p));
  }

  importFile() {
    const p = this.preview(); if (!p) return;
    this.call(form => { form.append('fingerprint', p.fingerprint); return this.studio.import(form); }, r => { this.created.set(r.created); this.preview.set(null); });
  }

  private form() {
    const c = this.placement(); const form = new FormData();
    form.append('file', this.file!); form.append('libraryId', this.libraryId!); form.append('lessonId', c.lessonId!);
    if (c.unitId) form.append('unitId', c.unitId);
    if (c.topicId) form.append('topicId', c.topicId);
    if (c.grade) form.append('grade', String(c.grade));
    for (const code of c.examCodes) form.append('examCodes', code);
    return form;
  }

  private call<T>(send: (form: FormData) => import('rxjs').Observable<T>, done: (result: T) => void) {
    if (!this.file || !this.libraryId || !this.placement().lessonId) return;
    this.busy.set(true); this.error.set('');
    send(this.form()).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: r => { done(r); this.busy.set(false); }, error: e => { this.error.set(problemText(e)); this.busy.set(false); }
    });
  }
}
