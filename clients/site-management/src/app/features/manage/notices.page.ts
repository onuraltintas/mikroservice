import { Component, computed, effect, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { Pager } from '../../core/pager';
import { LiveService } from '../../core/live.service';
import { Account, PaymentNotice, PaymentNoticeStatus } from '../../core/models';
import { money, saveBlob } from '../../core/format';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { ConfirmService } from '../../ui/confirm.service';
import { EmptyStateComponent } from '../../ui/empty-state.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { AgoPipe, MoneyPipe, TrDatePipe } from '../../ui/pipes';

@Component({
  selector: 'app-notices',
  imports: [LucideDynamicIcon, PageHeaderComponent, EmptyStateComponent, MoneyPipe, TrDatePipe, AgoPipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page">
      <app-page-header title="Ödeme bildirimleri" subtitle="Sakinlerin havale bildirimleri. Onaylayınca tahsilat kaydı ve makbuz oluşur." icon="bell-ring" module="m-notice" />
      <div class="segmented self-start">
        <button [class.active]="status() === 1" (click)="show(1)">Bekleyen ({{ pendingCount() }})</button>
        <button [class.active]="status() === 2" (click)="show(2)">Onaylanan</button>
        <button [class.active]="status() === 3" (click)="show(3)">Reddedilen</button>
      </div>
      <div class="grid gap-3 stagger">
        @for (n of shown(); track n.id) {
          <div class="card card-pad m-notice row items-start">
            <span class="icon-tile"><svg lucideIcon="landmark"></svg></span>
            <div class="flex-1 min-w-0">
              <div class="row gap-2"><h3>{{ n.blockName }} / {{ n.unitNumber }}</h3><span class="font-display num text-lg font-extrabold">{{ n.amountMinorUnits | money }}</span></div>
              <p class="text-sm text-2">{{ n.senderName }} · {{ n.transferDate | trDate }} · {{ accountName(n.financialAccountId) }}</p>
              @if (n.note) { <p class="text-sm muted mt-1">“{{ n.note }}”</p> }
              @if (n.rejectionReason) { <p class="text-sm mt-1" style="color:var(--c-danger)">Red gerekçesi: {{ n.rejectionReason }}</p> }
              @if (n.receiptNumber) { <p class="text-sm mt-1" style="color:var(--c-success)">Makbuz {{ n.receiptNumber }}</p> }
              <p class="text-xs muted mt-1">{{ n.createdAtUtc | ago }}</p>
            </div>
            <div class="row">
              @if (n.hasReceipt) { <button class="btn btn-ghost btn-sm" (click)="receipt(n)"><svg lucideIcon="file-text"></svg>Dekont</button> }
              @if (n.status === 1 && session.isManager()) {
                <button class="btn btn-secondary btn-sm" (click)="reject(n)"><svg lucideIcon="x"></svg>Reddet</button>
                <button class="btn btn-primary btn-sm" (click)="approve(n)" [disabled]="busy()"><svg lucideIcon="check"></svg>Onayla</button>
              }
            </div>
          </div>
        } @empty { <div class="card"><app-empty [title]="status() === 1 ? 'Bekleyen bildirim yok' : 'Kayıt yok'" text="Ödeme kodunu yazan sakinlerin havaleleri banka ekstresiyle kendiliğinden eşleşir." icon="bell-ring" module="m-notice" /></div> }
        @if (pager.more()) { <button type="button" class="btn btn-ghost w-full max-md:min-h-[44px]" (click)="pager.next()" [disabled]="pager.loading()">Daha fazla göster</button> }
      </div>
    </div>
  `
})
export class NoticesPage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  private readonly live = inject(LiveService);
  readonly status = signal<PaymentNoticeStatus>(PaymentNoticeStatus.Pending);
  /** 18.12.2026: the tab's notices filtered on the server, page by page (old approved ones pushed new ones past 500). */
  readonly pager = new Pager<PaymentNotice>((skip, take) => this.api.notices(this.status(), skip, take), 30);
  readonly items = this.pager.items;
  readonly pendingCount = signal(0);
  readonly accounts = signal<Account[]>([]);
  readonly busy = signal(false);
  readonly shown = this.items;

  constructor() { effect(() => { if (this.session.propertyId()) this.load(); }); }
  show(status: PaymentNoticeStatus): void { this.status.set(status); this.pager.reload(); }
  load(): void {
    this.pager.reload();
    this.api.notices(PaymentNoticeStatus.Pending, 0, 500).subscribe(n => this.pendingCount.set(n.length));
    this.api.accounts().subscribe(a => this.accounts.set(a));
  }
  accountName(id: string): string { return this.accounts().find(a => a.id === id)?.name ?? ''; }

  receipt(n: PaymentNotice): void {
    this.api.download(this.api.noticeReceiptUrl(n.id)).subscribe({ next: b => { const url = URL.createObjectURL(b); window.open(url, '_blank'); setTimeout(() => URL.revokeObjectURL(url), 60000); }, error: e => this.toast.error(errorText(e)) });
  }

  async approve(n: PaymentNotice): Promise<void> {
    const r = await this.confirm.ask({ title: 'Bildirim onaylansın mı?', text: `${money(n.amountMinorUnits)} ${n.blockName} / ${n.unitNumber} hesabına tahsilat olarak işlenir ve makbuz kesilir. Parayı banka hesabında gördüğünüzden emin olun.`, confirmText: 'Onayla' });
    if (!r.ok) return;
    this.busy.set(true);
    this.api.approveNotice(n.id).subscribe({ next: x => { this.busy.set(false); this.toast.success(`Onaylandı. Makbuz ${x.receiptNumber}.`); this.load(); this.live.refresh(); }, error: e => { this.busy.set(false); this.toast.error(errorText(e)); } });
  }

  async reject(n: PaymentNotice): Promise<void> {
    const r = await this.confirm.ask({ title: 'Bildirim reddedilsin mi?', text: 'Sakine gerekçeyle birlikte bildirim gider.', reasonLabel: 'Red gerekçesi', danger: true, confirmText: 'Reddet' });
    if (!r.ok) return;
    this.api.rejectNotice(n.id, r.reason).subscribe({ next: () => { this.toast.success('Reddedildi.'); this.load(); this.live.refresh(); }, error: e => this.toast.error(errorText(e)) });
  }
}
