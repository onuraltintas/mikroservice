import { Component, computed, effect, inject, input, output, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { Account, AccountType, Charge, ChargeStatus, PaymentMethod, PaymentResult, UnitAccount } from '../../core/models';
import { daysUntil, money, parseMoney, saveBlob, todayIso } from '../../core/format';
import { errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { ModalComponent } from '../../ui/modal.component';
import { MoneyPipe, TrDatePipe } from '../../ui/pipes';

/** The unit a payment is taken for. */
export interface CollectTarget { unitId: string; label: string; resident?: string | null; }

/** First active bank account, else the first active account. */
export function defaultPaymentAccount(accounts: Account[]): Account | undefined {
  const active = accounts.filter(a => a.isActive);
  return active.find(a => a.accountType === AccountType.Bank) ?? active[0];
}

/**
 * 15.12.2026: one payment form for the whole panel (home, Tahsilat, a flat's card). The amount starts at the flat's
 * whole open debt and can be changed; "Tamamı" puts it back. Picking debts is optional and folded away. One scroll,
 * the action stays in view at the bottom.
 */
@Component({
  selector: 'app-collect-dialog',
  imports: [FormsModule, LucideDynamicIcon, ModalComponent, MoneyPipe, TrDatePipe],
  styles: [`
    .sum { display:grid; grid-template-columns: 1fr auto; gap:.25rem 1rem; padding:.85rem 1rem; border-radius: var(--r-md); background: var(--c-surface-2); }
    .amount { font: 800 1.5rem var(--font-display); font-variant-numeric: tabular-nums; height: 3.25rem; }
    .pick { display:grid; grid-template-columns: auto 1fr auto; align-items:center; gap:.25rem .75rem; padding:.6rem .75rem; border-top:1px solid var(--c-border); cursor:pointer; min-height:44px; }
    .pick:first-child { border-top:0; }
    .pick input { width:1.15rem; height:1.15rem; accent-color: var(--c-brand); }
    details > summary { list-style:none; cursor:pointer; }
    details > summary::-webkit-details-marker { display:none; }
    details[open] .chev { transform: rotate(90deg); }
    .chev { transition: transform var(--d-fast) ease; }
  `],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <app-modal [open]="open()" [title]="result() ? 'Tahsilat kaydedildi' : 'Tahsilat'" [subtitle]="target()?.label ?? null" (closed)="close()">
      @if (result(); as r) {
        <div class="stack items-center text-center py-2">
          <span class="icon-tile m-finance" style="width:3.5rem;height:3.5rem"><svg lucideIcon="circle-check" class="size-7"></svg></span>
          <p class="font-display num text-3xl font-extrabold">{{ paidAmount() | money }}</p>
          <p class="muted">Makbuz <strong>{{ r.receiptNumber }}</strong> · {{ r.allocations.length }} borç kapandı@if (r.creditMinorUnits > 0) { · {{ r.creditMinorUnits | money }} avans }</p>
          @if (autoReceipt()) { <p class="hint">Nakit ödeme: makbuz PDF'i indirildi.</p> }
        </div>
      } @else if (!account()) {
        <div class="skeleton h-40"></div>
      } @else {
        <div class="stack">
          <div class="sum">
            <span class="muted font-semibold">Açık borç</span><span class="num font-extrabold">{{ full() | money }}</span>
            @if (account()!.overdueMinorUnits > 0) { <span class="text-sm" style="color:var(--c-danger)">Gecikmiş</span><span class="num text-sm font-bold" style="color:var(--c-danger)">{{ account()!.overdueMinorUnits | money }}</span> }
            @if (account()!.creditMinorUnits > 0) { <span class="text-sm" style="color:var(--c-success)">Avans</span><span class="num text-sm font-bold" style="color:var(--c-success)">{{ account()!.creditMinorUnits | money }}</span> }
          </div>

          <div class="field">
            <label for="cd-amount">Alınan tutar (₺)</label>
            <div class="row !flex-nowrap">
              <input id="cd-amount" class="input num amount flex-1 min-w-0" inputmode="decimal" autocomplete="off" [ngModel]="amountText()" (ngModelChange)="amountText.set($event)" />
              <button type="button" class="btn btn-secondary shrink-0" (click)="setFull()" [disabled]="full() <= 0">Tamamı</button>
            </div>
            @if (amountHint(); as h) { <p class="hint" [style.color]="h.tone">{{ h.text }}</p> }
          </div>

          <div class="field">
            <span class="label">Ödeme şekli</span>
            <div class="segmented w-full" role="radiogroup" aria-label="Ödeme şekli">
              <button type="button" class="flex-1" role="radio" [attr.aria-checked]="method() === 2" [class.active]="method() === 2" (click)="method.set(2)">Havale/EFT</button>
              <button type="button" class="flex-1" role="radio" [attr.aria-checked]="method() === 1" [class.active]="method() === 1" (click)="method.set(1)">Nakit</button>
            </div>
          </div>

          <div class="grid sm:grid-cols-2 gap-3">
            <div class="field"><label for="cd-date">Tarih</label><input id="cd-date" class="input" type="date" [(ngModel)]="date" [max]="today" /></div>
            @if (accounts().length > 1) {
              <div class="field"><label for="cd-acc">Hesap</label>
                <select id="cd-acc" class="select" [(ngModel)]="accountId">@for (a of accounts(); track a.id) { <option [value]="a.id">{{ a.name }}</option> }</select></div>
            } @else {
              <div class="field min-w-0"><span class="label">Hesap</span><p class="truncate text-sm font-semibold py-2.5" [title]="accounts()[0]?.name ?? ''">{{ accounts()[0]?.name ?? 'Hesap yok' }}</p></div>
            }
          </div>

          @if (open_().length > 1) {
            <details class="card overflow-hidden" [open]="picked().size > 0">
              <summary class="row px-4 py-3 font-semibold">
                <svg lucideIcon="chevron-right" class="size-4 chev"></svg>
                <span class="flex-1">Belirli borçları kapat <span class="muted font-normal text-sm">(isteğe bağlı)</span></span>
                @if (picked().size > 0) { <span class="chip">{{ picked().size }} seçili</span> }
              </summary>
              <div>
                @for (c of open_(); track c.id) {
                  <label class="pick">
                    <input type="checkbox" [checked]="picked().has(c.id)" (change)="toggle(c)" />
                    <span class="min-w-0"><span class="block font-semibold text-sm truncate">{{ c.description }}</span>
                      <span class="block text-xs" [style.color]="late(c) ? 'var(--c-danger)' : 'var(--c-text-3)'">Son ödeme {{ c.dueDate | trDate }}</span></span>
                    <span class="num text-sm font-bold">{{ c.remainingMinorUnits | money }}</span>
                  </label>
                }
              </div>
              <p class="hint px-4 pb-3">{{ picked().size ? 'Seçilenler önce kapanır.' : 'Seçmezseniz en eski borçtan başlayarak kapanır.' }} Fazlası avans olur.</p>
            </details>
          }

          <div class="field"><label for="cd-desc">Açıklama <span class="muted font-normal">(isteğe bağlı)</span></label>
            <input id="cd-desc" class="input" [(ngModel)]="desc" placeholder="Ör. Aralık aidatı, elden" maxlength="200" /></div>
        </div>
      }

      <div footer class="modal-footer">
        @if (result(); as r) {
          <button type="button" class="btn btn-secondary" (click)="receipt(r)"><svg lucideIcon="file-down"></svg>Makbuz</button>
          <label class="btn btn-secondary"><svg lucideIcon="paperclip"></svg>Dekont ekle<input type="file" accept="application/pdf,image/jpeg,image/png" class="sr-only" (change)="attach(r, $event)" /></label>
          <span class="spacer"></span>
          <button type="button" class="btn btn-primary" (click)="close()">Tamam</button>
        } @else {
          <button type="button" class="btn btn-ghost" (click)="close()">Vazgeç</button>
          <span class="spacer"></span>
          <button type="button" class="btn btn-primary" (click)="save()" [disabled]="busy() || !account() || !amount()">
            <svg lucideIcon="check"></svg>{{ amount() ? (amount()! | money) + ' tahsil et' : 'Tahsil et' }}</button>
        }
      </div>
    </app-modal>
  `
})
export class CollectDialogComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  readonly target = input<CollectTarget | null>(null);
  readonly closed = output<void>();
  /** Raised after a payment is saved; the page reloads its lists. */
  readonly paid = output<PaymentResult>();

  readonly today = todayIso();
  readonly account = signal<UnitAccount | null>(null);
  readonly accounts = signal<Account[]>([]);
  readonly amountText = signal('');
  readonly method = signal<number>(PaymentMethod.BankTransfer);
  readonly picked = signal<Set<string>>(new Set());
  readonly result = signal<PaymentResult | null>(null);
  readonly paidAmount = signal(0);
  readonly busy = signal(false);
  readonly autoReceipt = signal(false);
  date = todayIso(); accountId = ''; desc = '';

  readonly open = computed(() => this.target() !== null);
  readonly full = computed(() => Math.max(0, (this.account()?.openMinorUnits ?? 0) - (this.account()?.creditMinorUnits ?? 0)));
  readonly open_ = computed(() => (this.account()?.charges ?? [])
    .filter(c => (c.status === ChargeStatus.Open || c.status === ChargeStatus.PartiallyPaid) && c.remainingMinorUnits > 0)
    .sort((a, b) => a.dueDate.localeCompare(b.dueDate)));
  readonly amount = computed(() => parseMoney(this.amountText()) || null);
  readonly amountHint = computed(() => {
    const a = this.amount(), f = this.full();
    if (!a || !f) return null;
    if (a < f) return { text: `Kısmi ödeme · kalan ${money(f - a)}`, tone: 'var(--c-text-3)' };
    if (a > f) return { text: `Fazlası ${money(a - f)} avans olarak kalır`, tone: 'var(--c-success)' };
    return { text: 'Borcun tamamı kapanır', tone: 'var(--c-success)' };
  });

  constructor() {
    effect(() => {
      const t = this.target();
      if (!t) return;
      this.account.set(null); this.result.set(null); this.picked.set(new Set()); this.desc = ''; this.date = todayIso();
      this.method.set(PaymentMethod.BankTransfer); this.busy.set(false); this.autoReceipt.set(false);
      this.api.unitAccount(t.unitId).subscribe({
        next: a => { this.account.set(a); this.setFull(); },
        error: e => { this.toast.error(errorText(e)); this.close(); }
      });
      this.api.accounts().subscribe(list => {
        const active = list.filter(x => x.isActive);
        this.accounts.set(active);
        this.accountId = defaultPaymentAccount(active)?.id ?? '';
      });
    });
  }

  late(c: Charge): boolean { return daysUntil(c.dueDate) < 0; }
  setFull(): void { this.picked.set(new Set()); this.amountText.set(this.full() ? money(this.full(), false) : ''); }

  toggle(c: Charge): void {
    const next = new Set(this.picked());
    next.has(c.id) ? next.delete(c.id) : next.add(c.id);
    this.picked.set(next);
    const sum = this.open_().filter(x => next.has(x.id)).reduce((s, x) => s + x.remainingMinorUnits, 0);
    this.amountText.set(money(next.size ? sum : this.full(), false));
  }

  save(): void {
    const t = this.target(), amount = this.amount();
    if (!t || !amount) { this.toast.error('Tutarı yazın.'); return; }
    if (!this.accountId) { this.toast.error('Önce bir hesap ekleyin (Site ayarları → Hesaplar).'); return; }
    const method = this.method();
    const chargeIds = this.open_().filter(c => this.picked().has(c.id)).map(c => c.id);
    this.busy.set(true);
    this.api.recordPayment({ unitId: t.unitId, financialAccountId: this.accountId, paymentMethod: method, amountMinorUnits: amount,
      paymentDate: this.date, description: this.desc.trim() || null, ...(chargeIds.length ? { chargeIds } : {}) }).subscribe({
      next: r => {
        this.busy.set(false); this.paidAmount.set(amount); this.result.set(r); this.paid.emit(r);
        // A cash payment hands the resident a receipt at once; a transfer's receipt stays one click away.
        this.autoReceipt.set(method === PaymentMethod.Cash && !!r.receiptNumber);
        if (method === PaymentMethod.Cash && r.receiptNumber) this.receipt(r);
      },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  receipt(r: PaymentResult): void {
    this.api.download(this.api.receiptPdfUrl(r.ledgerEntryId)).subscribe({ next: b => saveBlob(b, `makbuz-${r.receiptNumber ?? r.ledgerEntryId}.pdf`), error: e => this.toast.error(errorText(e)) });
  }

  attach(r: PaymentResult, ev: Event): void {
    const file = (ev.target as HTMLInputElement).files?.[0]; if (!file) return;
    this.api.uploadPaymentReceipt(r.ledgerEntryId, file).subscribe({ next: () => this.toast.success('Dekont eklendi.'), error: e => this.toast.error(errorText(e, 'Dekont yüklenemedi.')) });
  }

  close(): void { this.closed.emit(); }
}
