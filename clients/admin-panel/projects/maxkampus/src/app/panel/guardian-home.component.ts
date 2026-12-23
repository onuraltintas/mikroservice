import { Component, OnInit, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute } from '@angular/router';
import {
  GuardianAnnouncement, GuardianAssignment, GuardianAttendance, GuardianChild, GuardianConversation, GuardianFinance, GuardianLesson, MaxkampusApi
} from '../core/api';
import { problemText } from '../core/problem';
import { Seo } from '../core/seo';
import { trDate } from '../core/text';
import { GuardianMessagesComponent } from './guardian-messages.component';
import { GuardianNotificationsComponent } from './guardian-notifications.component';
import { PanelFrameComponent } from './panel-frame.component';

const RELATIONSHIPS: Record<string, string> = {
  Parent: 'Veli', Mother: 'Anne', Father: 'Baba', LegalGuardian: 'Yasal vasi', Other: 'Yakını'
};
const ATTENDANCE: Record<string, string> = { Present: 'Geldi', Late: 'Geç geldi', Absent: 'Gelmedi', Excused: 'İzinli' };
const COMPLETION: Record<string, string> = { Done: 'Yaptı', Partial: 'Eksik yaptı', NotDone: 'Yapmadı', NotMarked: 'İşaretlenmedi' };

/** The children grouped by institution, institutions and children in Turkish alphabetical order. */
export function childrenByInstitution(children: GuardianChild[]): { workspaceName: string; children: GuardianChild[] }[] {
  const groups = new Map<string, { workspaceName: string; children: GuardianChild[] }>();
  for (const child of children) {
    const group = groups.get(child.workspaceId) ?? { workspaceName: child.workspaceName, children: [] };
    group.children.push(child);
    groups.set(child.workspaceId, group);
  }
  const order = (a: string, b: string) => a.localeCompare(b, 'tr');
  return [...groups.values()]
    .map(group => ({ ...group, children: [...group.children].sort((a, b) => order(a.studentName, b.studentName)) }))
    .sort((a, b) => order(a.workspaceName, b.workspaceName));
}

export const relationshipText = (value: string) => RELATIONSHIPS[value] ?? 'Veli';
export const attendanceText = (value: string) => ATTENDANCE[value] ?? value;
export const completionText = (value: string) => COMPLETION[value] ?? value;

/** "Geldi 10 · Geç geldi 1 · Gelmedi 2": only the kinds that happened, in a fixed order. */
export function attendanceSummary(records: Pick<GuardianAttendance, 'status'>[]): string {
  return Object.keys(ATTENDANCE)
    .map(status => ({ status, count: records.filter(record => record.status === status).length }))
    .filter(item => item.count > 0)
    .map(item => `${ATTENDANCE[item.status]} ${item.count}`)
    .join(' · ');
}

/** A score in Turkish style (72,5); null when not graded. */
export const scoreText = (score: number | null) =>
  score === null || score === undefined ? null : new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 2 }).format(score);

/** "19 Aralık Cuma, 14:00–15:00" in Turkey's time. */
export function lessonTimeText(startsAt: string, endsAt: string): string {
  const zone = { timeZone: 'Europe/Istanbul' } as const;
  const day = new Intl.DateTimeFormat('tr-TR', { ...zone, day: 'numeric', month: 'long', weekday: 'long' }).format(new Date(startsAt));
  const time = (value: string) => new Intl.DateTimeFormat('tr-TR', { ...zone, hour: '2-digit', minute: '2-digit' }).format(new Date(value));
  return `${day}, ${time(startsAt)}–${time(endsAt)}`;
}

/** "1.250,00 ₺" */
export const moneyText = (value: number) => new Intl.NumberFormat('tr-TR', { style: 'currency', currency: 'TRY' }).format(value);
const METHODS: Record<string, string> = { Cash: 'Nakit', BankTransfer: 'Havale / EFT' };
export const paymentMethodText = (value: string) => METHODS[value] ?? value;
/** "Ödendi", or what is left of an installment. */
export const installmentState = (item: { remainingAmount: number }) => item.remainingAmount <= 0 ? 'Ödendi' : `Kalan ${moneyText(item.remainingAmount)}`;
/** "18 Aralık 2026" for a date without time (installment due date). */
export const dueText = (value: string) => {
  const [year, month, day] = value.split('-').map(Number);
  return new Intl.DateTimeFormat('tr-TR', { day: 'numeric', month: 'long', year: 'numeric' }).format(new Date(year, month - 1, day));
};

type Tab = 'children' | 'announcements' | 'messages' | 'notifications';
type ChildTab = 'lessons' | 'attendance' | 'assignments' | 'finance';

