import { Component, effect, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { Pager } from '../../core/pager';
import { Announcement } from '../../core/models';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { EmptyStateComponent } from '../../ui/empty-state.component';
import { ModalComponent } from '../../ui/modal.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { TrDateTimePipe } from '../../ui/pipes';

@Component({
  selector: 'app-announcements',
  imports: [FormsModule, RouterLink, LucideDynamicIcon, PageHeaderComponent, EmptyStateComponent, ModalComponent, TrDateTimePipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page max-w-4xl">
      <app-page-header title="Duyurular" subtitle="Yönetimin site sakinlerine duyuruları" icon="megaphone" module="m-announce">
        @if (session.has(1, 2)) {
          <a class="btn btn-secondary" routerLink="/panel/yonetim/mesajlar"><svg lucideIcon="send"></svg>Bildirimle gönder</a>
          <button class="btn btn-primary" (click)="open.set(true)"><svg lucideIcon="plus"></svg>Duyuru yaz</button>
        }
      </app-page-header>
      <div class="stack stagger">
        @for (a of items(); track a.id) {
          <article class="card card-pad card-accent m-announce">
            <div class="row items-start">
              <div class="flex-1"><h2 class="text-lg">{{ a.title }}</h2><p class="text-xs muted mt-1">{{ a.createdAtUtc | trDateTime }}</p></div>
              @if (a.isPinned) { <span class="chip chip-accent"><svg lucideIcon="star" class="size-3.5"></svg>Sabit</span> }
            </div>
            <p class="mt-3 text-2 whitespace-pre-line">{{ a.content }}</p>
            @if (a.generalMeetingId) { <a class="btn btn-secondary btn-sm mt-3" [routerLink]="['/panel/genel-kurul', a.generalMeetingId]"><svg lucideIcon="gavel"></svg>Toplantı ayrıntıları</a> }
          </article>
        } @empty {
          @if (loaded()) { <div class="card"><app-empty title="Henüz duyuru yok" icon="megaphone" module="m-announce" /></div> }
          @else { <div class="card card-pad"><div class="skeleton h-24"></div></div> }
        }
        @if (pager.more()) { <button type="button" class="btn btn-ghost w-full max-md:min-h-[44px]" (click)="pager.next()" [disabled]="pager.loading()">Daha eski duyurular</button> }
      </div>
    </div>

    <app-modal [open]="open()" title="Yeni duyuru" subtitle="Duyurular sitede herkese görünür. Telefon bildirimi de göndermek için 'Bildirimle gönder'i kullanın." (closed)="open.set(false)">
      <div class="stack">
        <div class="field"><label for="t">Başlık</label><input id="t" class="input" [(ngModel)]="title" maxlength="160" /></div>
        <div class="field"><label for="c">Metin</label><textarea id="c" class="textarea" rows="6" [(ngModel)]="content" maxlength="4000"></textarea></div>
        <label class="check"><input type="checkbox" [(ngModel)]="pinned" />Üstte sabitle</label>
        <div class="row justify-end"><button class="btn btn-secondary" (click)="open.set(false)">Vazgeç</button>
          <button class="btn btn-primary" (click)="create()" [disabled]="busy() || !title.trim() || !content.trim()">Yayınla</button></div>
      </div>
    </app-modal>
  `
})
export class AnnouncementsPage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  /** 18.12.2026: page by page (the list stopped at 50); pinned ones come first from the server. */
  readonly pager = new Pager<Announcement>((skip, take) => this.api.announcements(skip, take), 30);
  readonly items = this.pager.items;
  readonly loaded = this.pager.loaded;
  readonly open = signal(false);
  readonly busy = signal(false);
  title = ''; content = ''; pinned = false;

  constructor() { effect(() => { if (this.session.propertyId()) this.load(); }); }
  load(): void { this.pager.reload(); }

  create(): void {
    this.busy.set(true);
    this.api.createAnnouncement({ title: this.title.trim(), content: this.content.trim(), isPinned: this.pinned }).subscribe({
      next: () => { this.busy.set(false); this.open.set(false); this.title = ''; this.content = ''; this.pinned = false; this.toast.success('Duyuru yayınlandı.'); this.load(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
}
