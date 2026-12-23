import { CommonModule } from '@angular/common';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { ToasterService } from '../../core/services/toaster.service';
import { AdminPropertyItem } from './site-management-admin.service';

interface KindSummary { kind: string; count: number; bytes: number; oldest?: string | null; }
interface FileItem { id: string; kind: string; fileName: string; contentType: string; bytes: number; uploadedAtUtc: string; owner: string; }

const LABELS: Record<string, string> = {
  'dekont': 'Havale dekontları (sakinin yüklediği)',
  'tahsilat-dekontu': 'Tahsilat dekontları (yöneticinin eklediği)',
  'talep-fotografi': 'Talep fotoğrafları',
  'gider-belgesi': 'Gider belgeleri (fiş, fatura)'
};

/**
 * 15.12.2026: what a site keeps on the server, and deleting it. Bank receipts and photos of closed requests are removed by
 * themselves after a year; expense documents stay ten years. Every deletion here asks for a reason and goes to the site's log.
 */
@Component({
  selector: 'app-site-files',
  imports: [CommonModule, FormsModule],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="ui-card p-5 space-y-4">
      <h2 class="ui-card-title">Yüklenen dosyalar</h2>
      <p class="text-sm muted">Dekontlar ve kapanan taleplerin fotoğrafları bir yıl sonra kendiliğinden silinir; gider belgeleri on yıl saklanır.
        Buradan daha önce silebilirsiniz. Her silme sitenin işlem günlüğüne yazılır.</p>
      <label class="block space-y-1 max-w-md"><span class="text-xs font-bold muted">Site</span>
        <select class="w-full p-2 rounded-lg border" [ngModel]="propertyId()" (ngModelChange)="pick($event)" name="fp">
          <option value="">Seçin</option>
          @for (p of properties(); track p.id) { <option [value]="p.id">{{ p.name }}</option> }
        </select>
      </label>

      @if (summary().length) {
        <table class="w-full text-sm">
          <thead><tr class="text-left muted"><th class="py-2">Tür</th><th>Adet</th><th>Boyut</th><th>En eski</th><th></th></tr></thead>
          <tbody>
            @for (k of summary(); track k.kind) {
              <tr class="border-t">
                <td class="py-2">{{ label(k.kind) }}</td><td>{{ k.count }}</td><td>{{ size(k.bytes) }}</td>
                <td>{{ k.oldest ? (k.oldest | date: 'dd.MM.yyyy') : '—' }}</td>
                <td class="text-right"><button type="button" class="secondary" [disabled]="!k.count" (click)="open(k.kind)">Listele</button></td>
              </tr>
            }
          </tbody>
        </table>
      }

      @if (kind()) {
        <div class="space-y-3 border-t pt-4">
          <h3 class="font-bold">{{ label(kind()!) }}</h3>
          <div class="flex flex-wrap gap-3 items-end">
            <label class="block space-y-1"><span class="text-xs font-bold muted">Silme nedeni</span>
              <input class="p-2 rounded-lg border w-72" [(ngModel)]="reason" name="fr" placeholder="Ör. KVKK talebi, yanlış dosya" /></label>
            <label class="block space-y-1"><span class="text-xs font-bold muted">Bu tarihten eskileri</span>
              <input type="date" class="p-2 rounded-lg border" [(ngModel)]="before" name="fb" /></label>
            <button type="button" class="danger" [disabled]="busy() || !before || !reason.trim()" (click)="deleteOlder()">Eskileri sil</button>
          </div>
          <table class="w-full text-sm">
            <thead><tr class="text-left muted"><th class="py-2">Dosya</th><th>Ait olduğu</th><th>Boyut</th><th>Tarih</th><th></th></tr></thead>
            <tbody>
              @for (f of files(); track f.id) {
                <tr class="border-t">
                  <td class="py-2">{{ f.fileName }}</td><td>{{ f.owner }}</td><td>{{ size(f.bytes) }}</td><td>{{ f.uploadedAtUtc | date: 'dd.MM.yyyy' }}</td>
                  <td class="text-right"><button type="button" class="danger" [disabled]="busy() || !reason.trim()" (click)="deleteOne(f)">Sil</button></td>
                </tr>
              }
            </tbody>
          </table>
          @if (!reason.trim()) { <p class="text-xs muted">Silmek için önce nedeni yazın.</p> }
        </div>
      }
    </div>
  `
})
export class SiteFilesComponent {
  private readonly http = inject(HttpClient);
  private readonly toaster = inject(ToasterService);
  readonly properties = input<AdminPropertyItem[]>([]);
  readonly propertyId = signal('');
  readonly summary = signal<KindSummary[]>([]);
  readonly kind = signal<string | null>(null);
  readonly files = signal<FileItem[]>([]);
  readonly busy = signal(false);
  reason = '';
  before = '';

  private base(): string { return `/api/site-management/v1/admin/properties/${this.propertyId()}/files`; }
  label(kind: string): string { return LABELS[kind] ?? kind; }
  size(bytes: number): string { return bytes >= 1048576 ? `${(bytes / 1048576).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`; }

  async pick(id: string): Promise<void> {
    this.propertyId.set(id); this.kind.set(null); this.files.set([]); this.summary.set([]);
    if (id) await this.loadSummary();
  }
  private async loadSummary(): Promise<void> {
    try { this.summary.set(await firstValueFrom(this.http.get<KindSummary[]>(this.base()))); } catch (e) { this.fail(e); }
  }
  async open(kind: string): Promise<void> {
    this.kind.set(kind);
    try { this.files.set(await firstValueFrom(this.http.get<FileItem[]>(`${this.base()}/${kind}`))); } catch (e) { this.fail(e); }
  }
  deleteOne(f: FileItem): Promise<void> { return this.remove({ kind: f.kind, id: f.id, before: null }, `${f.fileName} silinsin mi?`); }
  deleteOlder(): Promise<void> {
    return this.remove({ kind: this.kind()!, id: null, before: new Date(this.before).toISOString() }, `${this.before} tarihinden eski bütün dosyalar silinsin mi?`);
  }
  private async remove(body: { kind: string; id: string | null; before: string | null }, question: string): Promise<void> {
    if (!await this.toaster.confirm(`${question} Bu işlem geri alınamaz.`, { title: 'Dosya silme' })) return;
    this.busy.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ deleted: number }>(`${this.base()}/delete`, { ...body, reason: this.reason.trim() }));
      this.toaster.success(`${r.deleted} dosya silindi.`);
      await this.loadSummary();
      if (this.kind()) await this.open(this.kind()!);
    } catch (e) { this.fail(e); }
    finally { this.busy.set(false); }
  }
  private fail(e: unknown): void {
    const message = e instanceof HttpErrorResponse ? (e.error?.message ?? 'İşlem yapılamadı.') : 'İşlem yapılamadı.';
    this.toaster.error(message);
  }
}
