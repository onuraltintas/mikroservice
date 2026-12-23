import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { lastValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { coachingToaster } from '../../../../../../src/app/features/coaching-portal/coaching-feedback';
import {
  COACHING_ANNOUNCEMENT_MAX_BODY, COACHING_ANNOUNCEMENT_MAX_TITLE, CoachingAnnouncementPage, CoachingAnnouncementsApi, CoachingSentAnnouncement
} from '../../../../../../shared/coaching-messages.api';
import { coachingMessageTime } from '../../../../../../shared/coaching-messages.component';

/** 17.12.2026: the institution announces something to all parents of its students and sees how many have read it. */
@Component({
  selector: 'staff-coaching-institution-announcements', standalone: true, imports: [FormsModule],
  template: `
    <section class="announcements" aria-labelledby="institution-announcements-title">
      <h3 id="institution-announcements-title">Duyurular</h3>
      <p>Duyuru, öğrencilerinizin bağlı velilerinin hepsine gider. Veliler duyuruya yanıt yazamaz; size yazmak için mesajları kullanırlar. Gönderilen duyuru geri alınamaz.</p>
      @if (error()) { <p role="alert" class="error">{{ error() }}</p> }
      @if (sent()) { <p role="status" class="success">{{ sent() }}</p> }
      <form (ngSubmit)="publish()">
        <label for="announcement-title">Başlık</label>
        <input id="announcement-title" name="title" [(ngModel)]="title" [maxlength]="maxTitle" [disabled]="working()" required autocomplete="off">
        <label for="announcement-body">Duyuru metni</label>
        <textarea id="announcement-body" name="body" rows="6" [(ngModel)]="body" [maxlength]="maxBody" [disabled]="working()" required></textarea>
        <div class="actions">
          <small>{{ body.length }}/{{ maxBody }}</small>
          <button type="submit" class="primary" [disabled]="!canPublish()">{{ working() ? 'Gönderiliyor…' : 'Duyuruyu gönder' }}</button>
        </div>
        @if (audience() === 0) { <p class="muted">Henüz bağlı veliniz yok. Veli, öğrencinizin hesabına bağlanınca duyuru gönderebilirsiniz.</p> }
        @else if (audience() !== null) { <p class="muted">Şu an {{ audience() }} veliye gider.</p> }
      </form>
      <h4>Gönderilen duyurular</h4>
      @if (loading()) { <p role="status">Duyurular yükleniyor…</p> }
      <ul>
        @for (item of page().items; track item.id) {
          <li>
            <strong>{{ item.title }}</strong>
            <p>{{ item.body }}</p>
            <small>{{ time(item.sentAt) }}, {{ item.sentByName }}. {{ item.recipientCount }} veliden {{ item.readCount }} kişi okudu.</small>
          </li>
        } @empty { @if (!loading() && !error()) { <li class="muted">Henüz duyuru göndermediniz.</li> } }
      </ul>
      @if (page().totalCount > page().pageSize) {
        <div class="actions">
          <button type="button" [disabled]="page().pageNumber <= 1 || loading()" (click)="load(page().pageNumber - 1)">Önceki</button>
          <button type="button" [disabled]="page().pageNumber * page().pageSize >= page().totalCount || loading()" (click)="load(page().pageNumber + 1)">Sonraki</button>
        </div>
      }
    </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.announcements{display:grid;gap:.75rem}h4,p{margin:0}.error{color:var(--ui-danger)}.success{color:var(--ui-text);font-weight:600}.muted,small{color:var(--ui-text-muted)}
    form{display:grid;gap:.5rem;max-width:44rem}label{font-weight:600}input,textarea{font:inherit;width:100%;box-sizing:border-box;min-height:44px;padding:.5rem;border:1px solid var(--ui-border-strong);border-radius:.5rem;background:var(--ui-surface);color:var(--ui-text)}
    .actions{display:flex;gap:.75rem;flex-wrap:wrap;align-items:center}.actions button{min-height:44px}.primary{background:var(--ui-brand);color:var(--ui-brand-contrast);border:0;border-radius:.5rem;padding:.45rem 1rem;font-weight:600}.primary:disabled{opacity:.55}
    ul{list-style:none;margin:0;padding:0;display:grid;gap:.75rem}li{display:grid;gap:.25rem;padding-bottom:.75rem;border-bottom:1px solid var(--ui-border)}li p{white-space:pre-wrap;overflow-wrap:anywhere}li strong{overflow-wrap:anywhere}`]
})
export class CoachingInstitutionAnnouncementsComponent implements OnInit {
  private readonly api = new CoachingAnnouncementsApi(inject(HttpClient), environment.apiUrl);
  private readonly toaster = coachingToaster();
  readonly maxTitle = COACHING_ANNOUNCEMENT_MAX_TITLE;
  readonly maxBody = COACHING_ANNOUNCEMENT_MAX_BODY;
  readonly time = coachingMessageTime;
  readonly page = signal<CoachingAnnouncementPage<CoachingSentAnnouncement>>({ items: [], totalCount: 0, pageNumber: 1, pageSize: 20 });
  readonly audience = signal<number | null>(null);
  readonly loading = signal(false);
  readonly working = signal(false);
  readonly error = signal<string | null>(null);
  readonly sent = signal<string | null>(null);
  title = '';
  body = '';
  /** The same text keeps its id, so trying again after a lost answer cannot send it twice. */
  private attempt: { id: string; title: string; body: string } | null = null;

