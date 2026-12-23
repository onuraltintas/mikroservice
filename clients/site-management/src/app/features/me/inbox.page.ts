import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { LiveService } from '../../core/live.service';
import { InboxItem } from '../../core/models';
import { EmptyStateComponent } from '../../ui/empty-state.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { AgoPipe } from '../../ui/pipes';

export const CATEGORY: Record<string, { label: string; icon: string; module: string }> = {
  borc: { label: 'Borç', icon: 'receipt-text', module: 'm-finance' },
  hatirlatma: { label: 'Hatırlatma', icon: 'calendar-clock', module: 'm-announce' },
  odeme: { label: 'Ödeme', icon: 'circle-check', module: 'm-payment' },
  bildirim: { label: 'Havale bildirimi', icon: 'bell-ring', module: 'm-notice' },
  duyuru: { label: 'Duyuru', icon: 'megaphone', module: 'm-announce' },
  talep: { label: 'Talep', icon: 'wrench', module: 'm-ticket' },
  kargo: { label: 'Kargo', icon: 'package', module: 'm-structure' },
  ziyaretci: { label: 'Ziyaretçi', icon: 'qr-code', module: 'm-member' },
  uyelik: { label: 'Üyelik', icon: 'users', module: 'm-member' }
};

@Component({
  selector: 'app-inbox',
  imports: [LucideDynamicIcon, PageHeaderComponent, EmptyStateComponent, AgoPipe, RouterLink],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page max-w-3xl">
      <app-page-header title="Bildirimler" subtitle="Borçlar, ödemeler, hatırlatmalar ve duyurular" icon="bell" module="m-notice">
        <a class="btn btn-ghost btn-sm" routerLink="/panel/profil" fragment="bildirim-tercihleri"><svg lucideIcon="sliders-horizontal"></svg>Tercihler</a>
        @if (unread() > 0) { <button class="btn btn-secondary btn-sm" (click)="readAll()"><svg lucideIcon="check"></svg>Tümünü okundu say</button> }
      </app-page-header>

      <div class="segmented self-start">
        <button [class.active]="filter() === 'all'" (click)="filter.set('all')">Tümü</button>
        <button [class.active]="filter() === 'unread'" (click)="filter.set('unread')">Okunmamış ({{ unread() }})</button>
      </div>

      <div class="card overflow-hidden">
        @if (!live.inbox()) {
          @for (i of [1,2,3]; track i) { <div class="list-item"><div class="skeleton size-11 rounded-xl"></div><div class="flex-1 stack gap-2"><div class="skeleton h-4 w-1/2"></div><div class="skeleton h-3 w-3/4"></div></div></div> }
        } @else if (items().length === 0) {
          <app-empty title="Bildirim yok" text="Yeni bir borç, ödeme ya da duyuru olduğunda burada görünür." icon="bell" module="m-notice" />
        } @else {
          <div class="list stagger">
            @for (n of items(); track n.id) {
              <button type="button" class="list-item text-left w-full bg-transparent border-x-0 border-b-0 cursor-pointer hover:bg-[var(--c-surface-2)]" (click)="open(n)" [class]="cat(n).module"
                      [style.background]="n.isRead ? null : 'color-mix(in srgb, var(--accent-soft) 45%, transparent)'">
                <span class="icon-tile"><svg [lucideIcon]="cat(n).icon"></svg></span>
                <span class="flex-1 min-w-0">
                  <span class="row gap-2"><span class="font-bold" [class.font-extrabold]="!n.isRead">{{ n.title }}</span>@if (!n.isRead) { <span class="dot" style="color:var(--accent)"></span> }</span>
                  <span class="block text-sm text-2 mt-0.5">{{ n.body }}</span>
                  <span class="block text-xs muted mt-1">{{ cat(n).label }} · {{ n.createdAtUtc | ago }}</span>
                </span>
                @if (n.link) { <svg lucideIcon="chevron-right" class="size-5 muted"></svg> }
              </button>
            }
          </div>
        }
      </div>
    </div>
  `
})
export class InboxPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  readonly live = inject(LiveService);
  readonly filter = signal<'all' | 'unread'>('all');
  readonly unread = computed(() => this.live.inbox()?.unreadCount ?? 0);
  readonly items = computed(() => (this.live.inbox()?.items ?? []).filter(i => this.filter() === 'all' || !i.isRead));

  constructor() { this.live.refresh(); }
  cat(n: InboxItem) { return CATEGORY[n.category] ?? { label: 'Bildirim', icon: 'bell', module: 'm-notice' }; }

  open(n: InboxItem): void {
    if (!n.isRead) this.api.markRead(n.id).subscribe(() => this.live.refresh());
    if (n.link) this.router.navigateByUrl(n.link);
  }

  readAll(): void { this.api.markRead(null).subscribe(() => this.live.refresh()); }
}
