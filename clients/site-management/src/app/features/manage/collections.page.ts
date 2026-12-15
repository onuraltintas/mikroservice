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
import { QuickCollectService, defaultPaymentAccount } from './quick-collect';

@Component({
  selector: 'app-collections',
  imports: [FormsModule, LucideDynamicIcon, PageHeaderComponent, ModalComponent, MoneyPipe, TrDatePipe],
  template: `
    <div class="page">
      <app-page-header title="Tahsilat" subtitle="Elden ya da havaleyle gelen ödemeyi girin; borçlara sırayla mahsup edilir ve makbuz kesilir" icon="hand-coins" module="m-payment">
        @if (session.isManager()) {
          <button type="button" class="btn btn-secondary" (click)="openRemind()"><svg lucideIcon="bell-ring"></svg>Borçlulara hatırlat</button>
          <button type="button" class="btn btn-secondary" (click)="runLateFees()"><svg lucideIcon="percent"></svg>Gecikme tazminatını işlet</button>
        }
      </app-page-header>

      <div class="grid gap-4 md:grid-cols-[19rem_1fr] xl:grid-cols-[22rem_1fr]">
        <!-- Unit picker -->
        <div class="card overflow-hidden self-start">
          <div class="p-3 stack gap-2">
            <div>
              <label class="sr-only" for="us">Daire ara</label>
              <input id="us" class="input" [ngModel]="q()" (ngModelChange)="q.set($event)" placeholder="Daire ya da kişi ara" />
            </div>
            <div class="segmented w-full" role="group" aria-label="Daire filtresi">
              <button type="button" class="flex-1 max-md:min-h-[44px]" [class.active]="filter() === 'debtors'" (click)="filter.set('debtors')">Borçlular</button>
              <button type="button" class="flex-1 max-md:min-h-[44px]" [class.active]="filter() === 'all'" (click)="filter.set('all')">Tümü</button>
            </div>
            <p class="text-xs muted num font-semibold px-0.5">{{ debtorRows().length }} borçlu · {{ debtorTotal() | money }}</p>
          </div>
          <div class="list max-h-[60vh] overflow-y-auto">
            @for (u of unitList(); track u.id) {
              <div class="list-item !p-0 gap-0" [style.background]="unit()?.id === u.id ? 'var(--c-brand-tint)' : null">
                <button type="button" class="flex-1 min-w-0 flex items-center gap-3 px-4 py-3 text-left bg-transparent border-0 cursor-pointer"
                        (click)="pick(u)" [attr.aria-current]="unit()?.id === u.id ? 'true' : null">
                  <span class="flex-1 min-w-0"><span class="block font-semibold truncate">{{ u.blockName }} / {{ u.unitNumber }}</span><span class="block text-xs muted truncate">{{ resident(u) }}</span></span>
                  @if (balance(u.id); as b) {
                    @if (b.balanceMinorUnits > 0) { <span class="num text-sm font-bold shrink-0" [style.color]="b.maxOverdueDays > 0 ? 'var(--c-danger)' : null">{{ b.balanceMinorUnits | money }}</span> }
                  }
                </button>
                @if (session.isManager() && (balance(u.id)?.balanceMinorUnits ?? 0) > 0) {
                  <button type="button"
                          class="btn btn-ghost btn-icon btn-sm max-md:min-h-[44px] max-md:w-[44px] mr-2 shrink-0"
                          (click)="quickCollectUnit(u, $event)"
                          [disabled]="quickCollect.busy() === u.id"
                          title="Tamamını tahsil et"
                          aria-label="Tamamını tahsil et">
                    <svg lucideIcon="check-check"></svg>
                  </button>
                }
              </div>
            } @empty {
              <p class="px-4 py-6 text-center text-sm muted">{{ q() ? 'Eşleşen daire yok.' : filter() === 'debtors' ? 'Açık borç yok.' : 'Daire yok.' }}</p>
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
              @if (session.isManager()) { <button type="button" class="btn btn-primary" (click)="openPay()"><svg lucideIcon="plus"></svg>Tahsilat gir</button> }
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
            <div class="row px-5 pt-4 pb-2"><h3 class="flex-1">Son tahsilatlar</h3><button type="button" class="btn btn-ghost btn-sm" (click)="paymentsExcel()"><svg lucideIcon="file-spreadsheet"></svg>Tümü (Excel)</button></div>
            <div class="list">
              @for (p of payments(); track p.id) {
                <div class="list-item" [style.opacity]="p.isReversed ? .55 : 1">
                  <span class="icon-tile m-payment" style="width:2.25rem;height:2.25rem"><svg lucideIcon="receipt"></svg></span>
                  <div class="flex-1 min-w-0"><p class="font-semibold">{{ p.blockName }} / {{ p.unitNumber }} · {{ method(p.paymentMethod) }}</p>
                    <p class="text-xs muted truncate">{{ p.entryDate | trDate }} · {{ p.receiptNumber ?? '' }} · {{ p.description }}</p></div>
                  @if (p.isReversed) { <span class="chip chip-danger">İptal</span> }
                  <span class="num font-bold">{{ p.amountMinorUnits | money }}</span>
                  <button type="button" class="btn btn-ghost btn-sm max-md:min-h-[44px]" (click)="receipt(p.id, p.receiptNumber)" aria-label="Makbuzu indir"><svg lucideIcon="file-down"></svg></button>
                  @if (session.isManager() && !p.isReversed && p.paymentMethod !== 4) {
                    <label class="btn btn-ghost btn-sm max-md:min-h-[44px]" title="Dekont ekle (PDF ya da fotoğraf)" aria-label="Dekont ekle"><svg lucideIcon="paperclip"></svg><input type="file" accept="application/pdf,image/jpeg,image/png" class="sr-only" (change)="attachDekont(p.id, $event)" /></label>
                  }
                  <button type="button" class="btn btn-ghost btn-sm max-md:min-h-[44px]" (click)="dekont(p.id)" title="Dekontu aç" aria-label="Dekontu aç"><svg lucideIcon="file-text"></svg></button>
                  @if (session.isManager() && !p.isReversed) { <button type="button" class="btn btn-ghost btn-sm max-md:min-h-[44px]" (click)="reverse(p)" aria-label="Tahsilatı iptal et"><svg lucideIcon="rotate-ccw"></svg></button> }
                </div>
              } @empty { <p class="px-5 pb-5 muted text-sm">Henüz tahsilat yok.</p> }
            </div>
          </div>
        </div>
      </div>
    </div>

    <!-- Record payment modal -->
    <app-modal [open]="payOpen()" title="Tahsilat gir" [subtitle]="unit() ? unit()!.blockName + ' / ' + unit()!.unitNumber : null" (closed)="payOpen.set(false)">
      @if (result(); as r) {
        <div class="text-center stack items-center">
          <span class="icon-tile m-finance" style="width:4rem;height:4rem;border-radius:20px;animation:pop var(--d-slow) var(--ease)"><svg lucideIcon="circle-check"></svg></span>
          <h2>Tahsilat kaydedildi</h2><p class="muted">Makbuz no <strong>{{ r.receiptNumber }}</strong> · {{ r.allocations.length }} borca mahsup edildi
            @if (r.creditMinorUnits > 0) { · {{ r.creditMinorUnits | money }} avans } </p>
          @if (autoReceipt()) { <p class="hint">Elden ödeme: makbuz PDF'i kendiliğinden indirildi. Gerekirse aşağıdan yeniden indirin.</p> }
          <div class="row flex-wrap justify-center"><button type="button" class="btn btn-secondary" (click)="receipt(r.ledgerEntryId, r.receiptNumber)"><svg lucideIcon="file-down"></svg>Makbuz PDF</button>
            <label class="btn btn-secondary"><svg lucideIcon="paperclip"></svg>Dekont ekle<input type="file" accept="application/pdf,image/jpeg,image/png" class="sr-only" (change)="attachDekont(r.ledgerEntryId, $event)" /></label>
            <button type="button" class="btn btn-primary" (click)="payOpen.set(false)">Tamam</button></div>
        </div>
      } @else {
        <div class="stack">
          <div class="segmented self-start">@for (m of [1, 2]; track m) { <button type="button" class="max-md:min-h-[44px]" [class.active]="payMethod === m" (click)="payMethod = m">{{ method(m) }}</button> }</div>
          @if (openCharges().length > 0) {
            <div class="field">
              <span class="label">Kapatılacak borçlar <span class="muted font-normal">(isteğe bağlı)</span></span>
              <div class="list max-h-48 overflow-y-auto rounded-[var(--r-md)] border border-[var(--c-border)]">
                @for (c of openCharges(); track c.id) {
                  <label class="list-item cursor-pointer py-2.5 max-md:min-h-[44px]">
                    <input type="checkbox" class="size-5 accent-[var(--c-brand)] shrink-0" [checked]="selectedChargeIds().has(c.id)" (change)="toggleCharge(c.id)" [attr.aria-label]="c.description" />
                    <span class="flex-1 min-w-0">
                      <span class="block text-sm font-semibold truncate">{{ c.description }}</span>
                      <span class="block text-xs muted" [style.color]="daysUntil(c.dueDate) < 0 ? 'var(--c-danger)' : null">Son ödeme: {{ c.dueDate | trDate }}</span>
                    </span>
                    <span class="num text-sm font-bold shrink-0">{{ c.remainingMinorUnits | money }}</span>
                  </label>
                }
              </div>
              @if (selectedChargeIds().size === 0) {
                <p class="hint">Hiçbiri seçilmezse en eski borçtan başlayarak kapanır; artan tutar avans olarak kalır.</p>
              } @else {
                <p class="hint">Seçilen {{ selectedChargeIds().size }} borç vade sırasıyla önce kapanır; kalan tutar en eski borca, fazlası avansa işlenir.</p>
              }
            </div>
          }
          <div class="grid sm:grid-cols-2 gap-3">
            <div class="field"><label for="pa">Tutar (₺)</label><input id="pa" class="input num" inputmode="decimal" [(ngModel)]="payAmount" /></div>
            <div class="field"><label for="pd">Tarih</label><input id="pd" class="input" type="date" [(ngModel)]="payDate" [max]="today" /></div>
            <div class="field sm:col-span-2"><label for="pacc">Hesap</label><select id="pacc" class="select" [(ngModel)]="payAccount">@for (a of accounts(); track a.id) { <option [value]="a.id">{{ a.name }}{{ a.iban ? ' · ' + a.iban.slice(-4) : '' }}</option> }</select></div>
            <div class="field sm:col-span-2"><label for="pdesc">Açıklama</label><input id="pdesc" class="input" [(ngModel)]="payDesc" placeholder="Tahsilat" maxlength="200" /></div>
          </div>
          @if (openCharges().length === 0) {
            <p class="hint">Tutar önce gecikme tazminatına (ayara göre), sonra en eski borca mahsup edilir; artan tutar avans olarak kalır ve yeni borçlardan düşülür.</p>
          }
          <div class="row justify-end"><button type="button" class="btn btn-secondary" (click)="payOpen.set(false)">Vazgeç</button><button type="button" class="btn btn-primary" (click)="pay()" [disabled]="busy()"><svg lucideIcon="check"></svg>Kaydet</button></div>
        </div>
      }
    </app-modal>

    <!-- Debt reminders modal -->
    <app-modal [open]="remindOpen()" title="Borçlulara hatırlat" [subtitle]="debtorRows().length ? debtorRows().length + ' borçlu daire' : null" (closed)="remindOpen.set(false)">
      @if (debtorRows().length === 0) {
        <div class="stack">
          <p class="muted">Açık borcu olan daire yok.</p>
          <div class="row justify-end"><button type="button" class="btn btn-primary" (click)="remindOpen.set(false)">Tamam</button></div>
        </div>
      } @else {
        <div class="stack">
          <div class="field">
            <div class="row">
              <span class="label flex-1">Daireler ({{ remindUnitIds().size }}/{{ debtorRows().length }})</span>
              <button type="button" class="btn btn-ghost btn-sm max-md:min-h-[44px]" (click)="selectAllDebtors()">Tümünü seç</button>
              <button type="button" class="btn btn-ghost btn-sm max-md:min-h-[44px]" (click)="clearAllDebtors()">Hiçbiri</button>
            </div>
            <div class="list max-h-56 overflow-y-auto rounded-[var(--r-md)] border border-[var(--c-border)]">
              @for (d of debtorRows(); track d.unitId) {
                <label class="list-item cursor-pointer py-2.5 max-md:min-h-[44px]">
                  <input type="checkbox" class="size-5 accent-[var(--c-brand)] shrink-0" [checked]="remindUnitIds().has(d.unitId)" (change)="toggleRemindUnit(d.unitId)" [attr.aria-label]="d.blockName + ' / ' + d.unitNumber" />
                  <span class="flex-1 min-w-0">
                    <span class="block text-sm font-semibold truncate">{{ d.blockName }} / {{ d.unitNumber }}</span>
                    <span class="block text-xs muted truncate">
                      {{ d.primaryResidentName ?? 'Boş daire' }}
                      @if (d.maxOverdueDays > 0) { · <span class="font-semibold" style="color:var(--c-danger)">{{ d.maxOverdueDays }} gün gecikti</span> }
                    </span>
                  </span>
                  <span class="num text-sm font-bold shrink-0" [style.color]="d.maxOverdueDays > 0 ? 'var(--c-danger)' : null">{{ d.balanceMinorUnits | money }}</span>
                </label>
              }
            </div>
          </div>

          <div class="field">
            <span class="label">Kanallar</span>
            <div class="row">
              <label class="check max-md:min-h-[44px]"><input type="checkbox" [(ngModel)]="remindPush" /><span>Uygulama bildirimi</span></label>
              <label class="check max-md:min-h-[44px]"><input type="checkbox" [(ngModel)]="remindEmail" /><span>E-posta</span></label>
              <label class="check max-md:min-h-[44px]"><input type="checkbox" [(ngModel)]="remindSms" /><span>SMS</span></label>
            </div>
            <p class="hint">Site SMS hakkı açıksa gönderilir. Uygulama hesabı olmayan sakinlere kişisel ödeme bağlantısı e-posta/SMS ile gider.</p>
          </div>

          <div class="field">
            <label for="rnote">Not <span class="muted font-normal">(isteğe bağlı)</span></label>
            <textarea id="rnote" class="textarea" rows="3" [(ngModel)]="remindNote" maxlength="300" placeholder="Ör. Ay sonuna kadar ödeme yapmanızı rica ederiz."></textarea>
            <span class="hint text-right">{{ remindNote.length }}/300</span>
          </div>

          <div class="row justify-end">
            <button type="button" class="btn btn-secondary" (click)="remindOpen.set(false)">Vazgeç</button>
            <button type="button" class="btn btn-primary" (click)="sendReminders()" [disabled]="remindBusy() || remindUnitIds().size === 0 || (!remindPush && !remindEmail && !remindSms)">
              <svg lucideIcon="send"></svg>Gönder
            </button>
          </div>
        </div>
      }
    </app-modal>
  `
})
export class CollectionsPage {
  readonly session = inject(SessionService);
  readonly quickCollect = inject(QuickCollectService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  readonly yeni = input<string>();
  readonly daire = input<string>();
  readonly hatirlat = input<string>();
  readonly daysUntil = daysUntil;
  readonly today = todayIso();
  readonly structure = signal<Structure | null>(null);
  readonly aging = signal<AgingRow[]>([]);
  readonly agingLoaded = signal(false);
  readonly accounts = signal<Account[]>([]);
  readonly payments = signal<LedgerRow[]>([]);
  readonly unit = signal<Unit | null>(null);
  readonly account = signal<UnitAccount | null>(null);
  readonly q = signal('');
  readonly filter = signal<'debtors' | 'all'>('debtors');
  readonly payOpen = signal(false);
  readonly selectedChargeIds = signal<Set<string>>(new Set());
  readonly result = signal<PaymentResult | null>(null);
  readonly busy = signal(false);
  readonly remindOpen = signal(false);
  readonly remindBusy = signal(false);
  readonly remindUnitIds = signal<Set<string>>(new Set());
  payMethod = 1; payAmount = ''; payDate = todayIso(); payAccount = ''; payDesc = '';
  remindPush = true; remindEmail = true; remindSms = false; remindNote = '';
  private hatirlatOpened = false;

  readonly units = computed(() => (this.structure()?.blocks ?? []).flatMap(b => b.units));
  readonly debtorRows = computed(() =>
    this.aging().filter(a => a.balanceMinorUnits > 0).sort((a, b) => b.balanceMinorUnits - a.balanceMinorUnits)
  );
  readonly debtorTotal = computed(() => this.debtorRows().reduce((s, a) => s + a.balanceMinorUnits, 0));
  readonly unitList = computed(() => {
    const q = this.q().toLocaleLowerCase('tr');
    const onlyDebtors = this.filter() === 'debtors';
    return this.units()
      .filter(u => !onlyDebtors || (this.balance(u.id)?.balanceMinorUnits ?? 0) > 0)
      .filter(u => !q || `${u.blockName} ${u.unitNumber} ${this.resident(u)}`.toLocaleLowerCase('tr').includes(q))
      .sort((a, b) => (this.balance(b.id)?.balanceMinorUnits ?? 0) - (this.balance(a.id)?.balanceMinorUnits ?? 0));
  });
  readonly openCharges = computed(() => (this.account()?.charges ?? []).filter(c => c.status === ChargeStatus.Open || c.status === ChargeStatus.PartiallyPaid).sort((a, b) => a.dueDate.localeCompare(b.dueDate)));

  constructor() {
    effect(() => { if (this.session.propertyId()) { this.hatirlatOpened = false; this.load(); } });
    // Deep-link ?daire=<unitId>: select the unit once structure is loaded.
    effect(() => {
      const targetId = this.daire();
      const allUnits = this.units();
      if (!targetId || allUnits.length === 0) return;
      if (this.agingLoaded() && (this.balance(targetId)?.balanceMinorUnits ?? 0) <= 0) this.filter.set('all');
      if (this.unit()?.id === targetId) return;
      const found = allUnits.find(u => u.id === targetId);
      if (found) this.pick(found);
    });
    // Deep-link ?hatirlat=1: open the debt reminder modal once aging data is ready.
    effect(() => {
      if (this.hatirlat() === '1' && this.session.isManager() && this.agingLoaded() && !this.hatirlatOpened) {
        this.hatirlatOpened = true;
        this.openRemind();
      }
    });
  }

  load(): void {
    this.agingLoaded.set(false);
    this.api.structure().subscribe(s => { this.structure.set(s); if (this.yeni() && !this.unit() && this.units()[0]) { /* wait for pick */ } });
    this.api.aging().subscribe({ next: a => { this.aging.set(a); this.agingLoaded.set(true); }, error: () => this.agingLoaded.set(true) });
    this.api.accounts().subscribe(a => {
      const active = a.filter(x => x.isActive);
      this.accounts.set(active);
      if (!this.payAccount || !active.some(x => x.id === this.payAccount)) {
        this.payAccount = defaultPaymentAccount(active)?.id ?? '';
      }
    });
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

  async quickCollectUnit(u: Unit, ev: Event): Promise<void> {
    ev.stopPropagation();
    const ok = await this.quickCollect.collect(
      { id: u.id, label: `${u.blockName} / ${u.unitNumber}`, balance: this.balance(u.id)?.balanceMinorUnits },
      this.accounts()
    );
    if (!ok) return;
    this.api.aging().subscribe(a => this.aging.set(a));
    this.loadPayments();
    if (this.unit()) this.pick(this.unit()!);
  }

  openPay(): void {
    this.result.set(null);
    this.selectedChargeIds.set(new Set());
    this.payAmount = money(this.account()?.openMinorUnits ?? 0, false);
    this.payAccount ||= defaultPaymentAccount(this.accounts())?.id ?? '';
    this.payDesc = ''; this.payDate = todayIso();
    this.payOpen.set(true);
  }

  toggleCharge(chargeId: string): void {
    const next = new Set(this.selectedChargeIds());
    next.has(chargeId) ? next.delete(chargeId) : next.add(chargeId);
    this.selectedChargeIds.set(next);
    if (next.size > 0) {
      const sum = this.openCharges().filter(c => next.has(c.id)).reduce((s, c) => s + c.remainingMinorUnits, 0);
      this.payAmount = money(sum, false);
    } else {
      this.payAmount = money(this.account()?.openMinorUnits ?? 0, false);
    }
  }

  readonly autoReceipt = signal(false);

  pay(): void {
    const amount = parseMoney(this.payAmount);
    if (!amount) { this.toast.error('Tutarı yazın.'); return; }
    if (!this.payAccount) { this.toast.error('Hesap seçin (Site ayarları → Hesaplar).'); return; }
    this.busy.set(true);
    const method = this.payMethod;
    // Send checked charges in due-date order (openCharges is already sorted by dueDate).
    const chargeIds = this.openCharges().filter(c => this.selectedChargeIds().has(c.id)).map(c => c.id);
    this.api.recordPayment({
      unitId: this.unit()!.id, financialAccountId: this.payAccount, paymentMethod: this.payMethod, amountMinorUnits: amount,
      paymentDate: this.payDate, description: this.payDesc.trim() || null,
      ...(chargeIds.length ? { chargeIds } : {})
    }).subscribe({
      next: r => {
        this.busy.set(false); this.result.set(r); this.pick(this.unit()!); this.loadPayments(); this.api.aging().subscribe(a => this.aging.set(a));
        // 14.12.2026: a cash payment hands the resident a receipt at once; a transfer's receipt stays one click away.
        this.autoReceipt.set(method === 1);
        if (method === 1 && r.receiptNumber) this.receipt(r.ledgerEntryId, r.receiptNumber);
      },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  openRemind(): void {
    this.remindUnitIds.set(new Set(this.debtorRows().filter(d => d.maxOverdueDays > 0).map(d => d.unitId)));
    this.remindPush = true;
    this.remindEmail = true;
    this.remindSms = false;
    this.remindNote = '';
    this.remindOpen.set(true);
  }

  toggleRemindUnit(unitId: string): void {
    this.remindUnitIds.update(s => { const n = new Set(s); n.has(unitId) ? n.delete(unitId) : n.add(unitId); return n; });
  }
  selectAllDebtors(): void { this.remindUnitIds.set(new Set(this.debtorRows().map(d => d.unitId))); }
  clearAllDebtors(): void { this.remindUnitIds.set(new Set()); }

  async sendReminders(): Promise<void> {
    const unitIds = [...this.remindUnitIds()];
    if (unitIds.length === 0) { this.toast.error('En az bir daire seçin.'); return; }
    if (!this.remindPush && !this.remindEmail && !this.remindSms) { this.toast.error('En az bir kanal seçin.'); return; }
    const { ok } = await this.confirm.ask({
      title: 'Borç hatırlatması gönder',
      text: `${unitIds.length} daireye hatırlatma gönderilsin mi?`,
      confirmText: 'Gönder'
    });
    if (!ok) return;
    const smsRequested = this.remindSms;
    this.remindBusy.set(true);
    this.api.sendDebtReminders({
      unitIds,
      push: this.remindPush,
      email: this.remindEmail,
      sms: smsRequested,
      note: this.remindNote.trim() || null
    }).subscribe({
      next: r => {
        this.remindBusy.set(false);
        this.remindOpen.set(false);
        let msg = `${r.people} kişiye gönderildi`;
        if (r.unreachable > 0) msg += ` · ${r.unreachable} kişiye ulaşılamadı (hesabı, e-postası ya da telefonu yok)`;
        if (smsRequested && !r.smsAllowed) msg += ' · SMS kapalı';
        this.toast.success(msg);
      },
      error: e => { this.remindBusy.set(false); this.toast.error(errorText(e)); }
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
    this.api.reversePayment(p.id, r.reason).subscribe({ next: () => { this.toast.success('Tahsilat iptal edildi.'); this.loadPayments(); this.api.aging().subscribe(a => this.aging.set(a)); if (this.unit()) this.pick(this.unit()!); }, error: e => this.toast.error(errorText(e)) });
  }

  runLateFees(): void {
    this.api.runLateFees().subscribe({ next: r => this.toast.success(r.chargesCreated ? `${r.chargesCreated} gecikme tazminatı yazıldı (${money(r.totalMinorUnits)}).` : 'Yazılacak gecikme tazminatı yok (ayarlardan açık olmalı).'), error: e => this.toast.error(errorText(e)) });
  }
}