  ngOnInit() {
    void this.load(1);
    this.api.audience().subscribe({ next: result => this.audience.set(result.parentCount), error: () => undefined });
  }

  canPublish() { return !this.working() && this.audience() !== 0 && !!this.title.trim() && !!this.body.trim(); }

  async canLeavePage(): Promise<boolean> {
    if (this.working()) { this.error.set('Duyuru gönderiliyor. Tamamlanmasını bekleyin.'); return false; }
    return !this.title.trim() && !this.body.trim() || await this.toaster.confirm('Yazdığınız duyuru gönderilmedi. Vazgeçerek ayrılmak istiyor musunuz?');
  }

  async load(pageNumber: number) {
    this.loading.set(true); this.error.set(null);
    try { this.page.set(await lastValueFrom(this.api.sent(pageNumber))); }
    catch { this.error.set('Duyurular yüklenemedi. Sayfayı yenileyip yeniden deneyin.'); }
    finally { this.loading.set(false); }
  }

  async publish() {
    if (!this.canPublish()) return;
    const title = this.title.trim(); const body = this.body.trim(); const audience = this.audience();
    if (!await this.toaster.confirm(`Bu duyuru ${audience === null ? 'bağlı bütün velilere' : audience + ' veliye'} gönderilsin mi? Gönderilen duyuru geri alınamaz.`)) return;
    if (this.working()) return;
    if (this.attempt?.title !== title || this.attempt.body !== body) this.attempt = { id: crypto.randomUUID(), title, body };
    this.working.set(true); this.error.set(null); this.sent.set(null);
    try {
      const result = await lastValueFrom(this.api.publish(this.attempt.id, title, body));
      this.title = ''; this.body = ''; this.attempt = null;
      this.sent.set(`Duyuru ${result.recipientCount} veliye gönderildi.`);
      await this.load(1);
    } catch (error) { this.error.set(publishError(error)); }
    finally { this.working.set(false); }
  }
}

function publishError(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 403) return 'Duyuru göndermek için kurum yetkiniz yok.';
    if (error.status === 429) return 'Çok sık denediniz. Biraz bekleyip yeniden deneyin.';
    const body = error.error as { message?: string; detail?: string } | null;
    if (error.status === 400 && body && typeof body === 'object' && (body.message || body.detail)) return (body.message || body.detail)!;
  }
  return 'Duyurunun gönderildiği doğrulanamadı. Metni değiştirmeden yeniden deneyin; aynı duyuru iki kez gitmez.';
}
