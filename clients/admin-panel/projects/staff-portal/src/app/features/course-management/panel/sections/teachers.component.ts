import { EXCEL_ACCEPT, blobBytes, csvToRows, isXlsx, saveXlsx, xlsxToRows } from '../../../../../../../../src/app/shared/spreadsheet';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CourseInvitation, CourseManagementService, TeacherAvailabilityWindow, TeacherTimeOff } from '../../course-management.service';
import { CoursePanelApi, PanelTeacherInvitation } from '../panel-api.service';
import { CoursePanelState, formatDate, formatDateTime, problemText } from '../panel-state';
import { PanelConfirm } from '../panel-confirm';

const WEEKDAYS = ['Pazartesi', 'Salı', 'Çarşamba', 'Perşembe', 'Cuma', 'Cumartesi', 'Pazar'];
const MAX_BULK_INVITES = 100;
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

/** Öğretmenler: invite by e-mail, see who is in, their weekly hours and leave. Owner only. */
@Component({
  selector: 'course-teachers-section',
  standalone: true,
  imports: [FormsModule],
  styleUrl: '../panel.scss',
  template: `
    <header class="page-head"><div><h1>Öğretmenler</h1><p>Öğretmenler e-postayla gelen davetle katılır; yalnız kendi derslerini görürler.</p></div></header>
    @if (notice()) { <p class="notice" role="status">{{ notice() }}</p> }
    @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
    <div class="row">
      <div class="grow stack">
        <section class="card" aria-labelledby="teacher-list-title">
          <div class="card-head"><h2 id="teacher-list-title">Kurumdakiler</h2></div>
          <div class="table-wrap"><table>
            <thead><tr><th scope="col">Ad</th><th scope="col">Rol</th><th scope="col">Haftalık saatler</th><th scope="col"><span class="sr-only">İşlem</span></th></tr></thead>
            <tbody>
              @for (member of activeMembers(); track member.userId) {
                <tr>
                  <th scope="row">{{ member.displayName ?? 'Adı girilmemiş' }}</th>
                  <td>{{ member.role === 'Owner' ? 'Kurum sahibi' : 'Öğretmen' }}</td>
                  <td>{{ hoursLine(member.userId) }}</td>
                  <td class="right">@if (member.role === 'Teacher' && !state.readOnly()) {
                    <button type="button" class="btn-quiet" (click)="revoke(member.userId)">Kurumdan çıkar</button> }</td>
                </tr>
              }
            </tbody>
          </table></div>
        </section>
        @if (invitations().length || emailInvitations().length) {
          <section class="card" aria-labelledby="invite-list-title">
            <div class="card-head"><h2 id="invite-list-title">Davetler</h2></div>
            <ul class="plain">
              @for (invitation of emailInvitations(); track invitation.id) {
                <li><span><strong>{{ invitation.displayName || invitation.email }}</strong>@if (invitation.displayName) {<span class="muted">{{ ' (' + invitation.email + ')' }}</span>}{{ ' ' + statusLine(invitation) }}</span>
                  @if (!state.readOnly() && (invitation.status === 'Pending' || invitation.status === 'Expired')) {
                    <span><button type="button" class="btn-quiet" (click)="resend(invitation)">Yeniden gönder</button>
                    @if (invitation.status === 'Pending') { <button type="button" class="btn-quiet" (click)="cancelEmail(invitation)">Daveti geri al</button> }</span>
                  }</li>
              }
              @for (invitation of invitations(); track invitation.id) {
                <li><span>Hesaba gönderildi, {{ date(invitation.expiresAt) }} tarihine kadar geçerli</span>
                  @if (!state.readOnly()) { <button type="button" class="btn-quiet" (click)="cancel(invitation)">Daveti geri al</button> }</li>
              }
            </ul>
          </section>
        }
        <section class="card" aria-labelledby="leave-title">
          <div class="card-head"><h2 id="leave-title">İzinler</h2><span class="muted">Önümüzdeki 90 gün</span></div>
          <ul class="plain">
            @for (item of timeOff(); track item.id) {
              <li><span><strong>{{ state.teacherName(item.teacherUserId) }}</strong> {{ dateTime(item.startsAt) }} – {{ dateTime(item.endsAt) }}{{ item.reason ? ', ' + item.reason : '' }}</span>
                @if (!state.readOnly()) { <button type="button" class="btn-quiet" (click)="removeLeave(item)">Kaldır</button> }</li>
            } @empty { <li class="muted">Kayıtlı izin yok. Takvimde sağ tıklayarak izin ekleyebilirsiniz.</li> }
          </ul>
        </section>
      </div>
      @if (!state.readOnly()) {
        <div class="side stack">
          <form class="card card-pad stack" style="gap: 14px" (ngSubmit)="invite()">
            <h2>Öğretmen davet et</h2>
            <label class="field">Öğretmenin adı soyadı<input name="inviteName" [(ngModel)]="inviteName" maxlength="200" autocomplete="off">
              <span class="hint">Kabul etmeden de bu adla gruplara ve derslere öğretmen olarak seçebilirsiniz.</span></label>
            <label class="field">Öğretmenin e-posta adresi<input type="email" name="email" [(ngModel)]="email" autocomplete="off">
              <span class="hint">Bu adrese davet bağlantısı gider. Hesabı yoksa bağlantıdan birkaç adımda açar.</span></label>
            <div><button type="submit" class="btn" [disabled]="busy() || !email.includes('@')">Davet gönder</button></div>
          </form>
          @if (state.isOwner()) {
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
          }
          <form class="card card-pad stack" style="gap: 14px" (ngSubmit)="addHours()">
            <h2>Haftalık çalışma saati</h2>
            <p class="muted" style="margin: 0; font-size: 14px">Saat tanımlanan öğretmene yalnız bu saatlerde ders konabilir.</p>
            <label class="field">Öğretmen<select name="teacher" [(ngModel)]="hoursTeacher">
              @for (member of activeMembers(); track member.userId) { <option [value]="member.userId">{{ state.teacherName(member.userId) }}</option> }</select></label>
            <label class="field">Gün<select name="weekday" [(ngModel)]="weekday">@for (name of weekdays; track name; let i = $index) { <option [ngValue]="i">{{ name }}</option> }</select></label>
            <div class="form-grid"><label class="field">Başlangıç<input type="time" name="from" [(ngModel)]="from"></label>
              <label class="field">Bitiş<input type="time" name="to" [(ngModel)]="to"></label></div>
            <div><button type="submit" class="btn-secondary" [disabled]="busy() || !hoursTeacher || to <= from">Saati ekle</button></div>
            @if (windowsOf(hoursTeacher).length) {
              <ul class="plain">@for (window of windowsOf(hoursTeacher); track window.id) {
                <li><span>{{ weekdays[window.weekday] }} {{ window.startTime.slice(0, 5) }}–{{ window.endTime.slice(0, 5) }}</span>
                  <button type="button" class="btn-quiet" (click)="removeHours(window)">Kaldır</button></li> }</ul>
            }
          </form>
        </div>
      }
    </div>
  `,
  styles: `
    .plain { list-style: none; margin: 0; padding: 0; }
    .plain li { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 8px; padding: 10px 20px; border-top: 1px solid var(--ds-line); }
    .side .plain li { padding: 8px 0; }
    .bulk-counts { margin: 0; font-size: 13px; }
    .bulk-preview { max-height: 260px; overflow: auto; border: 1px solid var(--ds-line); border-radius: 8px; }
    .bulk-preview th, .bulk-preview td { padding: 8px 10px; font-size: 13px; }
  `
})
export class TeachersSectionComponent {
  readonly state = inject(CoursePanelState);
  private readonly confirm = inject(PanelConfirm);
  private readonly api = inject(CoursePanelApi);
  private readonly service = inject(CourseManagementService);
  readonly weekdays = WEEKDAYS;
  readonly invitations = signal<CourseInvitation[]>([]);
  readonly allEmailInvitations = signal<PanelTeacherInvitation[]>([]);
  readonly emailInvitations = signal<PanelTeacherInvitation[]>([]);
  readonly availability = signal<TeacherAvailabilityWindow[]>([]);
  readonly timeOff = signal<TeacherTimeOff[]>([]);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly bulkAccept = `${EXCEL_ACCEPT},.csv,text/csv`;
  readonly bulkFileName = signal('');
  readonly bulkRawRows = signal<string[][] | null>(null);
  readonly bulkPreview = computed(() => {
    const rows = this.bulkRawRows();
    return rows ? classifyTeacherInviteRows(rows, this.allEmailInvitations()) : null;
  });
  readonly bulkTooMany = computed(() => (this.bulkPreview()?.counts.sendable ?? 0) > MAX_BULK_INVITES);
  readonly bulkError = signal('');
  readonly bulkSummary = signal('');
  readonly date = formatDate;
  readonly dateTime = formatDateTime;
  email = ''; inviteName = ''; hoursTeacher = ''; weekday = 0; from = '09:00'; to = '18:00';

