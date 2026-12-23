import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { LucideDynamicIcon } from '@lucide/angular';
import { PayLink } from '../../core/models';
import { errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { MoneyPipe, TrDatePipe } from '../../ui/pipes';

interface CardStatus { intentId: string; status: number; totalMinorUnits: number; receiptNumber?: string | null; failureReason?: string | null; }

/**
 * 14.12.2026: a resident's personal payment link (/o/{token}), sent by SMS and e-mail to residents who have no app account.
 * Shows that person's open charges, pays them by card when the site takes cards, lists the site's bank accounts, and lets
 * the person stop the messages. No sign-in; the link itself is the key and expires after 60 days.
 */
@Component({
  selector: 'app-pay-link',
  imports: [LucideDynamicIcon, MoneyPipe, TrDatePipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    @if (state() === 'loading') {
      <div class="stack"><div class="skeleton h-8 w-2/3"></div><div class="skeleton h-32"></div></div>
    } @else if (state() === 'gone') {
      <div class="text-center stack items-center">
        <span class="icon-tile m-ticket" style="width:4rem;height:4rem;border-radius:20px"><svg lucideIcon="circle-x"></svg></span>
        <h1>Bağlantı geçersiz</h1>
        <p class="muted">Bağlantının süresi dolmuş ya da yanlış yazılmış. Güncel bağlantı bir sonraki hatırlatmayla gelir; site yönetimine de sorabilirsiniz.</p>
      </div>
    } @else if (link(); as l) {
      <div class="stack">
        <div><p class="text-sm muted">{{ l.siteName }} · {{ l.unitLabel }}</p><h1>Merhaba {{ l.personName }}</h1></div>

        @if (result(); as r) {
          @if (r.status === 2) {
            <div class="alert alert-success" role="status"><svg lucideIcon="circle-check"></svg>
              <span>Ödemeniz alındı: {{ r.totalMinorUnits | money }}.@if (r.receiptNumber) { Makbuz no: {{ r.receiptNumber }}. }</span></div>
          } @else if (r.status === 1) {
            <div class="alert" role="status"><svg lucideIcon="hourglass"></svg><span>Ödemeniz kontrol ediliyor; birkaç dakika içinde bu sayfayı yenileyin.</span></div>
          } @else {
            <div class="alert alert-danger" role="alert"><svg lucideIcon="circle-x"></svg><span>Ödeme tamamlanmadı. {{ r.failureReason ?? '' }}</span></div>
          }
        }

        @if (l.charges.length === 0) {
          <div class="alert alert-success" role="status"><svg lucideIcon="circle-check"></svg><span>Ödenmemiş borcunuz yok. Teşekkürler.</span></div>
        } @else {
          <div class="card overflow-hidden" style="box-shadow:none">
            <div class="row px-4 py-3" style="background:var(--c-surface-2)"><strong class="flex-1">Ödenmemiş borçlarınız</strong>
              <span class="font-display num text-lg font-extrabold">{{ l.totalMinorUnits | money }}</span></div>
            <div class="list">
              @for (c of l.charges; track c.id) {
                <div class="list-item py-2 text-sm">
                  <div class="flex-1 min-w-0"><p class="truncate">{{ c.description }}</p>
                    <p class="text-xs" [style.color]="c.overdue ? 'var(--c-danger)' : null" [class.muted]="!c.overdue">Son ödeme {{ c.dueDate | trDate }}@if (c.overdue) { · gecikmiş }</p></div>
                  <span class="num font-bold">{{ c.remainingMinorUnits | money }}</span></div>
              }
            </div>
          </div>

          @if (l.cardEnabled && l.cardPayableMinorUnits > 0) {
            <button class="btn btn-primary btn-block" (click)="payByCard()" [disabled]="busy()"><svg lucideIcon="credit-card"></svg>Kartla öde · {{ l.cardPayableMinorUnits | money }}</button>
            @if (l.commissionPassedToResident && l.commissionPercent > 0) { <p class="hint text-center">Kartla ödemede %{{ l.commissionPercent }} hizmet bedeli eklenir.</p> }
            @if (l.cardPayableMinorUnits < l.totalMinorUnits) { <p class="hint text-center">Bazı borçlar kartla ödenemiyor; onları havaleyle ödeyin.</p> }
          }
          @if (l.accounts.length) {
            <div class="stack gap-2">
              <p class="font-semibold">Havale / EFT</p>
              @for (a of l.accounts; track a.iban) {
                <div class="row p-3 rounded-[var(--r-md)]" style="border:1px solid var(--c-border)">
                  <span class="icon-tile" style="width:2.25rem;height:2.25rem"><svg lucideIcon="landmark"></svg></span>
                  <div class="flex-1 min-w-0"><p class="text-sm font-semibold">{{ a.accountHolderName || a.name }}@if (a.bankName) { · {{ a.bankName }} }</p>
                    <p class="num text-sm break-all">{{ a.iban }}</p></div>
                  <button class="btn btn-ghost btn-icon btn-sm" (click)="copy(a.iban!)" aria-label="IBAN'ı kopyala" title="Kopyala"><svg lucideIcon="copy"></svg></button>
                </div>
              }
              <p class="hint">Açıklamaya daire numaranızı ({{ l.unitLabel }}) yazın.</p>
            </div>
          }
        }

        <div class="row justify-center pt-2" style="border-top:1px solid var(--c-border)">
          @if (l.contactStopped) {
            <p class="text-sm muted text-center">Size SMS ve e-posta gönderilmiyor. Yeniden almak için site yönetimine haber verin.</p>
          } @else {
            <button class="btn btn-ghost btn-sm" (click)="stop()" [disabled]="busy()"><svg lucideIcon="bell"></svg>Bu SMS ve e-postaları almak istemiyorum</button>
          }
        </div>
      </div>
    }
  `
})
export class PayLinkPage implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(ToastService);
  readonly token = input.required<string>();
  readonly odeme = input<string | undefined>();
  readonly link = signal<PayLink | null>(null);
  readonly result = signal<CardStatus | null>(null);
  readonly busy = signal(false);
  private readonly gone = signal(false);
  readonly state = computed(() => this.gone() ? 'gone' : this.link() ? 'ready' : 'loading');
  private get base(): string { return `/api/site-management/v1/public/pay/${encodeURIComponent(this.token())}`; }

  ngOnInit(): void {
    const intent = this.odeme();
    if (intent) this.http.get<CardStatus>(`${this.base}/card/${encodeURIComponent(intent)}`).subscribe({ next: r => { this.result.set(r); this.load(); }, error: () => this.load() });
    else this.load();
  }

  private load(): void {
    this.http.get<PayLink>(this.base).subscribe({ next: l => this.link.set(l), error: () => this.gone.set(true) });
  }

  payByCard(): void {
    this.busy.set(true);
    this.http.post<{ checkoutUrl: string }>(`${this.base}/card`, { chargeIds: null }).subscribe({
      next: r => { window.location.href = r.checkoutUrl; },
      error: e => { this.busy.set(false); this.toast.error(errorText(e, 'Kartla ödeme başlatılamadı.')); }
    });
  }

  stop(): void {
    this.busy.set(true);
    this.http.post(`${this.base}/stop`, {}).subscribe({
      next: () => { this.busy.set(false); this.link.update(l => l && { ...l, contactStopped: true }); this.toast.success('Artık SMS ve e-posta gönderilmeyecek.'); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  copy(iban: string): void {
    navigator.clipboard?.writeText(iban.replace(/\s/g, '')).then(() => this.toast.success('IBAN kopyalandı.'), () => this.toast.error('Kopyalanamadı.'));
  }
}