/**
 * /veli: the guardian panel (veli planı Aşama 3–4, 18.12.2026). The children an institution linked to the account; for each,
 * the coming lessons, attendance and homework with the teacher's mark, score and feedback; and the institution's announcements.
 */
@Component({
  selector: 'mk-guardian-home',
  standalone: true,
  imports: [PanelFrameComponent, GuardianMessagesComponent, GuardianNotificationsComponent],
  template: `
    <mk-panel-frame>
      <div class="mk-wrap page">
        <header class="head">
          <h1>Veli paneli</h1>
          <p class="mk-muted">Kurumların hesabınıza bağladığı öğrenciler burada. Kurumunuzun e-postaları da gelmeye devam eder.</p>
        </header>
        @if (loading()) { <p class="mk-status" role="status"><span class="ds-spinner" aria-hidden="true"></span> Yükleniyor</p> }
        @else if (error()) { <p class="ds-alert" role="alert">{{ error() }}</p> }
        @else if (!children().length) {
          <p class="empty">Hesabınıza bağlı öğrenci yok. Kurum bağlantıyı kaldırmış olabilir; kurumunuzla iletişime geçin.</p>
        } @else {
          <div class="tabs" role="tablist" aria-label="Veli paneli">
            <button type="button" role="tab" [attr.aria-selected]="tab() === 'children'" (click)="tab.set('children')">Çocuklarım</button>
            @if (announcements() !== null) {
              <button type="button" role="tab" [attr.aria-selected]="tab() === 'announcements'" (click)="openAnnouncements()">
                Duyurular @if (unread()) { <span class="count" [attr.aria-label]="unread() + ' okunmamış'">{{ unread() }}</span> }</button>
            }
            @if (conversations() !== null) {
              <button type="button" role="tab" [attr.aria-selected]="tab() === 'messages'" (click)="tab.set('messages')">
                Mesajlar @if (unreadMessages()) { <span class="count" [attr.aria-label]="unreadMessages() + ' okunmamış yazışma'">{{ unreadMessages() }}</span> }</button>
            }
            <button type="button" role="tab" [attr.aria-selected]="tab() === 'notifications'" (click)="tab.set('notifications')">
              Bildirimler @if (unreadNotices()) { <span class="count" [attr.aria-label]="unreadNotices() + ' okunmamış bildirim'">{{ unreadNotices() }}</span> }</button>
          </div>

          @if (tab() === 'children') {
            @if (children().length > 1) {
              @for (group of groups(); track group.workspaceName) {
                <section class="group" [attr.aria-label]="group.workspaceName">
                  <h2>{{ group.workspaceName }}</h2>
                  <div class="kids">
                    @for (child of group.children; track child.studentId) {
                      <button type="button" class="kid" [class.on]="child.studentId === selected()?.studentId" [attr.aria-pressed]="child.studentId === selected()?.studentId"
                        (click)="select(child)"><strong>{{ child.studentName }}</strong><span>{{ relation(child.relationship) }}</span></button>
                    }
                  </div>
                </section>
              }
            }
            @if (selected(); as child) {
              <section class="child" [attr.aria-label]="child.studentName">
                <h2>{{ child.studentName }} <span class="mk-muted">· {{ child.workspaceName }}</span></h2>
                <div class="tabs small" role="tablist" [attr.aria-label]="child.studentName">
                  <button type="button" role="tab" [attr.aria-selected]="childTab() === 'lessons'" (click)="childTab.set('lessons')">Ders programı</button>
                  <button type="button" role="tab" [attr.aria-selected]="childTab() === 'attendance'" (click)="childTab.set('attendance')">Yoklama</button>
                  <button type="button" role="tab" [attr.aria-selected]="childTab() === 'assignments'" (click)="childTab.set('assignments')">Ödevler</button>
                  @if (child.isPayer) {
                    <button type="button" role="tab" [attr.aria-selected]="childTab() === 'finance'" (click)="childTab.set('finance')">Ödemeler</button>
                  }
                </div>
                @if (childLoading()) { <p class="mk-status" role="status"><span class="ds-spinner" aria-hidden="true"></span> Yükleniyor</p> }
                @else if (childError()) { <p class="ds-alert" role="alert">{{ childError() }}</p> }
                @else {
                  @switch (childTab()) {
                    @case ('lessons') {
                      <ul class="rows">
                        @for (lesson of lessons(); track lesson.lessonId) {
                          <li [class.off]="lesson.status === 'Cancelled'">
                            <div><strong>{{ lesson.courseName }}</strong>@if (lesson.groupName) { <span class="mk-muted"> · {{ lesson.groupName }}</span> }
                              <br><span>{{ time(lesson.startsAt, lesson.endsAt) }}</span>@if (lesson.teacherName) { <span class="mk-muted"> · {{ lesson.teacherName }}</span> }</div>
                            @if (lesson.status === 'Cancelled') { <span class="badge bad">İptal edildi</span> }
                          </li>
                        } @empty { <li class="mk-muted">Yaklaşan ders yok.</li> }
                      </ul>
                    }
                    @case ('attendance') {
                      @if (attendance().length) { <p class="summary">{{ summary() }}</p> }
                      <ul class="rows">
                        @for (record of attendance(); track record.lessonId) {
                          <li><div><strong>{{ record.courseName }}</strong><br><span>{{ time(record.startsAt, record.endsAt) }}</span></div>
                            <span class="badge" [class.ok]="record.status === 'Present'" [class.bad]="record.status === 'Absent'">{{ attendanceLabel(record.status) }}</span></li>
                        } @empty { <li class="mk-muted">Henüz yoklama alınmadı.</li> }
                      </ul>
                    }
                    @case ('assignments') {
                      <ul class="rows">
                        @for (item of assignments(); track item.assignmentId) {
                          <li class="homework">
                            <div class="top"><div><strong>{{ item.title }}</strong><span class="mk-muted"> · {{ item.courseName }}</span><br>
                              <span class="mk-muted">Teslim: {{ date(item.dueAt) }}</span></div>
                              <span class="badge" [class.ok]="item.completion === 'Done'" [class.bad]="item.completion === 'NotDone'">{{ completionLabel(item.completion) }}</span></div>
                            @if (item.instructions) { <p class="text">{{ item.instructions }}</p> }
                            @if (item.completionNote) { <p class="note"><strong>Öğretmen notu:</strong> {{ item.completionNote }}</p> }
                            @if (score(item.score); as value) { <p class="note"><strong>Puan:</strong> {{ value }}</p> }
                            @if (item.feedback) { <p class="note"><strong>Geri bildirim:</strong> {{ item.feedback }}</p> }
                          </li>
                        } @empty { <li class="mk-muted">Ödev yok.</li> }
                      </ul>
                    }
                    @case ('finance') {
                      @if (finance(); as account) {
                        <p class="summary">Kalan borç: {{ money(account.balance > 0 ? account.balance : 0) }}
                          <span class="mk-muted">· Toplam {{ money(account.totalCharges) }}, ödenen {{ money(account.totalPayments) }}</span></p>
                        @if (account.balance < 0) { <p class="mk-muted">Fazla ödeme: {{ money(-account.balance) }}</p> }
                        <h3>Taksitler</h3>
                        <ul class="rows">
                          @for (item of account.installments; track item.id) {
                            <li><div><strong>{{ item.label }}</strong><br><span class="mk-muted">Vade: {{ due(item.dueOn) }} · {{ money(item.amount) }}</span></div>
                              <span class="badge" [class.ok]="item.remainingAmount <= 0">{{ installment(item) }}</span></li>
                          } @empty { <li class="mk-muted">Taksit yok.</li> }
                        </ul>
                        <h3>Ödemeler</h3>
                        <ul class="rows">
                          @for (item of account.payments; track item.id) {
                            <li><div><strong>{{ money(item.amount) }}</strong><br><span class="mk-muted">{{ date(item.receivedAt) }} · {{ method(item.method) }}</span></div></li>
                          } @empty { <li class="mk-muted">Kayıtlı ödeme yok.</li> }
                        </ul>
                        <p class="mk-muted small-note">Bu bilgiler kurumun kayıtlarıdır. Bir yanlışlık görürseniz kurumunuza mesaj yazabilirsiniz.</p>
                      } @else { <p class="mk-muted">Ödeme bilgisi yok.</p> }
                    }
                  }
                }
              </section>
            }
          } @else if (tab() === 'messages') {
            <mk-guardian-messages [children]="children()" [conversations]="conversations() ?? []" [filesEnabled]="filesEnabled()" (changed)="loadConversations()" />
          } @else if (tab() === 'notifications') {
            <mk-guardian-notifications (unreadChanged)="unreadNotices.set($event)" />
          } @else {
            <ul class="rows announcements">
              @for (item of announcements() ?? []; track item.id) {
                <li class="announcement" [class.new]="newIds().has(item.id)">
                  <div class="top"><div><strong>{{ item.title }}</strong>@if (newIds().has(item.id)) { <span class="badge new-badge">Yeni</span> }<br>
                    <span class="mk-muted">{{ item.workspaceName }} · {{ date(item.sentAt) }} · {{ item.studentNames.join(', ') }}</span></div></div>
                  <p class="text">{{ item.body }}</p>
                </li>
              } @empty { <li class="mk-muted">Duyuru yok.</li> }
            </ul>
          }
        }
      </div>
    </mk-panel-frame>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .page { padding-top: 28px; padding-bottom: 48px; max-width: 820px; }
    .head { display: flex; flex-direction: column; gap: 8px; margin-bottom: 20px; }
    h1 { margin: 0; font-size: 30px; } .head p { margin: 0; max-width: 46em; }
    h2 { margin: 0 0 12px; font-size: 18px; }
    .tabs { display: flex; flex-wrap: wrap; gap: 6px; margin-bottom: 18px; border-bottom: 1px solid var(--ds-line); }
    .tabs button { display: inline-flex; align-items: center; gap: 6px; min-height: 44px; padding: 8px 14px; border: 0; border-bottom: 3px solid transparent;
      background: none; color: var(--ds-text); font: inherit; font-weight: 600; cursor: pointer; }
    .tabs button[aria-selected="true"] { border-bottom-color: var(--ds-primary); color: var(--ds-primary); }
    .tabs.small button { min-height: 40px; font-weight: 500; }
    .count { min-width: 22px; padding: 1px 7px; border-radius: 999px; background: var(--ds-primary); color: var(--ds-on-primary, #fff); font-size: 13px; text-align: center; }
    .group, .child { margin-bottom: 20px; padding: 16px 18px; border: 1px solid var(--ds-line); border-radius: 14px; background: var(--ds-surface); }
    .kids { display: flex; flex-wrap: wrap; gap: 8px; }
    .kid { display: flex; flex-direction: column; align-items: flex-start; gap: 2px; min-height: 44px; padding: 10px 14px; border: 1.5px solid var(--ds-line);
      border-radius: 12px; background: var(--ds-surface); color: var(--ds-text); font: inherit; cursor: pointer; }
    .kid span { font-size: 13px; color: var(--ds-muted, inherit); }
    .kid.on { border-color: var(--ds-primary); }
    .rows { list-style: none; margin: 0; padding: 0; display: grid; gap: 10px; }
    .rows > li { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; flex-wrap: wrap; padding: 12px 0; border-bottom: 1px solid var(--ds-line); }
    .rows > li:last-child { border-bottom: 0; }
    .rows > li.off strong { text-decoration: line-through; }
    .homework, .announcement { flex-direction: column; }
    .top { display: flex; justify-content: space-between; gap: 12px; width: 100%; flex-wrap: wrap; }
    .text { margin: 0; white-space: pre-line; }
    .note { margin: 0; }
    .summary { margin: 0 0 8px; font-weight: 600; }
    h3 { margin: 16px 0 6px; font-size: 16px; }
    .small-note { margin-top: 12px; font-size: 13px; }
    .badge { padding: 2px 10px; border-radius: 999px; background: var(--mk-soft); color: var(--mk-on-soft); font-size: 13px; white-space: nowrap; }
    .badge.ok { background: color-mix(in srgb, var(--ds-success, #2e7d32) 15%, transparent); color: var(--ds-success, #2e7d32); }
    .badge.bad { background: color-mix(in srgb, var(--ds-danger, #c62828) 15%, transparent); color: var(--ds-danger, #c62828); }
    .new-badge { margin-left: 8px; }
    .empty { padding: 16px 18px; border-radius: 14px; background: var(--mk-soft); color: var(--mk-on-soft); }
  `
})
export class GuardianHomeComponent implements OnInit {
  private readonly api = inject(MaxkampusApi);
  private readonly seo = inject(Seo);
  readonly children = signal<GuardianChild[]>([]);
  readonly groups = computed(() => childrenByInstitution(this.children()));
  readonly loading = signal(true);
  readonly error = signal('');
  readonly tab = signal<Tab>('children');
  readonly childTab = signal<ChildTab>('lessons');
  readonly selected = signal<GuardianChild | null>(null);
  readonly childLoading = signal(false);
  readonly childError = signal('');
  readonly lessons = signal<GuardianLesson[]>([]);
  readonly attendance = signal<GuardianAttendance[]>([]);
  readonly assignments = signal<GuardianAssignment[]>([]);
  /** null: announcements are switched off on the server, so there is no tab. */
  readonly announcements = signal<GuardianAnnouncement[] | null>(null);
  /** Unread when the page opened: they keep their "Yeni" mark until the guardian leaves the page. */
  readonly newIds = signal<Set<string>>(new Set());
  readonly unread = computed(() => (this.announcements() ?? []).filter(item => !item.readAt).length);
  /** null: messaging is switched off on the server, so there is no tab. */
  readonly conversations = signal<GuardianConversation[] | null>(null);
  readonly unreadMessages = computed(() => (this.conversations() ?? []).filter(item => item.unread).length);
  /** Veli planı Aşama 6: notices in the panel, files in messages, and the payer's view of payments. */
  readonly unreadNotices = signal(0);
  readonly filesEnabled = signal(false);
  readonly finance = signal<GuardianFinance | null>(null);
  readonly money = moneyText;
  readonly method = paymentMethodText;
  readonly installment = installmentState;
  readonly due = dueText;
  private readonly route = inject(ActivatedRoute);
  readonly summary = computed(() => attendanceSummary(this.attendance()));
  readonly relation = relationshipText;
  readonly attendanceLabel = attendanceText;
  readonly completionLabel = completionText;
  readonly score = scoreText;
  readonly time = lessonTimeText;
  readonly date = trDate;

