import { EXCEL_ACCEPT, blobBytes, csvToRows, isXlsx, saveXlsx, xlsxToRows } from '../../../../../../../../src/app/shared/spreadsheet';
import { Component, EventEmitter, Output, computed, effect, inject, signal, untracked, ChangeDetectionStrategy } from '@angular/core';
import { CoursePanelApi, PanelTeacherInvitation } from '../panel-api.service';
import { CoursePanelState, problemText } from '../panel-state';

export const MAX_BULK_INVITES = 100;
const NAME_HEADER_ALIASES = new Set(['adsoyad', 'ad', 'adi', 'adisoyadi', 'isim', 'ogretmen', 'ogretmenadi']);
const EMAIL_HEADER_ALIASES = new Set(['eposta', 'email', 'mail', 'epostaadresi']);

export const TEACHER_INVITE_TEMPLATE: string[][] = [
  ['ad soyad', 'e-posta'],
  ['Ayşe Yılmaz', 'ayse@ornek.com']
];

export type TeacherInviteRowStatus = 'send' | 'renew' | 'accepted' | 'invalid' | 'duplicate';

export interface ClassifiedTeacherInviteRow {
  displayName: string;
  email: string;
  normalizedEmail: string;
  status: TeacherInviteRowStatus;
  label: 'Gönderilecek' | 'Yenilenecek' | 'Zaten katıldı' | 'E-posta geçersiz' | 'Dosyada tekrar';
  sendable: boolean;
}

export interface ClassifiedTeacherInviteResult {
  rows: ClassifiedTeacherInviteRow[];
  missingEmailColumn: boolean;
  counts: {
    send: number;
    renew: number;
    accepted: number;
    invalid: number;
    duplicate: number;
    sendable: number;
  };
}

