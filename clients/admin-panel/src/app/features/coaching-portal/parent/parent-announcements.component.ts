import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { environment } from '../../../../environments/environment';
import { CoachingAnnouncementsApi, CoachingReceivedAnnouncement } from '../../../../../shared/coaching-messages.api';
import { coachingMessageTime } from '../../../../../shared/coaching-messages.component';

/** 17.12.2026: what the child's institution announced to the parents. Opened from a notice and from Mesajlar. */
@Component({
  selector: 'app-parent-announcements', standalone: true, imports: [RouterLink], changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="cp-page" aria-labelledby="parent-announcements-title">
      <header class="cp-header cp-header-row">
        <div><h1 id="parent-announcements-title">Kurum duyuruları</h1><p>Çocuğunun kurumunun velilere gönderdiği duyurular. Duyurular 2 yıl saklanır.</p></div>
        <a class="cp-secondary" routerLink="/coaching-portal/messages">Mesajlara dön</a>
      </header>
      @if (error()) { <p class="cp-alert" role="alert">{{ error() }}</p> }
      @if (items().length) {
        <ul class="cp-notices">
          @for (item of items(); track item.id) {
            <li [class.is-unread]="item.isNew">
              <span class="cp-dot" aria-hidden="true"></span>
              <div class="cp-notice-text">
                <strong>{{ item.title }}</strong>
                <p class="body">{{ item.body }}</p>
                <small>{{ item.institutionName }}, <time [attr.datetime]="item.sentAt">{{ time(item.sentAt) }}</time>@if (item.isNew) {, <b>Yeni</b> }</small>
              </div>
            </li>
          }
        </ul>
      } @else if (!loading() && !error()) { <p class="cp-empty">Henüz duyuru yok. Kurum bir duyuru gönderdiğinde burada göreceksin.</p> }
      @if (loading()) { <p class="cp-muted" role="status">Duyurular yükleniyor…</p> }
      @else if (items().length < total()) { <button type="button" class="cp-more" (click)="load()">Daha eski duyurular</button> }
    </div>`,
  styles: [`.body{white-space:pre-wrap;overflow-wrap:anywhere}`]
})
export class ParentAnnouncementsComponent implements OnInit {
  private readonly api = new CoachingAnnouncementsApi(inject(HttpClient), environment.apiUrl);
  readonly items = signal<CoachingReceivedAnnouncement[]>([]);
  readonly total = signal(0);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly time = coachingMessageTime;
  private nextPage = 1;

  ngOnInit(): void { this.load(); }

  load() {
    this.loading.set(true); this.error.set(null);
    this.api.received(this.nextPage).pipe(finalize(() => this.loading.set(false))).subscribe({
      next: page => {
        this.nextPage++; this.total.set(page.totalCount);
        // One sent in between moves the pages by one: a repeated row is left out.
        this.items.update(rows => [...rows, ...page.items.filter(item => !rows.some(row => row.id === item.id))]);
      },
      error: () => this.error.set('Duyurular yüklenemedi. Sayfayı yenileyip yeniden dene.')
    });
  }
}