  constructor() { effect(() => { this.state.id(); this.state.version(); untracked(() => void this.load()); }); }

  activeMembers() { return this.state.members().filter(member => member.isActive && member.role !== 'Student'); }
  windowsOf(userId: string) { return this.availability().filter(window => window.teacherUserId === userId).sort((a, b) => a.weekday - b.weekday || a.startTime.localeCompare(b.startTime)); }
  hoursLine(userId: string): string {
    const windows = this.windowsOf(userId);
    return windows.length ? windows.map(window => `${WEEKDAYS[window.weekday].slice(0, 3)} ${window.startTime.slice(0, 5)}–${window.endTime.slice(0, 5)}`).join(', ') : 'Sınır yok';
  }

  async load(): Promise<void> {
    const id = this.state.id();
    if (!id) return;
    try {
      const [invitations, availability, timeOff, emailInvitations] = await Promise.all([
        this.service.getInvitations(id), this.service.getTeacherAvailability(id), this.service.getTeacherTimeOff(id),
        this.api.teacherInvitations(id).catch(() => [] as PanelTeacherInvitation[])]);
      this.invitations.set(invitations.filter(item => item.status === 'Pending' && item.role === 'Teacher'));
      // Keep the full invitation list for bulk classification (including accepted invitations).
      this.allEmailInvitations.set(emailInvitations);
      // Accepted invitations show up among the members; the rest stay here so they can be sent again.
      this.emailInvitations.set(emailInvitations.filter(item => item.status !== 'Accepted' && item.status !== 'Cancelled'));
      this.availability.set(availability);
      this.timeOff.set(timeOff);
      if (!this.hoursTeacher) this.hoursTeacher = this.activeMembers()[0]?.userId ?? '';
    } catch (error) { this.error.set(problemText(error, 'Öğretmen bilgileri yüklenemedi.')); }
  }

