import { Component, EventEmitter, Output, computed, effect, inject, signal, untracked, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  AnnouncementAudience, AnnouncementTarget, CoursePanelApi, PanelAnnouncement, PanelAnnouncementAudience, PanelStudentRow
} from '../panel-api.service';
import { PanelConfirm } from '../panel-confirm';
import { CoursePanelState, PanelSection, formatDateTime, problemText, sameStudentName } from '../panel-state';

const TARGETS: { value: AnnouncementTarget; label: string; ownerOnly: boolean }[] = [
  { value: 1, label: 'Tüm kurum', ownerOnly: true },
  { value: 2, label: 'Bir kurs', ownerOnly: true },
  { value: 3, label: 'Bir grup', ownerOnly: false },
  { value: 4, label: 'Bir öğrenci', ownerOnly: false }
];
const AUDIENCES: { value: AnnouncementAudience; label: string }[] = [
  { value: 1, label: 'Velilere' }, { value: 2, label: 'Öğrencilere' }, { value: 3, label: 'Öğrencilere ve velilere' }
];
const AUDIENCE_LABEL: Record<string, string> = { Guardians: 'Velilere', Student: 'Öğrencilere', Both: 'Öğrencilere ve velilere' };
const TARGET_LABEL: Record<string, string> = { Workspace: 'Tüm kurum', Course: 'Kurs', Group: 'Grup', Student: 'Öğrenci' };
export const TITLE_MAX = 120;
export const BODY_MAX = 4000;

/** The e-mail paragraphs of a text: a blank line starts a new one (same rule as the server). */
export function announcementParagraphs(body: string): string[] {
  return body.replace(/\r\n/g, '\n').trim().split('\n\n').map(item => item.trim()).filter(Boolean);
}

/** One line about who the announcement reaches; addresses themselves are never shown. */
export function audienceSummary(audience: PanelAnnouncementAudience): string {
  if (!audience.studentCount) return 'Bu seçimde aktif öğrenci yok.';
  const parts = [`${audience.studentCount} öğrenciden ${audience.reachableStudentCount} öğrenciye ulaşır, ${audience.addressCount} e-posta adresi.`];
  if (audience.noAddressStudentCount) parts.push(`${audience.noAddressStudentCount} öğrencinin bu alıcılar için kayıtlı e-postası yok.`);
  if (audience.mutedStudentCount) parts.push(`${audience.mutedStudentCount} öğrenci için e-postalar kapalı.`);
  return parts.join(' ');
}

/** Delivery state of a sent announcement, for its row in the list. */
export function deliverySummary(item: PanelAnnouncement): string {
  const parts: string[] = [];
  if (item.pendingCount) parts.push(`${item.pendingCount} öğrenci için sırada`);
  if (item.sentCount) parts.push(`${item.recipientCount} adrese gönderildi`);
  if (item.failedRecipientCount) parts.push(`${item.failedRecipientCount} adrese ulaşmadı`);
  if (item.skippedCount) parts.push(`${item.skippedCount} öğrenci için gönderilmedi`);
  return parts.length ? parts.join(', ') + '.' : 'Gönderim bekleniyor.';
}

/**
 * Duyurular (MaxKampüs veli planı, Aşama 1, 18.12.2026): a written announcement goes by e-mail to the students and/or
 * guardians of the whole institution, a course, a group or one student. The owner writes to any of them; a teacher to
 * their own groups and students (the server checks). It needs the owner's consent statement under Ayarlar › E-postalar.
 */
