import { EXCEL_ACCEPT, blobBytes, saveXlsx, spreadsheetAsCsvText } from '../../../../../../../../src/app/shared/spreadsheet';
import { Component, EventEmitter, Input, Output, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CourseManagementService, StudentCsvImportCommit, StudentCsvImportPreview, StudentCsvImportRow } from '../../course-management.service';
import { CoursePanelState, problemText } from '../panel-state';
import { formatBirthDate } from '../student-age';

/** Bulk student import from Excel/CSV (15.12.2026): shared by Öğrenciler and the setup guide. */
@Component({
  selector: 'course-student-import',
  standalone: true,
  imports: [FormsModule],
  styleUrl: '../panel.scss',
  styles: `:host { display: flex; flex-direction: column; gap: 16px; }`,
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <p class="muted" style="margin: 0">İlk satır başlık olsun; yalnız <strong>ad</strong> sütunu zorunlu. Önce önizleme gösterilir; aynı kişiler iki kez eklenmez.</p>
    <div><button type="button" class="btn-secondary btn-small" (click)="studentTemplate()">Şablonu indir (Excel)</button></div>
    <p class="muted" style="margin: 0; font-size: 13px">{{ state.isOwner()
      ? 'Grup, öğretmen ve veli sütunları isteğe bağlı. Grup adını panelde yazdığı gibi yazın; iki kursta aynı adlı grup varsa “Kurs adı / Grup adı” yazın. Öğretmen sütununa birebir öğretmenin adını ya da e-postasını yazın.'
      : 'Grup sütununa yalnız kendi gruplarınızı yazabilirsiniz; grubu boş kalan öğrenci sizin birebir öğrenciniz olur.' }}</p>
    <div class="file-pick">
      <input id="csv-file" class="file-pick__input" type="file" [accept]="excelAccept" (change)="pickCsv($event)">
      <label for="csv-file" class="btn-secondary file-pick__button">Dosya seç</label>
      <span class="file-pick__name" aria-live="polite">{{ csvName() || 'Dosya seçilmedi' }}</span>
    </div>
    @if (csvPreview(); as preview) {
      <p style="margin: 0">{{ preview.readyCount }} eklenecek, {{ preview.duplicateCount + preview.importedCount }} zaten var, {{ preview.invalidCount }} hatalı.</p>
      @if (preview.invalidCount) {
        <ul>@for (row of invalidRows(); track row.rowNumber) { <li>{{ row.rowNumber }}. satır: {{ row.error }}</li> }</ul>
        <p class="banner" style="margin: 0">Hatalı satırları dosyada düzeltip dosyayı yeniden seçin; hatalı satır varken öğrenci eklenmez.</p>
      } @else if (preview.duplicateCount + preview.importedCount) {
        <p class="muted" style="margin: 0">Zaten kayıtlı öğrenciler atlanır, yeniden eklenmez.</p>
      }
      @if (readyRows().length) {
        <!-- The names to be added, so Turkish letters can be checked before saving (20.11.2026 live test). -->
        <div class="csv-preview">
          <table class="table">
            <caption class="muted">Eklenecekler{{ preview.readyCount > readyRows().length ? ' (ilk ' + readyRows().length + ')' : '' }}</caption>
            <thead><tr>
              <th scope="col">Ad</th><th scope="col">E-posta</th><th scope="col">Telefon</th>
              @if (previewColumns().group) { <th scope="col">Grup</th> }
              @if (previewColumns().teacher) { <th scope="col">Öğretmen</th> }
              @if (previewColumns().guardian) { <th scope="col">Veli</th> }
              @if (previewColumns().birthDate) { <th scope="col">Doğum tarihi</th> }
              @if (previewColumns().trial) { <th scope="col">Deneme</th> }
            </tr></thead>
            <tbody>@for (row of readyRows(); track row.rowNumber) {
              <tr>
                <td>{{ row.displayName }}</td><td>{{ row.email ?? '–' }}</td><td class="num">{{ row.phoneNumber ?? '–' }}</td>
                @if (previewColumns().group) { <td>{{ row.groupName || '–' }}</td> }
                @if (previewColumns().teacher) { <td>{{ row.teacherName || '–' }}</td> }
                @if (previewColumns().guardian) { <td>{{ formatGuardian(row) }}</td> }
                @if (previewColumns().birthDate) { <td class="num">{{ birthDate(row.birthDate) || '–' }}</td> }
                @if (previewColumns().trial) { <td>{{ row.isTrial ? 'Deneme' : '–' }}</td> }
              </tr>
            }</tbody>
          </table>
        </div>
      }
    }
    @if (csvPreview()?.readyCount && assignableGroups().length) {
      <label class="field">Grubu boş satırları bu gruba koy (isteğe bağlı)<select [(ngModel)]="csvGroupId">
        <option value="">Gruba koyma, sonra kartından eklerim</option>@for (group of assignableGroups(); track group.id) { <option [value]="group.id">{{ group.courseName }}, {{ group.name }}</option> }</select>
        <span class="hint">{{ state.isOwner()
          ? 'Zaten kayıtlı olup atlanan öğrenciler bu gruba eklenmez; onları listeden seçip ekleyebilirsiniz.'
          : 'Zaten kayıtlı olup atlanan öğrenciler bu gruba eklenmez. Grubu boş kalan yeni öğrenciler sizin birebir öğrenciniz olur.' }}</span></label>
    }
    @if (error()) { <p class="alert" role="alert" style="margin: 0">{{ error() }}</p> }
    <div [class]="showCancel ? 'dialog-actions' : 'actions'">
      @if (showCancel) { <button type="button" class="btn-secondary" (click)="cancelled.emit()">Vazgeç</button> }
      <button type="button" class="btn" (click)="commitCsv()" [disabled]="!csvPreview()?.readyCount || !!csvPreview()?.invalidCount || busy()">Öğrencileri ekle</button>
    </div>
  `
})
export class StudentImportComponent {
  @Input() showCancel = true;
  private readonly fallbackUserId = signal('');
  @Input() set currentUserId(value: string) { this.fallbackUserId.set(value); }
  @Output() readonly imported = new EventEmitter<StudentCsvImportCommit>();
  @Output() readonly cancelled = new EventEmitter<void>();

  readonly state = inject(CoursePanelState);
  private readonly service = inject(CourseManagementService);

  readonly busy = signal(false);
  readonly error = signal('');
  readonly csvPreview = signal<StudentCsvImportPreview | null>(null);
  readonly csvName = signal('');
  readonly readyRows = computed(() => (this.csvPreview()?.rows ?? []).filter(row => row.status === 'Ready').slice(0, 50));
  readonly invalidRows = computed(() => (this.csvPreview()?.rows ?? []).filter(row => row.status === 'Invalid').slice(0, 20));
  readonly previewColumns = computed(() => studentImportPreviewColumns(this.readyRows()));
  /** Groups this user may place new or imported students into: all active groups for the owner, own groups for a teacher. */
  readonly assignableGroups = computed(() => groupsForStudentPlacement(
    this.state.groups(), this.state.isOwner(), this.state.myUserId() || this.fallbackUserId()));
  readonly formatGuardian = formatImportGuardian;
  readonly birthDate = formatBirthDate;
  readonly excelAccept = EXCEL_ACCEPT;
  private csvText = '';
  csvGroupId = '';

  /** The student list template: student contact plus optional group, teacher and guardian columns. */
  studentTemplate(): void { saveXlsx(STUDENT_TEMPLATE, 'ogrenci-listesi-sablonu.xlsx', 'Öğrenciler'); }

  async pickCsv(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    this.csvPreview.set(null);
    this.error.set('');
    this.csvName.set(file?.name ?? '');
    if (!file) return;
    if (file.size > 1_000_000) { this.error.set('Dosya en çok 1 MB olabilir.'); input.value = ''; return; }
    // 07.12.2026: an Excel file (first sheet) is read here and sent as the text the service reads.
    try { this.csvText = await studentFileText(file); }
    catch (error) { this.error.set(error instanceof Error ? error.message : 'Dosya okunamadı.'); input.value = ''; return; }
    // The same file can be chosen again after it is fixed.
    input.value = '';
    try { this.csvPreview.set(await this.service.previewStudentCsv(this.state.id(), this.csvText)); }
    catch (error) { this.error.set(problemText(error, 'Dosya okunamadı. İlk satırda ad, e-posta, telefon başlıkları olmalı.')); }
  }

  async commitCsv(): Promise<void> {
    const preview = this.csvPreview();
    if (!preview) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const group = this.assignableGroups().find(item => item.id === this.csvGroupId);
      const result = await this.service.commitStudentCsv(this.state.id(), preview.previewId, this.csvText, group?.id ?? null);
      this.csvPreview.set(null);
      this.csvName.set('');
      this.csvText = '';
      this.csvGroupId = '';
      this.imported.emit(result);
    } catch (error) {
      this.error.set(problemText(error));
    } finally {
      this.busy.set(false);
    }
  }
}

export const STUDENT_TEMPLATE = [
  ['ad', 'e-posta', 'telefon', 'grup', 'öğretmen', 'veli adı', 'veli e-posta', 'veli telefonu', 'yakınlık', 'doğum tarihi', 'deneme'],
  ['Ayşe Yılmaz', 'ayse@ornek.com', '0532 111 22 33', '8-A', '', 'Fatma Yılmaz', 'fatma@ornek.com', '0532 999 88 77', 'anne', '14.03.2015', 'hayır']
];

export interface StudentImportPreviewColumns {
  group: boolean;
  teacher: boolean;
  guardian: boolean;
  birthDate: boolean;
  trial: boolean;
}

/** Optional preview columns are shown only when at least one ready row has a value for them. */
export function studentImportPreviewColumns(rows: readonly StudentCsvImportRow[]): StudentImportPreviewColumns {
  const ready = rows.filter(row => row.status === 'Ready');
  return {
    group: ready.some(row => !!row.groupName?.trim()),
    teacher: ready.some(row => !!row.teacherName?.trim()),
    guardian: ready.some(row => !!row.guardianName?.trim()),
    birthDate: ready.some(row => !!row.birthDate?.trim()),
    trial: ready.some(row => !!row.isTrial)
  };
}

/** Guardian cell in the bulk student import preview table. */
export function formatImportGuardian(row: Pick<StudentCsvImportRow, 'guardianName' | 'relationship'>): string {
  const name = row.guardianName?.trim();
  if (!name) return '–';
  const relationship = row.relationship?.trim();
  return relationship ? `${name} (${relationship})` : name;
}

/** Summary shown after a bulk Excel/CSV student import commits. */
export function studentImportCommitSummary(result: Pick<StudentCsvImportCommit, 'createdCount' | 'joinedGroupCount' | 'guardianLinkedCount'>): string {
  const parts = [`${result.createdCount} öğrenci eklendi`];
  if (result.joinedGroupCount) parts.push(`${result.joinedGroupCount} öğrenci gruba kondu`);
  if (result.guardianLinkedCount) parts.push(`${result.guardianLinkedCount} veli bağlandı`);
  return `${parts.join(', ')}.`;
}

/** Groups a staff member may place new or imported students into (owner: all active groups; teacher: own groups only). */
export function groupsForStudentPlacement<T extends { teacherUserId: string }>(groups: readonly T[], isOwner: boolean, currentUserId: string): T[] {
  if (isOwner) return [...groups];
  return currentUserId ? groups.filter(group => group.teacherUserId === currentUserId) : [];
}

/** A student list file as the text the service reads: an Excel workbook's first sheet, or a CSV (older files). */
export async function studentFileText(file: File): Promise<string> {
  const bytes = await blobBytes(file);
  return bytes[0] === 0x50 && bytes[1] === 0x4B ? spreadsheetAsCsvText(file) : readCsvText(bytes.buffer as ArrayBuffer);
}

/** Excel in Turkish saves CSV as Windows-1254, not UTF-8; read UTF-8 when the bytes are valid UTF-8. */
export function readCsvText(bytes: ArrayBuffer): string {
  try { return new TextDecoder('utf-8', { fatal: true }).decode(bytes); }
  catch { return new TextDecoder('windows-1254').decode(bytes); }
}
