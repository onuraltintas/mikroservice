import { Component, OnInit, inject, output, signal, ChangeDetectionStrategy } from '@angular/core';
import { CourseNotice, CourseNotificationPreference, MaxkampusApi } from '../core/api';
import { problemText } from '../core/problem';

/** The choices a guardian sees: categories meant for guardians, in the server's order. */
export function guardianPreferences(list: CourseNotificationPreference[]): CourseNotificationPreference[] {
  return list.filter(item => item.audience.includes('Guardian'));
}

/** "18 Aralık, 14:05" in Turkey's time; empty when the time is unknown. */
export function noticeTime(value: string | undefined): string {
  if (!value) return '';
  return new Intl.DateTimeFormat('tr-TR', { timeZone: 'Europe/Istanbul', day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit' })
    .format(new Date(value));
}

/**
 * Veli planı Aşama 6 (18.12.2026): the guardian's notices (lesson changes, homework, absence, announcements, messages) and
 * the choice, per kind, of getting them in the panel, by e-mail and on the phone.
 */
@Component({
  selector: 'mk-guardian-notifications',
  standalone: true,
  template: `
    <section class="box" aria-labelledby="notices-title">
      <div class="bar">
        <h2 id="notices-title">Bildirimler</h2>
        @if (unread()) { <button type="button" class="ds-btn" (click)="markAll()" [disabled]="busy()">Tümünü okundu say</button> }
      </div>
      @if (loading()) { <p class="mk-status" role="status"><span class="ds-spinner" aria-hidden="true"></span> Yükleniyor</p> }
      @else if (error()) { <p class="ds-alert" role="alert">{{ error() }}</p> }
      @else {
        <ul class="rows">
          @for (item of items(); track item.id) {
            <li [class.unread]="!item.isRead">
              <div><strong>{{ item.title }}</strong>@if (!item.isRead) { <span class="badge">Yeni</span> }<br>
                <span>{{ item.message }}</span><br><span class="mk-muted small">{{ time(item.createdAt) }}</span></div>
              @if (!item.isRead) { <button type="button" class="ds-btn" (click)="markRead(item)" [disabled]="busy()">Okundu</button> }
            </li>
          } @empty { <li class="mk-muted">Henüz bildirim yok.</li> }
        </ul>
      }
    </section>

    <section class="box" aria-labelledby="prefs-title">
      <h2 id="prefs-title">Bildirim ayarları</h2>
      <p class="mk-muted">Her konu için bildirimin nereden geleceğini seçin. Kurumunuz bazı konularda ayrıca e-posta gönderebilir; o e-postalardan
        aboneliği e-postadaki bağlantıyla bırakabilirsiniz.</p>
      @if (prefsError()) { <p class="ds-alert" role="alert">{{ prefsError() }}</p> }
      @if (prefs().length) {
        <table class="prefs">
          <thead><tr><th scope="col">Konu</th><th scope="col">Panelde</th><th scope="col">E-posta</th><th scope="col">Telefon</th></tr></thead>
          <tbody>
            @for (item of prefs(); track item.category) {
              <tr>
                <th scope="row">{{ item.label }}</th>
                <td><input type="checkbox" [checked]="item.inApp" (change)="toggle(item, 'inApp', $event)" [attr.aria-label]="item.label + ': panelde'"></td>
                <td><input type="checkbox" [checked]="item.email" (change)="toggle(item, 'email', $event)" [attr.aria-label]="item.label + ': e-posta'"></td>
                <td><input type="checkbox" [checked]="item.push && item.pushAvailable" [disabled]="!item.pushAvailable" (change)="toggle(item, 'push', $event)"
                  [attr.aria-label]="item.label + ': telefon'" [title]="item.pushAvailable ? '' : 'maxkampüs uygulaması telefonunuzda yüklü olduğunda açılır.'"></td>
              </tr>
            }
          </tbody>
        </table>
        @if (!prefs()[0].pushAvailable) { <p class="mk-muted small">Telefon bildirimleri maxkampüs uygulaması telefonunuzda yüklü olduğunda açılır.</p> }
        <div class="actions">
          <button type="button" class="ds-btn ds-btn-primary" (click)="save()" [disabled]="saving() || !dirty()">{{ saving() ? 'Kaydediliyor' : 'Kaydet' }}</button>
          @if (saved()) { <span class="mk-muted" role="status">Kaydedildi.</span> }
        </div>
      }
    </section>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .box { margin-bottom: 20px; padding: 16px 18px; border: 1px solid var(--ds-line); border-radius: 14px; background: var(--ds-surface); }
    .bar { display: flex; justify-content: space-between; align-items: center; gap: 12px; flex-wrap: wrap; }
    h2 { margin: 0 0 12px; font-size: 18px; }
    .rows { list-style: none; margin: 0; padding: 0; display: grid; gap: 4px; }
    .rows > li { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; padding: 12px 0; border-bottom: 1px solid var(--ds-line); }
    .rows > li:last-child { border-bottom: 0; }
    .rows > li.unread strong { color: var(--ds-primary); }
    .badge { margin-left: 8px; padding: 1px 8px; border-radius: 999px; background: var(--mk-soft); color: var(--mk-on-soft); font-size: 12px; }
    .small { font-size: 13px; }
    .prefs { width: 100%; border-collapse: collapse; }
    .prefs th, .prefs td { padding: 10px 6px; border-bottom: 1px solid var(--ds-line); text-align: center; }
    .prefs th[scope="row"], .prefs thead th:first-child { text-align: left; font-weight: 500; }
    .prefs input { width: 20px; height: 20px; }
    .actions { display: flex; align-items: center; gap: 12px; margin-top: 14px; }
  `
})
export class GuardianNotificationsComponent implements OnInit {
  private readonly api = inject(MaxkampusApi);
  /** The unread count after a change, for the tab's badge. */
  readonly unreadChanged = output<number>();
  readonly items = signal<CourseNotice[]>([]);
  readonly unread = signal(0);
  readonly loading = signal(true);
  readonly error = signal('');
  readonly busy = signal(false);
  readonly prefs = signal<CourseNotificationPreference[]>([]);
  readonly prefsError = signal('');
  readonly saving = signal(false);
  readonly saved = signal(false);
  readonly dirty = signal(false);
  readonly time = noticeTime;

  async ngOnInit(): Promise<void> {
    await Promise.all([this.load(), this.loadPreferences()]);
  }

  async load(): Promise<void> {
    try {
      const page = await this.api.courseNotices();
      this.items.set(page.items);
      this.setUnread(page.unread);
    } catch (error) { this.error.set(problemText(error, 'Bildirimler yüklenemedi. Sayfayı yenileyin.')); }
    finally { this.loading.set(false); }
  }

  async markRead(item: CourseNotice): Promise<void> {
    this.busy.set(true);
    try {
      await this.api.markNoticeRead(item.id);
      this.items.update(list => list.map(row => row.id === item.id ? { ...row, isRead: true } : row));
      this.setUnread(Math.max(0, this.unread() - 1));
    } catch (error) { this.error.set(problemText(error, 'Bildirim işaretlenemedi.')); }
    finally { this.busy.set(false); }
  }

  async markAll(): Promise<void> {
    this.busy.set(true);
    try {
      await this.api.markAllNoticesRead();
      this.items.update(list => list.map(row => ({ ...row, isRead: true })));
      this.setUnread(0);
    } catch (error) { this.error.set(problemText(error, 'Bildirimler işaretlenemedi.')); }
    finally { this.busy.set(false); }
  }

  toggle(item: CourseNotificationPreference, field: 'inApp' | 'email' | 'push', event: Event): void {
    const value = (event.target as HTMLInputElement).checked;
    this.prefs.update(list => list.map(row => row.category === item.category ? { ...row, [field]: value } : row));
    this.dirty.set(true);
    this.saved.set(false);
  }

  async save(): Promise<void> {
    this.saving.set(true);
    this.prefsError.set('');
    try {
      const answer = await this.api.saveNotificationPreferences(this.prefs().map(item => ({
        category: item.category, inApp: item.inApp, email: item.email, push: item.push })));
      this.prefs.set(guardianPreferences(answer));
      this.dirty.set(false);
      this.saved.set(true);
    } catch (error) { this.prefsError.set(problemText(error, 'Ayarlar kaydedilemedi. Tekrar deneyin.')); }
    finally { this.saving.set(false); }
  }

  private async loadPreferences(): Promise<void> {
    try { this.prefs.set(guardianPreferences(await this.api.notificationPreferences())); }
    catch (error) { this.prefsError.set(problemText(error, 'Bildirim ayarları yüklenemedi.')); }
  }

  private setUnread(value: number): void {
    this.unread.set(value);
    this.unreadChanged.emit(value);
  }
}
