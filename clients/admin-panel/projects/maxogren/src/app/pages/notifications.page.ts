import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { Router } from '@angular/router';
import { AccountApi, InboxItem } from '../account-api';
import { problem } from '../session';

/** ADR-004 L2.4: Bildirimler: new assignments, the last-day reminder and graded assignments. */
@Component({
  selector: 'mo-notifications', standalone: true,
  template: `<div class="row head"><h1>Bildirimler</h1><span class="spacer"></span>
      @if (unread() > 0) { <button type="button" (click)="readAll()" [disabled]="busy()">Tümünü okundu say</button> }</div>
    <p class="lead">Öğretmenlerinden gelen ödevler ve değerlendirmeler burada.</p>
    @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
    @if (!loaded()) { <p class="muted" role="status">Bildirimler yükleniyor…</p> }
    @else {
      <ul class="stack list">
        @for (item of items(); track item.id) {
          <li><button type="button" class="card item" [class.unread]="!item.isRead" (click)="open(item)">
            <span class="row"><strong>{{ item.title }}</strong><span class="spacer"></span>
              @if (!item.isRead) { <span class="mark-dot" aria-hidden="true"></span><span class="sr">Okunmadı</span> }
              <span class="muted when">{{ when(item.createdAtUtc) }}</span></span>
            <span class="muted body">{{ item.body }}</span>
          </button></li>
        } @empty { <li class="card empty">Henüz bildirimin yok. Öğretmenin ödev verdiğinde burada görürsün.</li> }
      </ul>
    }`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.head{align-items:baseline}.list{list-style:none;padding:0;margin:0}
    .item{display:grid;gap:4px;width:100%;text-align:left;font-weight:400;border-color:var(--ds-line)}
    .item.unread{border-left:4px solid var(--ds-accent)}.when{font-size:14px}.body{display:block}
    .sr{position:absolute;width:1px;height:1px;overflow:hidden;clip:rect(0 0 0 0)}`]
})
export class NotificationsPage {
  private readonly api = inject(AccountApi);
  private readonly router = inject(Router);
  readonly items = signal<InboxItem[]>([]);
  readonly loaded = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly unread = this.api.unread;

  constructor() {
    this.api.inbox().subscribe({
      next: inbox => { this.items.set(inbox.items); this.loaded.set(true); },
      error: e => { this.loaded.set(true); this.error.set(problem(e, 'Bildirimler yüklenemedi. Sayfayı yenileyip yeniden dene.')); }
    });
  }

  when(iso: string): string { return new Date(iso).toLocaleString('tr-TR', { dateStyle: 'medium', timeStyle: 'short' }); }

  open(item: InboxItem): void {
    const go = () => { if (item.link?.startsWith('/')) void this.router.navigateByUrl(item.link); };
    if (item.isRead) { go(); return; }
    this.api.markRead(item.id).subscribe({
      next: () => { this.items.update(all => all.map(x => x.id === item.id ? { ...x, isRead: true } : x)); go(); },
      error: () => go()
    });
  }

  readAll(): void {
    this.busy.set(true); this.error.set('');
    this.api.markRead(null).subscribe({
      next: () => { this.busy.set(false); this.items.update(all => all.map(x => ({ ...x, isRead: true }))); },
      error: e => { this.busy.set(false); this.error.set(problem(e, 'Bildirimler okundu sayılamadı.')); }
    });
  }
}