  private async act(work: () => Promise<void>, done: string): Promise<void> {
    this.busy.set(true); this.error.set('');
    try { await work(); this.notice.set(done); await this.state.refreshLists(); await this.load(); }
    catch (error) { this.error.set(problemText(error)); }
    finally { this.busy.set(false); }
  }

  invite(): Promise<void> {
    return this.act(async () => {
      await this.api.inviteTeacher(this.state.id(), this.email.trim(), this.inviteName.trim() || null);
      this.email = ''; this.inviteName = '';
    }, 'Davet gönderildi. Kabul etmesini beklemeden ona grup ve ders verebilirsiniz; kabul edince hepsi onun olur.');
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
    this.error.set('');
    try {
      const result = await this.api.inviteTeachersBulk(this.state.id(), items);
      this.bulkRawRows.set(null);
      this.bulkFileName.set('');
      this.bulkSummary.set(`${result.sent} davet gönderildi, ${result.renewed} yenilendi, ${result.skipped} atlandı`);
      await this.state.refreshLists();
      await this.load();
    } catch (error) {
      this.bulkError.set(problemText(error));
    } finally {
      this.busy.set(false);
    }
  }
  statusLine(invitation: PanelTeacherInvitation): string {
    return invitation.status === 'Expired' ? 'süresi doldu' : `bekliyor, ${this.date(invitation.expiresAt)} tarihine kadar geçerli`;
  }
  resend(invitation: PanelTeacherInvitation): Promise<void> {
    return this.act(() => this.api.inviteTeacher(this.state.id(), invitation.email, invitation.displayName).then(() => undefined), 'Davet yeniden gönderildi; önceki bağlantı artık açılmaz.');
  }
  async cancelEmail(invitation: PanelTeacherInvitation): Promise<void> {
    // Work given to the invited teacher stays on the cancelled invitation: say so, and where to hand it to someone else.
    const groups = this.state.groups().filter(group => group.teacherUserId === invitation.id).length;
    const message = groups
      ? `${invitation.displayName || invitation.email} adlı davetliye verilen ${groups} grup öğretmensiz kalır. Geri aldıktan sonra Kurslar ve gruplar bölümünden bu grupları başka bir öğretmene verin.`
      : `${invitation.displayName || invitation.email} için gönderilen davet geri alınsın mı? Bağlantı artık açılmaz.`;
    if (!await this.confirm.ask(message, { title: 'Daveti geri al', confirmText: 'Daveti geri al', danger: true })) return;
    return this.act(() => this.api.cancelTeacherInvitation(this.state.id(), invitation.id), 'Davet geri alındı.');
  }
  cancel(invitation: CourseInvitation): Promise<void> {
    return this.act(() => this.service.cancel(this.state.id(), invitation.id).then(() => undefined), 'Davet geri alındı.');
  }
  async revoke(userId: string): Promise<void> {
    if (!await this.confirm.ask(`${this.state.teacherName(userId)} kurumdan çıkarılır. Geçmiş dersleri ve yoklamaları kalır.`,
      { title: 'Öğretmen kurumdan çıkarılsın mı?', confirmText: 'Kurumdan çıkar', danger: true })) return;
    return this.act(() => this.service.revoke(this.state.id(), userId).then(() => undefined), 'Öğretmen kurumdan çıkarıldı.');
  }
  async addHours(): Promise<void> {
    // Once a teacher has working hours, lessons outside them stay but no new ones can be added there; say how many
    // planned lessons that is before saving (20.11.2026 live test: hours were added over lessons without a word).
    const outside = await this.lessonsOutside().catch(() => 0);
    if (outside > 0 && !await this.confirm.ask(
      `${this.state.teacherName(this.hoursTeacher)} öğretmeninin önümüzdeki 60 gündeki ${outside} dersi bu çalışma saatlerinin dışında kalıyor. Dersler yerinde kalır, iptal edilmez; ama bu saatlere yeni ders eklenemez.`,
      { title: 'Planlı dersler çalışma saati dışında kalacak', confirmText: 'Yine de ekle' })) return;
    return this.act(() => this.service.createTeacherAvailability(this.state.id(), this.hoursTeacher, this.weekday, this.from, this.to, 'Europe/Istanbul')
      .then(() => undefined), 'Çalışma saati eklendi.');
  }
  /** Planned lessons of the chosen teacher in the next 60 days that fall outside the hours with the new one added. */
  private async lessonsOutside(): Promise<number> {
    const toMinutes = (value: string) => Number(value.slice(0, 2)) * 60 + Number(value.slice(3, 5));
    const windows = [...this.windowsOf(this.hoursTeacher).map(window => ({ weekday: window.weekday, from: toMinutes(window.startTime), to: toMinutes(window.endTime) })),
      { weekday: this.weekday, from: toMinutes(this.from), to: toMinutes(this.to) }];
    const now = Date.now();
    const lessons = await this.api.lessons(this.state.id(), new Date(now), new Date(now + 60 * 86_400_000));
    const local = (value: string) => new Date(new Date(value).getTime() + 3 * 3_600_000);
    return lessons.filter(lesson => lesson.teacherUserId === this.hoursTeacher && lesson.status === 'Scheduled').filter(lesson => {
      const start = local(lesson.startsAt); const end = local(lesson.endsAt);
      const weekday = (start.getUTCDay() + 6) % 7;
      const from = start.getUTCHours() * 60 + start.getUTCMinutes(); const to = end.getUTCHours() * 60 + end.getUTCMinutes() || 24 * 60;
      return !windows.some(window => window.weekday === weekday && window.from <= from && to <= window.to);
    }).length;
  }
  removeHours(window: TeacherAvailabilityWindow): Promise<void> {
    return this.act(() => this.service.deleteTeacherAvailability(this.state.id(), window.id).then(() => undefined), 'Çalışma saati kaldırıldı.');
  }
  removeLeave(item: TeacherTimeOff): Promise<void> {
    return this.act(() => this.service.deleteTeacherTimeOff(this.state.id(), item.id).then(() => undefined), 'İzin kaldırıldı.');
  }
}