/** Fold Turkish letters, case, spaces and punctuation so spreadsheet header matching is tolerant. */
function foldHeaderKey(value: string): string {
  return value
    .replace(/^\uFEFF/, '')
    .replace(/[İIı]/g, 'i')
    .replace(/[Şş]/g, 's')
    .replace(/[Ğğ]/g, 'g')
    .replace(/[Üü]/g, 'u')
    .replace(/[Öö]/g, 'o')
    .replace(/[Çç]/g, 'c')
    .toLowerCase()
    .normalize('NFKD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/[\s\-_.:/()]+/g, '');
}

function isValidInviteEmail(value: string): boolean {
  return value.length > 0 && value.length <= 320 && /^[^\s@]+@[^\s@.]+(?:\.[^\s@.]+)+$/.test(value);
}

/**
 * Parses and classifies teacher invitation rows from an Excel/CSV sheet against existing invitations.
 * Skips completely empty rows, detects name/e-mail columns tolerantly, and marks duplicates/invalid/existing rows.
 */
export function classifyTeacherInviteRows(
  rows: readonly (readonly string[])[],
  invitations: readonly Pick<PanelTeacherInvitation, 'email' | 'status'>[]
): ClassifiedTeacherInviteResult {
  const nonEmpty = rows.filter(row => row.some(cell => (cell ?? '').trim() !== ''));
  const emptyCounts = { send: 0, renew: 0, accepted: 0, invalid: 0, duplicate: 0, sendable: 0 };
  if (!nonEmpty.length) return { rows: [], missingEmailColumn: false, counts: emptyCounts };

  const first = nonEmpty[0];
  let emailCol = first.findIndex(cell => EMAIL_HEADER_ALIASES.has(foldHeaderKey(cell ?? '')));
  let nameCol = first.findIndex(cell => NAME_HEADER_ALIASES.has(foldHeaderKey(cell ?? '')));
  let startIndex = 1;

  if (emailCol < 0) {
    // Headerless fallback: if the first row already contains an e-mail address and no known header, treat it as data.
    const guessEmailCol = nameCol < 0 ? first.findIndex(cell => (cell ?? '').includes('@')) : -1;
    if (guessEmailCol >= 0) {
      emailCol = guessEmailCol;
      nameCol = first.length > 1 ? (guessEmailCol === 0 ? 1 : 0) : -1;
      startIndex = 0;
    } else {
      return { rows: [], missingEmailColumn: true, counts: emptyCounts };
    }
  }

  const acceptedEmails = new Set<string>();
  const pendingEmails = new Set<string>();
  for (const invitation of invitations) {
    const normalized = (invitation.email ?? '').trim().toLowerCase();
    if (!normalized) continue;
    if (invitation.status === 'Accepted') acceptedEmails.add(normalized);
    else if (invitation.status === 'Pending' || invitation.status === 'Expired') pendingEmails.add(normalized);
  }

  const seenEmails = new Set<string>();
  const classified: ClassifiedTeacherInviteRow[] = [];
  const counts = { send: 0, renew: 0, accepted: 0, invalid: 0, duplicate: 0, sendable: 0 };

  for (const row of nonEmpty.slice(startIndex)) {
    const displayName = nameCol >= 0 ? (row[nameCol] ?? '').trim() : '';
    const email = (row[emailCol] ?? '').trim();
    const normalizedEmail = email.toLowerCase();

    if (!isValidInviteEmail(normalizedEmail)) {
      counts.invalid++;
      classified.push({ displayName, email, normalizedEmail, status: 'invalid', label: 'E-posta geçersiz', sendable: false });
      continue;
    }
    if (seenEmails.has(normalizedEmail)) {
      counts.duplicate++;
      classified.push({ displayName, email, normalizedEmail, status: 'duplicate', label: 'Dosyada tekrar', sendable: false });
      continue;
    }
    seenEmails.add(normalizedEmail);

    if (acceptedEmails.has(normalizedEmail)) {
      counts.accepted++;
      classified.push({ displayName, email, normalizedEmail, status: 'accepted', label: 'Zaten katıldı', sendable: false });
    } else if (pendingEmails.has(normalizedEmail)) {
      counts.renew++;
      counts.sendable++;
      classified.push({ displayName, email, normalizedEmail, status: 'renew', label: 'Yenilenecek', sendable: true });
    } else {
      counts.send++;
      counts.sendable++;
      classified.push({ displayName, email, normalizedEmail, status: 'send', label: 'Gönderilecek', sendable: true });
    }
  }

  return { rows: classified, missingEmailColumn: false, counts };
}

function decodeCsvBytes(bytes: Uint8Array): string {
  try { return new TextDecoder('utf-8', { fatal: true }).decode(bytes); }
  catch { return new TextDecoder('windows-1254').decode(bytes); }
}

/** Bulk teacher invitations from Excel/CSV (15.12.2026): shared by Öğretmenler and the setup guide. */
@Component({
  selector: 'course-teacher-bulk-invite',
  standalone: true,
  styleUrl: '../panel.scss',
  styles: `
    .bulk-counts { margin: 0; font-size: 13px; }
    .bulk-preview { max-height: 260px; overflow: auto; border: 1px solid var(--ds-line); border-radius: 8px; }
    .bulk-preview th, .bulk-preview td { padding: 8px 10px; font-size: 13px; }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <section class="card card-pad stack" style="gap: 14px" aria-labelledby="bulk-invite-title">
      <h2 id="bulk-invite-title">Toplu davet (Excel)</h2>
      <p class="muted" style="margin: 0; font-size: 14px">Excel (.xlsx) ya da CSV dosyanızı seçin. İlk satırda <strong>ad soyad</strong> ve <strong>e-posta</strong> başlıkları olmalı; göndermeden önce önizlemeyi görebilirsiniz.</p>
      <div><button type="button" class="btn-secondary btn-small" [disabled]="busy()" (click)="teacherTemplate()">Şablonu indir (Excel)</button></div>
      <div class="file-pick">
        <input id="bulk-teacher-file" class="file-pick__input" type="file" [accept]="bulkAccept" [disabled]="busy()" (change)="pickBulkFile($event)">
        <label for="bulk-teacher-file" class="btn-secondary btn-small file-pick__button">Dosya seç</label>
        <span class="file-pick__name" aria-live="polite">{{ bulkFileName() || 'Dosya seçilmedi' }}</span>
      </div>
      @if (bulkError()) { <p class="alert" role="alert" style="margin: 0">{{ bulkError() }}</p> }
      @if (bulkSummary()) { <p class="notice" role="status" aria-live="polite" style="margin: 0">{{ bulkSummary() }}</p> }
      @if (bulkPreview(); as preview) {
        @if (preview.missingEmailColumn) {
          <p class="alert" role="alert" style="margin: 0">Dosyada e-posta sütunu bulunamadı. Şablonu indirip ilk satırda "ad soyad" ve "e-posta" başlıklarını kullanın.</p>
        } @else if (!preview.rows.length) {
          <p class="muted" role="status" aria-live="polite" style="margin: 0">Dosyada davet edilecek satır bulunamadı.</p>
        } @else {
          <p class="bulk-counts muted" aria-live="polite">{{ bulkCountsLine(preview) }}</p>
          @if (bulkTooMany()) {
            <p class="alert" role="alert" style="margin: 0">Tek seferde en çok 100 öğretmen davet edilebilir.</p>
          }
          <div class="table-wrap bulk-preview">
            <table>
              <thead><tr><th scope="col">Ad soyad</th><th scope="col">E-posta</th><th scope="col">Durum</th></tr></thead>
              <tbody>
                @for (row of preview.rows; track $index) {
                  <tr>
                    <td>{{ row.displayName || '–' }}</td>
                    <td>{{ row.email || '–' }}</td>
                    <td><span [class]="'badge ' + bulkBadgeClass(row.status)">{{ row.label }}</span></td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          <div class="actions">
            <button type="button" class="btn" [disabled]="busy() || !preview.counts.sendable || bulkTooMany()" (click)="sendBulk()">
              {{ preview.counts.sendable }} daveti gönder
            </button>
            <button type="button" class="btn-quiet" [disabled]="busy()" (click)="clearBulk()">Temizle</button>
          </div>
        }
      }
    </section>
  `
})
export class TeacherBulkInviteComponent {
  @Output() readonly sent = new EventEmitter<void>();
  readonly state = inject(CoursePanelState);
  private readonly api = inject(CoursePanelApi);

  readonly busy = signal(false);
  private readonly loadedInvitations = signal<PanelTeacherInvitation[]>([]);
  readonly bulkAccept = `${EXCEL_ACCEPT},.csv,text/csv`;
  readonly bulkFileName = signal('');
  readonly bulkRawRows = signal<string[][] | null>(null);
  readonly bulkPreview = computed(() => {
    const rows = this.bulkRawRows();
    const invitations = this.state.invitations().length ? this.state.invitations() : this.loadedInvitations();
    return rows ? classifyTeacherInviteRows(rows, invitations) : null;
  });
  readonly bulkTooMany = computed(() => (this.bulkPreview()?.counts.sendable ?? 0) > MAX_BULK_INVITES);
  readonly bulkError = signal('');
  readonly bulkSummary = signal('');

  constructor() {
    effect(() => {
      const id = this.state.id();
      this.state.version();
      untracked(() => void this.loadInvitations(id));
    });
  }

  private async loadInvitations(id: string): Promise<void> {
    if (!id || typeof this.api.teacherInvitations !== 'function') return;
    this.loadedInvitations.set(await this.api.teacherInvitations(id).catch(() => [] as PanelTeacherInvitation[]));
  }

  /** Downloads the Excel template for bulk teacher invitations. */
  teacherTemplate(): void { saveXlsx(TEACHER_INVITE_TEMPLATE, 'ogretmen-listesi-sablonu.xlsx', 'Öğretmenler'); }

  async pickBulkFile(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    this.bulkRawRows.set(null);
    this.bulkError.set('');
    this.bulkSummary.set('');
    this.bulkFileName.set(file?.name ?? '');
    if (!file) return;
    if (file.size > 1_000_000) {
      this.bulkError.set('Dosya en çok 1 MB olabilir.');
      input.value = '';
      return;
    }
    try {
      const bytes = await blobBytes(file);
      let rows: string[][];
      if (isXlsx(bytes)) {
        rows = await xlsxToRows(bytes);
      } else if (bytes.length > 7 && bytes[0] === 0xD0 && bytes[1] === 0xCF) {
        throw new Error('Eski Excel (.xls) dosyası okunamıyor. Excel\'de "Farklı kaydet → Excel Çalışma Kitabı (.xlsx)" ile kaydedin.');
      } else {
        rows = csvToRows(decodeCsvBytes(bytes));
      }
      this.bulkRawRows.set(rows);
    } catch (error) {
      this.bulkError.set(error instanceof Error ? error.message : 'Dosya okunamadı.');
    } finally {
      // Allow choosing the same file again after fixing it.
      input.value = '';
    }
  }

  clearBulk(): void {
    this.bulkRawRows.set(null);
    this.bulkFileName.set('');
    this.bulkError.set('');
    this.bulkSummary.set('');
  }

  bulkBadgeClass(status: TeacherInviteRowStatus): string {
    if (status === 'send') return 'ok';
    if (status === 'renew' || status === 'duplicate') return 'warn';
    if (status === 'invalid') return 'bad';
    return '';
  }

  bulkCountsLine(preview: ClassifiedTeacherInviteResult): string {
    const { send, renew, accepted, invalid, duplicate } = preview.counts;
    const parts = [`${send} gönderilecek`, `${renew} yenilenecek`];
    if (accepted) parts.push(`${accepted} zaten katıldı`);
    if (invalid) parts.push(`${invalid} geçersiz`);
    if (duplicate) parts.push(`${duplicate} tekrar`);
    return parts.join(', ');
  }

  async sendBulk(): Promise<void> {
    const preview = this.bulkPreview();
    if (!preview || !preview.counts.sendable || preview.counts.sendable > MAX_BULK_INVITES) return;
    const items = preview.rows
      .filter(row => row.sendable)
      .map(row => ({
        id: crypto.randomUUID(),
        email: row.normalizedEmail,
        displayName: row.displayName ? row.displayName.slice(0, 200) : null
      }));
    this.busy.set(true);
    this.bulkError.set('');
    this.bulkSummary.set('');
    try {
      const result = await this.api.inviteTeachersBulk(this.state.id(), items);
      this.bulkRawRows.set(null);
      this.bulkFileName.set('');
      this.bulkSummary.set(`${result.sent} davet gönderildi, ${result.renewed} yenilendi, ${result.skipped} atlandı`);
      await this.state.refreshLists();
      await this.loadInvitations(this.state.id());
      this.sent.emit();
    } catch (error) {
      this.bulkError.set(problemText(error));
    } finally {
      this.busy.set(false);
    }
  }
}