@Component({
  selector: 'course-announcements-section',
  standalone: true,
  imports: [FormsModule],
  styleUrl: '../panel.scss',
  template: `
    <header class="page-head"><div><h1>Duyurular</h1><p>Öğrencilere ve velilere e-postayla duyuru gönderin.</p></div></header>
    @if (notice()) { <p class="notice" role="status">{{ notice() }}</p> }
    @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
    @if (audience() && !audience()!.consentConfirmed) {
      <p class="banner" role="status">Duyuru gönderilebilmesi için kurum sahibinin Ayarlar › E-postalar bölümünde öğrencileri ve velileri bilgilendirdiğini onaylaması gerekir.
        @if (state.isOwner()) { <button type="button" class="btn-quiet" (click)="navigate.emit('settings')">Ayarlar'a git</button> }</p>
    }
    <div class="row">
      <section class="card card-pad grow stack" style="gap: 16px" aria-labelledby="announcement-form-title">
        <h2 id="announcement-form-title">Yeni duyuru</h2>
        <div class="row" style="gap: 14px">
          <label class="field" style="flex: 1 1 200px">Kime ilgili
            <select [ngModel]="target()" (ngModelChange)="pickTarget($event)" [disabled]="state.readOnly()">
              @for (item of targets(); track item.value) { <option [ngValue]="item.value">{{ item.label }}</option> }
            </select></label>
          @switch (target()) {
            @case (2) {
              <label class="field" style="flex: 1 1 200px">Kurs<select [ngModel]="targetId()" (ngModelChange)="pickTargetId($event)">
                <option [ngValue]="''" disabled>Kurs seçin</option>
                @for (course of state.courses(); track course.id) { <option [ngValue]="course.id">{{ course.name }}</option> }</select></label>
            }
            @case (3) {
              <label class="field" style="flex: 1 1 200px">Grup<select [ngModel]="targetId()" (ngModelChange)="pickTargetId($event)">
                <option [ngValue]="''" disabled>Grup seçin</option>
                @for (group of groups(); track group.id) { <option [ngValue]="group.id">{{ group.name }}</option> }</select></label>
            }
            @case (4) {
              <label class="field" style="flex: 1 1 200px">Öğrenci<input [ngModel]="studentName()" (ngModelChange)="findStudents($event)"
                list="announcement-students" autocomplete="off" placeholder="Adını yazın">
                <datalist id="announcement-students">@for (student of studentOptions(); track student.id) { <option [value]="student.displayName"></option> }</datalist></label>
            }
          }
          <label class="field" style="flex: 1 1 200px">Alıcılar
            <select [ngModel]="audienceValue()" (ngModelChange)="pickAudience($event)" [disabled]="state.readOnly()">
              @for (item of audiences; track item.value) { <option [ngValue]="item.value">{{ item.label }}</option> }
            </select></label>
        </div>
        @if (audience(); as reach) { <p class="muted" role="status" style="margin: 0">{{ summary(reach) }}</p> }
        <label class="field">Başlık<input [(ngModel)]="title" [maxlength]="titleMax" placeholder="Örneğin: Veli toplantısı" [disabled]="state.readOnly()">
          <span class="hint">E-postanın konusu olur.</span></label>
        <label class="field">Metin<textarea [(ngModel)]="body" [maxlength]="bodyMax" rows="8" [disabled]="state.readOnly()"
          placeholder="Duyurunuzu yazın. Boş bir satır yeni paragraf başlatır."></textarea>
          <span class="hint">{{ body.length }} / {{ bodyMax }} karakter</span></label>
        <div class="actions">
          <button type="button" class="btn" (click)="send()" [disabled]="!canSend()">Duyuruyu gönder</button>
          <button type="button" class="btn-secondary" (click)="showPreview.set(!showPreview())" [disabled]="!title.trim() && !body.trim()">
            {{ showPreview() ? 'Önizlemeyi kapat' : 'Önizleme' }}</button>
        </div>
        <p class="muted" style="margin: 0; font-size: 14px">Kurum bir günde en fazla {{ audience()?.dailyLimit ?? 10 }} duyuru gönderebilir.
          Gönderilen duyuru geri alınamaz. E-postalardan çıkan adreslere ve e-postaları kapatılan öğrencilere gönderilmez.</p>
      </section>
      @if (showPreview()) {
        <section class="card card-pad side preview" aria-labelledby="announcement-preview-title">
          <h2 id="announcement-preview-title" class="sr-only">E-posta önizlemesi</h2>
          <p class="muted" style="margin: 0 0 4px; font-size: 14px">{{ state.workspace()?.name }}</p>
          <h3 style="margin: 0 0 12px">{{ title.trim() || 'Başlık' }}</h3>
          @for (paragraph of paragraphs(); track $index) { <p style="white-space: pre-line">{{ paragraph }}</p> }
          <hr><p class="muted" style="font-size: 12px; margin: 0">E-postanın sonunda e-postalardan çıkma bağlantısı bulunur.</p>
        </section>
      }
    </div>

    <section class="card" aria-labelledby="announcement-list-title" style="margin-top: 20px">
      <div class="card-head"><h2 id="announcement-list-title">Gönderilen duyurular</h2>
        @if (!state.isOwner()) { <span class="muted">Yalnızca sizin gönderdikleriniz</span> }</div>
      <ul class="announcements">
        @for (item of sent(); track item.id) {
          <li>
            <details>
              <summary><strong>{{ item.title }}</strong>
                <span class="muted">{{ dateTime(item.sentAt) }} · {{ targetLabel(item) }} · {{ audienceText(item) }}</span></summary>
              <p style="white-space: pre-line">{{ item.body }}</p>
            </details>
            <span class="muted">{{ delivery(item) }}</span>
          </li>
        } @empty { <li class="empty">Henüz duyuru gönderilmedi.</li> }
      </ul>
      @if (hasMore()) { <div style="padding: 0 20px 16px"><button type="button" class="btn-quiet" (click)="loadMore()">Daha eski duyurular</button></div> }
    </section>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .announcements { list-style: none; margin: 0; padding: 0 20px 12px; }
    .announcements li { display: flex; flex-direction: column; gap: 4px; padding: 12px 0; border-top: 1px solid var(--ds-line, #D6DAE0); }
    .announcements li:first-child { border-top: 0; }
    .announcements summary { cursor: pointer; display: flex; flex-wrap: wrap; gap: 4px 12px; align-items: baseline; min-height: 32px; }
    .preview p { line-height: 1.6; margin: 0 0 12px; }
    .preview hr { border: 0; border-top: 1px solid var(--ds-line, #D6DAE0); margin: 16px 0 8px; }
  `
})
export class AnnouncementsSectionComponent {
  @Output() readonly navigate = new EventEmitter<PanelSection>();
  readonly state = inject(CoursePanelState);
  private readonly api = inject(CoursePanelApi);
  private readonly confirm = inject(PanelConfirm);

