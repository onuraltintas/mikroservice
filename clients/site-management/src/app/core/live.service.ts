import { DestroyRef, Injectable, effect, inject, signal } from '@angular/core';
import { ApiService } from './api.service';
import { Inbox, PaymentNoticeStatus } from './models';
import { SessionService } from './session.service';

/** Counts shown in the menu (unread notifications, transfer notices waiting), refreshed every minute while the tab is visible. */
@Injectable({ providedIn: 'root' })
export class LiveService {
  private readonly api = inject(ApiService);
  private readonly session = inject(SessionService);
  readonly inbox = signal<Inbox | null>(null);
  readonly pendingNotices = signal(0);
  private timer: ReturnType<typeof setInterval> | null = null;

  constructor() {
    effect(() => { if (this.session.signedIn()) { this.session.propertyId(); this.refresh(); } });
  }

  start(destroy: DestroyRef): void {
    if (this.timer) return;
    this.timer = setInterval(() => { if (document.visibilityState === 'visible') this.refresh(); }, 60_000);
    destroy.onDestroy(() => { if (this.timer) clearInterval(this.timer); this.timer = null; });
  }

  refresh(): void {
    if (!this.session.signedIn()) return;
    this.api.inbox().subscribe({ next: i => this.inbox.set(i), error: () => {} });
    if (this.session.propertyId() && this.session.has(1, 2)) {
      this.api.notices(PaymentNoticeStatus.Pending).subscribe({ next: n => this.pendingNotices.set(n.length), error: () => this.pendingNotices.set(0) });
    } else this.pendingNotices.set(0);
  }
}
