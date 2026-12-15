import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { Account, AgingRow, ChargeStatus, LedgerRow, METHOD_LABEL, PaymentResult, Structure, Unit, UnitAccount } from '../../core/models';
import { daysUntil, money, parseMoney, saveBlob, todayIso } from '../../core/format';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { ConfirmService } from '../../ui/confirm.service';
import { ModalComponent } from '../../ui/modal.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { MoneyPipe, TrDatePipe } from '../../ui/pipes';

@Component({
  selector: 'app-collections',
  imports: [FormsModule, LucideDynamicIcon, PageHeaderComponent, ModalComponent, MoneyPipe, TrDatePipe],
  template: `
    <div class="page">
      <app-page-header title="Tahsilat" subtitle="Elden ya da havaleyle gelen ödemeyi girin; borçlara sırayla mahsup edilir ve makbuz kesilir" icon="hand-coins" module="m-payment">
        @if (session.isManager()) { <button class="btn btn-secondary" (click)="runLateFees()"><svg lucideIcon="percent"></svg>Gecikme tazminatını işlet</button> }
      </app-page-header>

      <div class="grid gap-4 md:grid-cols-[16rem_1fr] xl:grid-cols-[20rem_1fr]">
        <!-- Unit picker -->
        <div class="card overflow-hidden self-start">
          <div class="p-3"><label class="sr-only" for="us">Daire ara</label><input id="us" class="input" [ngModel]="q()" (ngModelChange)="q.set($event)" placeholder="Daire ya da kişi ara" /></div>
          <div class="list max-h-[60vh] overflow-y-auto">
            @for (u of unitList(); track u.id) {
              <button type="button" class="list-item text-left w-full bg-transparent border-x-0 border-b-0 cursor-pointer" (click)="pick(u)"
                      [style.background]="unit()?.id === u.id ? 'var(--c-brand-tint)' : null">
                <span class="flex-1 min-w-0"><span class="block font-semibold">{{ u.blockName }} / {{ u.unitNumber }}</span><span class="block text-xs muted truncate">{{ resident(u) }}</span></span>
                @if (balance(u.id); as b) { @if (b.balanceMinorUnits > 0) { <span class="num text-sm font-bold" [style.color]="b.maxOverdueDays > 0 ? 'var(--c-danger)' : null">{{ b.balanceMinorUnits | money }}</span> } }
              </button>
            }
          </div>
        </div>

        <!-- Unit account -->
        <div class="stack">
          @if (!unit()) {
            <div class="card card-pad text-center muted py-14"><svg lucideIcon="house" class="size-10 mx-auto mb-3 opacity-50"></svg>Soldan bir daire seçin.</div>
          } @else {
            <div class="card card-pad row">
              <span class="icon-tile m-structure"><svg lucideIcon="house"></svg></span>
              <div class="flex-1"><h2>{{ unit()!.blockName }} / {{ unit()!.unitNumber }}</h2><p class="text-sm muted">{{ resident(unit()!) }}</p></div>
              @if (account(); as a) {
                <div class="text-right"><p class="text-xs muted">Açık</p><p class="font-display num text-xl font-extrabold">{{ a.openMinorUnits | money }}</p>
                  @if (a.overdueMinorUnits > 0) { <p class="text-xs font-bold" style="color:var(--c-danger)">{{ a.overdueMinorUnits | money }} gecikmiş</p> }
                  @if (a.creditMinorUnits > 0) { <p class="text-xs font-bold" style="color:var(--c-success)">Avans {{ a.creditMinorUnits | money }}</p> }</div>
              }
              @if (session.isManager()) { <button class="btn btn-primary" (click)="openPay()"><svg lucideIcon="plus"></svg>Tahsilat gir</button> }
            </div>
            <div class="table-wrap">
              <table class="table">
                <thead><tr><th>Borç</th><th>Borçlu</th><th>Son ödeme</th><th class="right">Tutar</th><th class="right">Kalan</th></tr></thead>
                <tbody>
                  @for (c of openCharges(); track c.id) {
                    <tr><td><span class="row gap-2"><span class="size-2.5 rounded-full" [style.background]="c.chargeTypeColor"></span>{{ c.description }}</span></td><td>{{ c.debtorName }}</td>
                      <td [style.color]="daysUntil(c.dueDate) < 0 ? 'var(--c-danger)' : null">{{ c.dueDate | trDate }}</td><td class="right num">{{ c.amountMinorUnits | money }}</td><td class="right num font-bold">{{ c.remainingMinorUnits | money }}</td></tr>
                  } @empty { <tr><td colspan="5" class="muted">Açık borç yok.</td></tr> }
                </tbody>
              </table>
            </div>
          }

          <div class="card overflow-hidden">
            <div class="row px-5 pt-4 pb-2"><h3 class="flex-1">Son tahsilatlar</h3><button class="btn btn-ghost btn-sm" (click)="paymentsExcel()"><svg lucideIcon="file-spreadsheet"></svg>Tümü (Excel)</button></div>
            <div class="list">
              @for (p of payments(); track p.id) {
                <div class="list-item" [style.opacity]="p.isReversed ? .55 : 1">
                  <span class="icon-tile m-payment" style="width:2.25rem;height:2.25rem"><svg lucideIcon="receipt"></svg></span>
                  <div class="flex-1 min-w-0"><p class="font-semibold">{{ p.blockName }} / {{ p.unitNumber }} · {{ method(p.paymentMethod) }}</p>
                    <p class="text-xs muted truncate">{{ p.entryDate | trDate }} · {{ p.receiptNumber ?? '' }} · {{ p.description }}</p></div>
                  @if (p.isReversed) { <span class="chip chip-danger">İptal</span> }
                  <span class="num font-bold">{{ p.amountMinorUnits | money }}</span>
                  <button class="btn btn-ghost btn-sm" (click)="receipt(p.id, p.receiptNumber)" aria-label="Makbuzu indir"><svg lucideIcon="file-down"></svg></button>
                  @if (session.isManager() && !p.isReversed && p.paymentMethod !== 4) {
                    <label class="btn btn-ghost btn-sm" title="Dekont ekle (PDF ya da fotoğraf)"><svg lucideIcon="paperclip"></svg><input type="file" accept="application/pdf,image/jpeg,image/png" class="sr-only" (change)="attachDekont(p.id, $event)" /></label>
                  }
                  <button class="btn btn-ghost btn-sm" (click)="dekont(p.id)" title="Dekontu aç" aria-label="Dekontu aç"><svg lucideIcon="file-text"></svg></button>
                  @if (session.isManager() && !p.isReversed) { <button class="btn btn-ghost btn-sm" (click)="reverse(p)" aria-label="Tahsilatı iptal et"><svg lucideIcon="rotate-ccw"></svg></button> }
                </div>
              } @empty { <p class="px-5 pb-5 muted text-sm">Henüz tahsilat yok.</p> }
            </div>
          </div>
        </div>
      </div>
    </div>

    <app-modal [open]="payOpen()" title="Tahsilat gir" [subtitle]="unit() ? unit()!.blockName + ' / ' + unit()!.unitNumber : null" (closed)="payOpen.set(false)">
      @if (result(); as r) {
        <div class="text-center stack items-center">
          <span class="icon-tile m-finance" style="width:4rem;height:4rem;border-radius:20px;animation:pop var(--d-slow) var(--ease)"><svg lucideIcon="circle-check"></svg></span>
          <h2>Tahsilat kaydedildi</h2><p class="muted">Makbuz no <strong>{{ r.receiptNumber }}</strong> · {{ r.allocations.length }} borca mahsup edildi
            @if (r.creditMinorUnits > 0) { · {{ r.creditMinorUnits | money }} avans } </p>
          @if (autoReceipt()) { <p class="hint">Elden ödeme: makbuz PDF'i kendiliğinden indirildi. Gerekirse aşağıdan yeniden indirin.</p> }
          <div class="row flex-wrap justify-center"><button class="btn btn-secondary" (click)="receipt(r.ledgerEntryId, r.receiptNumber)"><svg lucideIcon="file-down"></svg>Makbuz PDF</button>
            <label class="btn btn-secondary"><svg lucideIcon="paperclip"></svg>Dekont ekle<input type="file" accept="application/pdf,image/jpeg,image/png" class="sr-only" (change)="attachDekont(r.ledgerEntryId, $event)" /></label>
            <button class="btn btn-primary" (click)="payOpen.set(false)">Tamam</button></div>
        </div>
      } @else {
        <div class="stack">
          <div class="segmented self-start">@for (m of [1, 2]; track m) { <button [class.active]="payMethod === m" (click)="payMethod = m">{{ method(m) }}</button> }</div>
          <div class="grid sm:grid-cols-2 gap-3">
            <div class="field"><label for="pa">Tutar (₺)</label><input id="pa" class="input num" inputmode="decimal" [(ngModel)]="payAmount" /></div>
            <div class="field"><label for="pd">Tarih</label><input id="pd" class="input" type="date" [(ngModel)]="payDate" [max]="today" /></div>
            <div class="field sm:col-span-2"><label for="pacc">Hesap</label><select id="pacc" class="select" [(ngModel)]="payAccount">@for (a of accounts(); track a.id) { <option [value]="a.id">{{ a.name }}{{ a.iban ? ' · ' + a.iban.slice(-4) : '' }}</option> }</select></div>
            <div class="field sm:col-span-2"><label for="pdesc">Açıklama</label><input id="pdesc" class="input" [(ngModel)]="payDesc" placeholder="Tahsilat" maxlength="200" /></div>
          </div>
          <p class="hint">Tutar önce gecikme tazminatına (ayara göre), sonra en eski borca mahsup edilir; artan tutar avans olarak kalır ve yeni borçlardan düşülür.</p>
          <div class="row justify-end"><button class="btn btn-secondary" (click)="payOpen.set(false)">Vazgeç</button><button class="btn btn-primary" (click)="pay()" [disabled]="busy()"><svg lucideIcon="check"></svg>Kaydet</button></div>
        </div>
      }
    </app-modal>
  `
})
export class CollectionsPage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  readonly yeni = input<string>();
  readonly daysUntil = daysUntil;
  readonly today = todayIso();
  readonly structure = signal<Structure | null>(null);
  readonly aging = signal<AgingRow[]>([]);
  readonly accounts = signal<Account[]>([]);
  readonly payments = signal<LedgerRow[]>([]);
  readonly unit = signal<Unit | null>(null);
  readonly account = signal<UnitAccount | null>(null);
  readonly q = signal('');
  readonly payOpen = signal(false);
  readonly result = signal<PaymentResult | null>(null);
  readonly busy = signal(false);
  payMethod = 1; payAmount = ''; payDate = todayIso(); payAccount = ''; payDesc = '';

  readonly units = computed(() => (this.structure()?.blocks ?? []).flatMap(b => b.units));
  readonly unitList = computed(() => {
    const q = this.q().toLocaleLowerCase('tr');
    return this.units().filter(u => !q || `${u.blockName} ${u.unitNumber} ${this.resident(u)}`.toLocaleLowerCase('tr').includes(q))
      .sort((a, b) => (this.balance(b.id)?.balanceMinorUnits ?? 0) - (this.balance(a.id)?.balanceMinorUnits ?? 0));
  });
  readonly openCharges = computed(() => (this.account()?.charges ?? []).filter(c => c.status === ChargeStatus.Open || c.status === ChargeStatus.PartiallyPaid).sort((a, b) => a.dueDate.localeCompare(b.dueDate)));

  constructor() {
    effect(() => { if (this.session.propertyId()) this.load(); });
  }

  load(): void {
    this.api.structure().subscribe(s => { this.structure.set(s); if (this.yeni() && !this.unit() && this.units()[0]) { /* wait for pick */ } });
    this.api.aging().subscribe(a => this.aging.set(a));
    this.api.accounts().subscribe(a => { this.accounts.set(a.filter(x => x.isActive)); this.payAccount ||= this.accounts()[0]?.id ?? ''; });
    this.loadPayments();
  }
  /** 07.12.2026: every payment of this year as Excel (the list shows the last 30). */
  paymentsExcel(): void {
    const from = `${new Date().getFullYear()}-01-01`;
    this.api.download(this.api.ledgerXlsxUrl({ entryType: 3, from })).subscribe({ next: b => saveBlob(b, `tahsilatlar-${from.slice(0, 4)}.xlsx`), error: e => this.toast.error(errorText(e)) });
  }

  loadPayments(): void { this.api.ledger({ entryType: 3 }).subscribe(p => this.payments.set(p.slice(0, 30))); }

  balance(unitId: string): AgingRow | undefined { return this.aging().find(a => a.unitId === unitId); }
  resident(u: Unit): string { return u.activeOccupancies.map(o => o.fullName).join(', ') || 'Boş'; }
  method(m?: number | null): string { return METHOD_LABEL[m ?? 1]; }

  pick(u: Unit): void {
    this.unit.set(u); this.account.set(null);
    this.api.unitAccount(u.id).subscribe(a => this.account.set(a));
  }

  openPay(): void {
    this.result.set(null);
    this.payAmount = money(this.account()?.openMinorUnits ?? 0, false);
    this.payDesc = ''; this.payDate = todayIso();
    this.payOpen.set(true);
  }

  readonly autoReceipt = signal(false);

  pay(): void {
    const amount = parseMoney(this.payAmount);
    if (!amount) { this.toast.error('Tutarı yazın.'); return; }
    if (!this.payAccount) { this.toast.error('Hesap seçin (Site ayarları → Hesaplar).'); return; }
    this.busy.set(true);
    const method = this.payMethod;
    this.api.recordPayment({ unitId: this.unit()!.id, financialAccountId: this.payAccount, paymentMethod: this.payMethod, amountMinorUnits: amount,
      paymentDate: this.payDate, description: this.payDesc.trim() || null }).subscribe({
      next: r => {
        this.busy.set(false); this.result.set(r); this.pick(this.unit()!); this.loadPayments(); this.api.aging().subscribe(a => this.aging.set(a));
        // 14.12.2026: a cash payment hands the resident a receipt at once; a transfer's receipt stays one click away.
        this.autoReceipt.set(method === 1);
        if (method === 1 && r.receiptNumber) this.receipt(r.ledgerEntryId, r.receiptNumber);
      },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  receipt(entryId: string, no?: string | null): void {
    this.api.download(this.api.receiptPdfUrl(entryId)).subscribe({ next: b => saveBlob(b, `makbuz-${no ?? entryId}.pdf`), error: e => this.toast.error(errorText(e)) });
  }
  /** 15.12.2026: a bank receipt (PDF or photo) on a payment; the resident sees it with the payment. */
  attachDekont(entryId: string, ev: Event): void {
    const file = (ev.target as HTMLInputElement).files?.[0]; if (!file) return;
    this.api.uploadPaymentReceipt(entryId, file).subscribe({ next: () => this.toast.success('Dekont eklendi.'), error: e => this.toast.error(errorText(e, 'Dekont yüklenemedi.')) });
  }
  dekont(entryId: string): void {
    this.api.download(this.api.paymentReceiptUrl(entryId)).subscribe({ next: b => saveBlob(b, `dekont-${entryId.slice(0, 8)}${b.type === 'application/pdf' ? '.pdf' : '.jpg'}`),
      error: () => this.toast.error('Bu tahsilatın dekontu yok.') });
  }


  async reverse(p: LedgerRow): Promise<void> {
    const r = await this.confirm.ask({ title: 'Tahsilat iptal edilsin mi?', text: `${p.blockName} / ${p.unitNumber} · ${money(p.amountMinorUnits)}. Mahsup edilen borçlar yeniden açılır; defterde iptal kaydı oluşur.`,
      reasonLabel: 'Gerekçe', danger: true, confirmText: 'İptal et' });
    if (!r.ok) return;
    this.api.reversePayment(p.id, r.reason).subscribe({ next: () => { this.toast.success('Tahsilat iptal edildi.'); this.loadPayments(); if (this.unit()) this.pick(this.unit()!); }, error: e => this.toast.error(errorText(e)) });
  }

  runLateFees(): void {
    this.api.runLateFees().subscribe({ next: r => this.toast.success(r.chargesCreated ? `${r.chargesCreated} gecikme tazminatı yazıldı (${money(r.totalMinorUnits)}).` : 'Yazılacak gecikme tazminatı yok (ayarlardan açık olmalı).'), error: e => this.toast.error(errorText(e)) });
  }
}