  async ngOnInit(): Promise<void> {
    this.seo.set({ title: 'Veli paneli', path: '/veli', noindex: true });
    try {
      const children = await this.api.guardianChildren();
      this.children.set(children);
      const first = childrenByInstitution(children)[0]?.children[0];
      if (first) void this.select(first);
      void this.loadAnnouncements();
      void this.loadNoticeCount();
      void this.api.courseFeatures().then(features => this.filesEnabled.set(!!features.messageAttachments)).catch(() => undefined);
      await this.loadConversations();
      // The "yeni mesajınız var" e-mail links to /veli?sekme=mesajlar; notice e-mails to ?sekme=bildirimler.
      const wanted = this.route.snapshot.queryParamMap.get('sekme');
      if (wanted === 'mesajlar' && this.conversations() !== null) this.tab.set('messages');
      if (wanted === 'bildirimler') this.tab.set('notifications');
    } catch (error) { this.error.set(problemText(error, 'Liste yüklenemedi. Sayfayı yenileyin.')); }
    finally { this.loading.set(false); }
  }

  async select(child: GuardianChild): Promise<void> {
    this.selected.set(child);
    this.childLoading.set(true);
    this.childError.set('');
    try {
      if (!child.isPayer && this.childTab() === 'finance') this.childTab.set('lessons');
      const [lessons, attendance, assignments, finance] = await Promise.all([
        this.api.guardianLessons(child.studentId), this.api.guardianAttendance(child.studentId), this.api.guardianAssignments(child.studentId),
        child.isPayer ? this.api.guardianFinance(child.studentId).catch(() => null) : Promise.resolve(null)]);
      if (this.selected()?.studentId !== child.studentId) return;
      this.lessons.set(lessons);
      this.attendance.set(attendance);
      this.assignments.set(assignments);
      this.finance.set(finance);
    } catch (error) {
      if (this.selected()?.studentId === child.studentId) this.childError.set(problemText(error, 'Bilgiler yüklenemedi. Sayfayı yenileyin.'));
    } finally {
      if (this.selected()?.studentId === child.studentId) this.childLoading.set(false);
    }
  }