  readonly titleMax = TITLE_MAX;
  readonly bodyMax = BODY_MAX;
  readonly audiences = AUDIENCES;
  audienceText(item: PanelAnnouncement): string { return AUDIENCE_LABEL[item.audience] || item.audience; }
  readonly dateTime = formatDateTime;
  readonly summary = audienceSummary;
  readonly delivery = deliverySummary;

  readonly targets = computed(() => TARGETS.filter(item => this.state.isOwner() || !item.ownerOnly));
  /** A teacher writes to the groups they teach; the owner to every active group. */
  readonly groups = computed(() => this.state.isOwner() ? this.state.groups()
    : this.state.groups().filter(group => group.teacherUserId === this.state.myUserId()));
  readonly target = signal<AnnouncementTarget>(3);
  readonly targetId = signal('');
  readonly audienceValue = signal<AnnouncementAudience>(1);
  readonly studentName = signal('');
  readonly studentOptions = signal<PanelStudentRow[]>([]);
  readonly audience = signal<PanelAnnouncementAudience | null>(null);
  readonly sent = signal<PanelAnnouncement[]>([]);
  readonly hasMore = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly showPreview = signal(false);
  title = '';
  body = '';
  private readonly pageSize = 20;
  private previewRequest = 0;

  constructor() {
    effect(() => {
      this.state.id(); this.state.version();
      untracked(() => {
        if (this.state.isOwner() && this.target() === 3 && !this.targetId()) this.target.set(1);
        void this.loadAudience();
        void this.loadSent(true);
      });
    });
  }

  paragraphs(): string[] { return announcementParagraphs(this.body); }

  targetLabel(item: PanelAnnouncement): string {
    const kind = TARGET_LABEL[item.target] ?? item.target;
    return item.target === 'Workspace' ? kind : `${kind}: ${item.targetName ?? 'silinmiş kayıt'}`;
  }

