import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { Charge, ChargeStatus, CHARGE_STATUS_LABEL, MyPayment, PaymentInfo, SharedInvoice, PaymentNotice, PaymentNoticeStatus, UnitAccount } from '../../core/models';
import { daysUntil, money, parseMoney, saveBlob, todayIso } from '../../core/format';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { formatIban } from '../../ui/iban';
import { EmptyStateComponent } from '../../ui/empty-state.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { MoneyPipe, PeriodPipe, TrDatePipe } from '../../ui/pipes';

@Component({
  selector: 'app-payments',
  imports: [FormsModule, LucideDynamicIcon, PageHeaderComponent, EmptyStateComponent, MoneyPipe, TrDatePipe, PeriodPipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page">
      <app-page-header title="Ödemelerim" subtitle="Borçlarınızı kartla ödeyin ya da havale bildirimi gönderin" icon="wallet" module="m-payment" />

      <div class="segmented self-start">
        <button [class.active]="tab() === 'borclar'" (click)="tab.set('borclar')">Açık borçlar</button>
        <button [class.active]="tab() === 'havale'" (click)="tab.set('havale')">Havale ile öde</button>
        <button [class.active]="tab() === 'gecmis'" (click)="tab.set('gecmis')">Geçmiş</button>
        @if (bills().length) { <button [class.active]="tab() === 'faturalar'" (click)="tab.set('faturalar')">Site faturaları</button> }
      </div>

      @if (tab() === 'borclar') {
        @if (!loaded()) { <div class="card card-pad"><div class="skeleton h-40"></div></div> }
        @else if (open().length === 0) {
          <div class="card"><app-empty title="Açık borcunuz yok" text="Yeni bir borç eklendiğinde size bildirim gelir." icon="circle-check" module="m-finance" /></div>
        } @else {
          @for (acc of accounts(); track acc.unitId) {
            @if (openOf(acc).length > 0) {
              <div class="card overflow-hidden">
                <div class="row px-5 pt-4 pb-3">
                  <span class="icon-tile m-structure"><svg lucideIcon="house"></svg></span>
                  <div class="flex-1"><h3>{{ unitLabel(acc) }}</h3><p class="text-sm muted">Açık: {{ acc.openMinorUnits | money }} @if (acc.overdueMinorUnits > 0) { · <span style="color:var(--c-danger)" class="font-semibold">{{ acc.overdueMinorUnits | money }} gecikmiş</span> }</p></div>
                  @if (acc.creditMinorUnits > 0) { <span class="chip chip-success">Avans {{ acc.creditMinorUnits | money }}</span> }
                </div>
                <div class="list">
                  @for (c of openOf(acc); track c.id) {
                    <label class="list-item cursor-pointer">
                      <input type="checkbox" class="size-5 accent-[var(--c-brand)]" [checked]="selected().has(c.id)" (change)="toggle(c)" [attr.aria-label]="c.description" />
                      <span class="size-2.5 rounded-full shrink-0" [style.background]="c.chargeTypeColor"></span>
                      <span class="flex-1 min-w-0">
                        <span class="block font-semibold truncate">{{ c.description }}</span>
                        <span class="block text-xs muted">{{ c.chargeTypeName }} · {{ c.period | period }} · son ödeme {{ c.dueDate | trDate }}
                          @if (late(c) > 0) { <span class="chip chip-danger ml-1">{{ late(c) }} gün gecikti</span> } @else if (late(c) > -4) { <span class="chip chip-warning ml-1">{{ -late(c) === 0 ? 'bugün' : -late(c) + ' gün kaldı' }}</span> }</span>
                      </span>
                      <span class="text-right"><span class="block num font-bold">{{ c.remainingMinorUnits | money }}</span>
                        @if (c.paidMinorUnits > 0) { <span class="block text-xs muted num">{{ c.amountMinorUnits | money }} üzerinden</span> }</span>
                    </label>
                  }
                </div>
              </div>
            }
          }
          <div class="card card-pad sticky bottom-20 lg:bottom-4 z-10 row" style="box-shadow:0 18px 40px -18px rgb(15 23 42 / .35)">
            <div class="flex-1"><p class="text-sm muted">Seçilen {{ selected().size }} borç</p><p class="font-display num text-2xl font-extrabold">{{ selectedTotal() | money }}</p></div>
            <button class="btn btn-secondary" (click)="tab.set('havale'); noticeAmount = fmt(selectedTotal())" [disabled]="selected().size === 0"><svg lucideIcon="landmark"></svg>Havale</button>
            @if (info()?.cardPaymentEnabled) {
              <button class="btn btn-primary" (click)="payByCard()" [disabled]="selected().size === 0 || busy() || mixedUnits()"><svg lucideIcon="credit-card"></svg>Kartla öde</button>
            }
          </div>
          @if (mixedUnits()) { <p class="text-sm muted">Kartla ödemede bir seferde tek dairenin borçları seçilebilir.</p> }
        }
      }

      @if (tab() === 'havale') {
        <div class="grid gap-4 lg:grid-cols-[1fr_1.1fr]">
          <div class="card card-pad stack m-payment">
            <h3>1. Bu hesaba havale/EFT yapın</h3>
            @for (a of info()?.accounts ?? []; track a.id) {
              <div class="p-4 rounded-[var(--r-md)] stack gap-1" style="background:var(--c-surface-2)">
                <p class="font-bold">{{ a.bankName ?? a.name }}</p>
                <p class="text-sm muted">{{ a.accountHolderName ?? a.name }}</p>
                <div class="row"><span class="font-mono num font-bold text-[1.02rem] flex-1 break-all">{{ iban(a.iban) }}</span>
                  <button class="btn btn-ghost btn-sm" (click)="copy(a.iban)"><svg lucideIcon="copy"></svg>Kopyala</button></div>
              </div>
            } @empty { <p class="muted text-sm">Site yönetimi henüz sakinlere açık bir hesap eklemedi.</p> }
            <h3 class="mt-2">2. Açıklamaya bu kodu yazın</h3>
            @for (u of info()?.units ?? []; track u.unitId) {
              <div class="row p-3 rounded-[var(--r-md)]" style="background:var(--c-brand-tint)">
                <span class="flex-1 text-sm">{{ u.blockName }} / {{ u.unitNumber }}</span>
                <span class="font-mono font-extrabold tracking-wider" style="color:var(--c-brand-strong)">{{ u.paymentReference }}</span>
                <button class="btn btn-ghost btn-sm" (click)="copy(u.paymentReference)" aria-label="Kodu kopyala"><svg lucideIcon="copy"></svg></button>
              </div>
            }
            <p class="hint">Kodu yazarsanız ödemeniz banka ekstresinden kendiliğinden eşleşir; bildirim göndermeniz gerekmez.</p>
          </div>

          <div class="card card-pad stack m-notice">
            <h3>3. Ödeme bildirimi gönderin <span class="muted font-normal text-sm">(kodu yazmadıysanız)</span></h3>
            <div class="grid sm:grid-cols-2 gap-3">
              <div class="field"><label for="nu">Daire</label><select id="nu" class="select" [(ngModel)]="noticeUnit">@for (u of info()?.units ?? []; track u.unitId) { <option [value]="u.unitId">{{ u.blockName }} / {{ u.unitNumber }}</option> }</select></div>
              <div class="field"><label for="na">Gönderilen hesap</label><select id="na" class="select" [(ngModel)]="noticeAccount">@for (a of info()?.accounts ?? []; track a.id) { <option [value]="a.id">{{ a.bankName ?? a.name }}</option> }</select></div>
              <div class="field"><label for="nm">Tutar (₺)</label><input id="nm" class="input num" inputmode="decimal" [(ngModel)]="noticeAmount" placeholder="0,00" /></div>
              <div class="field"><label for="nd">Havale tarihi</label><input id="nd" class="input" type="date" [(ngModel)]="noticeDate" [max]="today" /></div>
            </div>
            <div class="field"><label for="ns">Gönderen adı</label><input id="ns" class="input" [(ngModel)]="noticeSender" /></div>
            <div class="field"><label for="nn">Not <span class="muted font-normal">(isteğe bağlı)</span></label><input id="nn" class="input" [(ngModel)]="noticeNote" maxlength="200" /></div>
            <div class="field"><label for="nf">Dekont <span class="muted font-normal">(PDF ya da fotoğraf, isteğe bağlı)</span></label><input id="nf" type="file" class="input" accept=".pdf,image/*" (change)="receipt = $any($event.target).files?.[0] ?? null" /></div>
            <button class="btn btn-primary" (click)="sendNotice()" [disabled]="busy() || !noticeUnit || !noticeAccount"><svg lucideIcon="send"></svg>Bildirimi gönder</button>
          </div>
        </div>

        <div class="card overflow-hidden">
          <div class="px-5 pt-4 pb-2"><h3>Gönderdiğim bildirimler</h3></div>
          <div class="list">
            @for (n of notices(); track n.id) {
              <div class="list-item">
                <span class="icon-tile m-notice" style="width:2.25rem;height:2.25rem"><svg [lucideIcon]="n.status === 2 ? 'circle-check' : n.status === 3 ? 'circle-x' : 'hourglass'"></svg></span>
                <div class="flex-1 min-w-0"><p class="font-semibold">{{ n.amountMinorUnits | money }} · {{ n.transferDate | trDate }}</p>
                  <p class="text-xs muted">{{ n.blockName }} / {{ n.unitNumber }}@if (n.rejectionReason) { · {{ n.rejectionReason }} }</p></div>
                <span class="chip" [class.chip-warning]="n.status === 1" [class.chip-success]="n.status === 2" [class.chip-danger]="n.status === 3">{{ noticeStatus(n) }}</span>
                @if (n.paymentLedgerEntryId) { <button class="btn btn-ghost btn-sm" (click)="receiptPdf(n)"><svg lucideIcon="file-down"></svg>Makbuz</button> }
              </div>
            } @empty { <p class="px-5 pb-5 muted text-sm">Henüz bildirim göndermediniz.</p> }
          </div>
        </div>
      }

      @if (tab() === 'faturalar') {
        <div class="card overflow-hidden"><div class="list">
          @for (b of bills(); track b.id) {
            <div class="list-item items-start">
              <span class="icon-tile m-finance" style="width:2.25rem;height:2.25rem"><svg lucideIcon="receipt-text"></svg></span>
              <div class="flex-1 min-w-0"><p class="font-semibold">{{ b.title }} · {{ b.amountMinorUnits | money }}</p>
                <p class="text-xs muted">{{ b.category }}@if (b.vendorName) { · {{ b.vendorName }} } · {{ b.expenseDate | trDate }}</p></div>
              @for (f of b.files; track f.id) { <button class="btn btn-ghost btn-sm" (click)="bill(b.id, f.id, f.fileName)"><svg lucideIcon="file-down"></svg>{{ f.contentType === 'application/pdf' ? 'PDF' : 'Görsel' }}</button> }
            </div>
          }
        </div></div>
      }

      @if (tab() === 'gecmis') {
        <div class="card overflow-hidden">
          <div class="px-5 pt-4 pb-2 row justify-between"><h3>Ödemelerim</h3><span class="muted text-sm">Makbuzlarınızı buradan indirin</span></div>
          <div class="list">
            @for (p of payments(); track p.id) {
              <div class="list-item items-start">
                <span class="icon-tile m-payment" style="width:2.25rem;height:2.25rem"><svg [lucideIcon]="p.method === 4 ? 'credit-card' : p.method === 1 ? 'banknote' : 'landmark'"></svg></span>
                <div class="flex-1 min-w-0">
                  <p class="font-semibold">{{ p.amountMinorUnits | money }} · {{ p.date | trDate }}</p>
                  <p class="text-xs muted">{{ methodText(p.method) }} · {{ p.unit }}@if (p.receiptNumber) { · Makbuz {{ p.receiptNumber }} }</p>
                  @for (l of p.lines; track $index) { <p class="text-xs text-2">{{ l.description }} · {{ l.period | period }}: {{ l.amountMinorUnits | money }}</p> }
                </div>
                @if (p.reversed) { <span class="chip chip-danger">İptal edildi</span> }
                @else {
                  @if (p.hasReceiptFile) { <button class="btn btn-ghost btn-sm" (click)="myDekont(p.id)"><svg lucideIcon="file-text"></svg>Dekont</button> }
                  @if (p.receiptNumber) { <button class="btn btn-ghost btn-sm" (click)="myReceipt(p.id, p.receiptNumber)"><svg lucideIcon="file-down"></svg>Makbuz</button> }
                }
              </div>
            } @empty { <p class="px-5 pb-5 muted text-sm">Henüz ödemeniz yok.</p> }
          </div>
        </div>
        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>Borç</th><th>Dönem</th><th>Son ödeme</th><th class="right">Tutar</th><th class="right">Ödenen</th><th>Durum</th></tr></thead>
            <tbody>
              @for (c of history(); track c.id) {
                <tr><td><span class="row gap-2"><span class="size-2.5 rounded-full" [style.background]="c.chargeTypeColor"></span>{{ c.description }}</span></td>
                  <td>{{ c.period | period }}</td><td>{{ c.dueDate | trDate }}</td><td class="right num">{{ c.amountMinorUnits | money }}</td><td class="right num">{{ c.paidMinorUnits | money }}</td>
                  <td><span class="chip" [class.chip-success]="c.status === 3" [class.chip-warning]="c.status === 2" [class.chip-danger]="c.status === 1 && late(c) > 0">{{ statusText(c) }}</span></td></tr>
              } @empty { <tr><td colspan="6" class="muted">Kayıt yok.</td></tr> }
            </tbody>
          </table>
        </div>
      }
    </div>
  `
})
export class PaymentsPage {
  private readonly api = inject(ApiService);
  private readonly session = inject(SessionService);
  private readonly toast = inject(ToastService);
  readonly sekme = input<string>();
  readonly tab = signal<'borclar' | 'havale' | 'gecmis' | 'faturalar'>('borclar');
  readonly accounts = signal<UnitAccount[]>([]);
  readonly info = signal<PaymentInfo | null>(null);
  readonly notices = signal<PaymentNotice[]>([]);
  readonly payments = signal<MyPayment[]>([]);
  readonly bills = signal<SharedInvoice[]>([]);
  readonly loaded = signal(false);
  readonly busy = signal(false);
  readonly selected = signal<Set<string>>(new Set());
  readonly today = todayIso();
  noticeUnit = ''; noticeAccount = ''; noticeAmount = ''; noticeDate = todayIso(); noticeSender = this.session.profile()?.fullName ?? ''; noticeNote = '';
  receipt: File | null = null;

  readonly all = computed(() => this.accounts().flatMap(a => a.charges));
  readonly open = computed(() => this.all().filter(c => c.status === ChargeStatus.Open || c.status === ChargeStatus.PartiallyPaid));
  readonly history = computed(() => [...this.all()].sort((a, b) => b.dueDate.localeCompare(a.dueDate)));
  readonly selectedCharges = computed(() => this.open().filter(c => this.selected().has(c.id)));
  readonly selectedTotal = computed(() => this.selectedCharges().reduce((s, c) => s + c.remainingMinorUnits, 0));
  readonly mixedUnits = computed(() => new Set(this.selectedCharges().map(c => c.unitId)).size > 1);

  constructor() {
    effect(() => { const s = this.sekme(); if (s === 'havale' || s === 'gecmis') this.tab.set(s); });
    effect(() => { if (this.session.propertyId()) this.load(); });
  }

  load(): void {
    this.api.myCharges().subscribe({ next: a => {
      this.accounts.set(a); this.loaded.set(true);
      this.selected.set(new Set(this.open().filter(c => this.late(c) >= -10).map(c => c.id)));
    }, error: () => this.loaded.set(true) });
    this.api.paymentInfo().subscribe(i => { this.info.set(i); this.noticeUnit ||= i.units[0]?.unitId ?? ''; this.noticeAccount ||= i.accounts[0]?.id ?? ''; });
    this.api.notices().subscribe(n => this.notices.set(n));
    this.api.myPayments().subscribe(p => this.payments.set(p));
    this.api.sharedInvoices().subscribe({ next: b => this.bills.set(b), error: () => this.bills.set([]) });
  }

  myDekont(id: string): void {
    this.api.download(this.api.myPaymentReceiptUrl(id)).subscribe({ next: b => saveBlob(b, `dekont${b.type === 'application/pdf' ? '.pdf' : '.jpg'}`), error: e => this.toast.error(errorText(e)) });
  }
  bill(expenseId: string, fileId: string, name: string): void {
    this.api.download(this.api.sharedInvoiceFileUrl(expenseId, fileId)).subscribe({ next: b => saveBlob(b, name), error: e => this.toast.error(errorText(e)) });
  }
  methodText(m?: number | null): string { return m === 1 ? 'Elden' : m === 4 ? 'Kart' : m === 2 || m === 3 ? 'Havale' : 'Ödeme'; }
  myReceipt(id: string, no: string): void {
    this.api.download(this.api.myReceiptUrl(id)).subscribe({ next: b => saveBlob(b, `makbuz-${no}.pdf`), error: e => this.toast.error(errorText(e)) });
  }

  openOf(a: UnitAccount): Charge[] { return a.charges.filter(c => c.status === ChargeStatus.Open || c.status === ChargeStatus.PartiallyPaid).sort((x, y) => x.dueDate.localeCompare(y.dueDate)); }
  unitLabel(a: UnitAccount): string { const c = a.charges[0]; const u = this.info()?.units.find(x => x.unitId === a.unitId); return u ? `${u.blockName} / ${u.unitNumber}` : c ? `${c.blockName} / ${c.unitNumber}` : 'Daire'; }
  late(c: Charge): number { return -daysUntil(c.dueDate); }
  toggle(c: Charge): void { this.selected.update(s => { const n = new Set(s); n.has(c.id) ? n.delete(c.id) : n.add(c.id); return n; }); }
  fmt(v: number): string { return money(v, false); }
  iban(v: string): string { return formatIban(v); }
  statusText(c: Charge): string { return c.status === ChargeStatus.Open && this.late(c) > 0 ? 'Gecikmiş' : CHARGE_STATUS_LABEL[c.status]; }
  noticeStatus(n: PaymentNotice): string { return n.status === PaymentNoticeStatus.Pending ? 'Onay bekliyor' : n.status === PaymentNoticeStatus.Approved ? `Onaylandı${n.receiptNumber ? ' · ' + n.receiptNumber : ''}` : 'Onaylanmadı'; }

  copy(text: string): void { navigator.clipboard?.writeText(text.replace(/\s/g, '')).then(() => this.toast.success('Kopyalandı.')); }

  payByCard(): void {
    const charges = this.selectedCharges();
    this.busy.set(true);
    this.api.startCard(charges[0].unitId, charges.map(c => c.id)).subscribe({
      next: r => { if (r.commissionMinorUnits > 0) this.toast.info(`Kart komisyonu ${money(r.commissionMinorUnits)} eklendi.`); location.assign(r.checkoutUrl); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  sendNotice(): void {
    const amount = parseMoney(this.noticeAmount);
    if (!amount) { this.toast.error('Tutarı yazın.'); return; }
    if (!this.noticeSender.trim()) { this.toast.error('Gönderen adını yazın.'); return; }
    this.busy.set(true);
    const unitCharges = this.selectedCharges().filter(c => c.unitId === this.noticeUnit).map(c => c.id);
    this.api.createNotice({ unitId: this.noticeUnit, financialAccountId: this.noticeAccount, amountMinorUnits: amount, transferDate: this.noticeDate,
      senderName: this.noticeSender.trim(), note: this.noticeNote.trim() || null, chargeIds: unitCharges.length ? unitCharges : null }).subscribe({
      next: n => {
        const done = () => { this.busy.set(false); this.toast.success('Bildiriminiz yönetime iletildi.'); this.noticeAmount = ''; this.noticeNote = ''; this.receipt = null; this.load(); };
        if (this.receipt) this.api.uploadNoticeReceipt(n.id, this.receipt).subscribe({ next: done, error: e => { done(); this.toast.error(errorText(e, 'Dekont yüklenemedi.')); } });
        else done();
      },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  receiptPdf(n: PaymentNotice): void {
    this.api.download(this.api.myReceiptUrl(n.paymentLedgerEntryId!)).subscribe({ next: b => saveBlob(b, `makbuz-${n.receiptNumber ?? n.id}.pdf`), error: e => this.toast.error(errorText(e)) });
  }
}