  async openAnnouncements(): Promise<void> {
    this.tab.set('announcements');
    const unread = (this.announcements() ?? []).filter(item => !item.readAt);
    if (!unread.length) return;
    this.newIds.set(new Set([...this.newIds(), ...unread.map(item => item.id)]));
    const now = new Date().toISOString();
    // Opening the tab reads them; a failed mark only leaves the count for next time.
    await Promise.all(unread.map(item => this.api.markGuardianAnnouncementRead(item.id).catch(() => undefined)));
    this.announcements.update(list => list?.map(item => item.readAt ? item : { ...item, readAt: now }) ?? null);
  }

  async loadConversations(): Promise<void> {
    try { this.conversations.set(await this.api.guardianConversations()); }
    catch (error) { if (!(error instanceof HttpErrorResponse && error.status === 404) && this.conversations() === null) this.conversations.set([]); }
  }

  private async loadNoticeCount(): Promise<void> {
    try { this.unreadNotices.set((await this.api.courseNotices(1)).unread); } catch { /* the tab still opens and shows the error */ }
  }

  private async loadAnnouncements(): Promise<void> {
    try { this.announcements.set(await this.api.guardianAnnouncements()); }
    catch (error) { if (!(error instanceof HttpErrorResponse && error.status === 404)) this.announcements.set([]); }
  }
}