  canSend(): boolean {
    const reach = this.audience();
    return !this.busy() && !this.state.readOnly() && !!this.title.trim() && !!this.body.trim()
      && !!reach?.consentConfirmed && reach.reachableStudentCount > 0 && (this.target() === 1 || !!this.targetId());
  }

  pickTarget(value: AnnouncementTarget): void {
    this.target.set(value);
    this.targetId.set('');
    this.studentName.set('');
    void this.loadAudience();
  }

  pickTargetId(value: string): void { this.targetId.set(value); void this.loadAudience(); }

  pickAudience(value: AnnouncementAudience): void { this.audienceValue.set(value); void this.loadAudience(); }

  async findStudents(text: string): Promise<void> {
    this.studentName.set(text);
    const match = sameStudentName(this.studentOptions(), text);
    if ((match?.id ?? '') !== this.targetId()) { this.targetId.set(match?.id ?? ''); void this.loadAudience(); }
    if (match || text.trim().length < 2) return;
    try {
      this.studentOptions.set((await this.api.searchStudents(this.state.id(), { q: text.trim(), take: 20, status: 'active' })).items);
    } catch { return; }
    // Match again once the search answers: a full name typed quickly matched nothing before.
    const found = this.studentName() === text ? sameStudentName(this.studentOptions(), text) : undefined;
    if (found) { this.targetId.set(found.id); void this.loadAudience(); }
  }

  async loadAudience(): Promise<void> {
    const id = this.state.id();
    const request = ++this.previewRequest;
    if (!id) return;
    const target = this.target();
    const chosen = target === 1 || !!this.targetId();
    // Nothing chosen yet: the owner still learns the consent state from the whole institution; a teacher waits for a choice.
    if (!chosen && !this.state.isOwner()) { this.audience.set(null); return; }
    try {
      const reach = await this.api.announcementAudience(id, chosen ? target : 1, chosen && target !== 1 ? this.targetId() : null,
        this.audienceValue());
      if (request !== this.previewRequest) return;
      this.audience.set(chosen ? reach
        : { ...reach, studentCount: 0, reachableStudentCount: 0, noAddressStudentCount: 0, mutedStudentCount: 0, addressCount: 0 });
    } catch (error) {
      if (request !== this.previewRequest) return;
      this.audience.set(null);
      this.error.set(problemText(error, 'Alıcı sayısı alınamadı.'));
    }
  }

  async loadSent(reset: boolean): Promise<void> {
    const id = this.state.id();
    if (!id) return;
    try {
      const skip = reset ? 0 : this.sent().length;
      const page = await this.api.announcements(id, skip, this.pageSize);
      this.sent.set(reset ? page : [...this.sent(), ...page]);
      this.hasMore.set(page.length === this.pageSize);
    } catch (error) {
      this.error.set(problemText(error, 'Duyurular yüklenemedi. Sayfayı yenileyin.'));
    }
  }

  loadMore(): void { void this.loadSent(false); }

  async send(): Promise<void> {
    const reach = this.audience();
    if (!this.canSend() || !reach) return;
    const ok = await this.confirm.ask(
      `"${this.title.trim()}" duyurusu ${reach.reachableStudentCount} öğrenci için ${reach.addressCount} e-posta adresine gönderilecek. Gönderilen duyuru geri alınamaz.`,
      { title: 'Duyuru gönderilsin mi?', confirmText: 'Gönder' });
    if (!ok) return;
    this.busy.set(true);
    this.error.set('');
    this.notice.set('');
    try {
      await this.api.sendAnnouncement(this.state.id(), {
        id: crypto.randomUUID(), title: this.title.trim(), body: this.body.trim(), target: this.target(),
        targetId: this.target() === 1 ? null : this.targetId(), audience: this.audienceValue()
      });
      this.title = '';
      this.body = '';
      this.showPreview.set(false);
      this.notice.set('Duyuru sıraya alındı; birkaç dakika içinde gönderilir. Durumunu aşağıdaki listeden izleyebilirsiniz.');
      await this.loadSent(true);
    } catch (error) {
      this.error.set(problemText(error, 'Duyuru gönderilemedi. Bilgileri kontrol edip yeniden deneyin.'));
    } finally {
      this.busy.set(false);
    }
  }
}
