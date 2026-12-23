import { Component, computed, effect, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { Account, Charge, ChargeStatus, UnitBalance, UnitPayment } from '../../core/models';
import { money, parseMoney, saveBlob, todayIso } from '../../core/format';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { ConfirmService } from '../../ui/confirm.service';
import { EmptyStateComponent } from '../../ui/empty-state.component';
import { ModalComponent } from '../../ui/modal.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { MoneyPipe, TrDatePipe } from '../../ui/pipes';
import { StatCardComponent } from '../../ui/stat-card.component';
import { DebtorFilesComponent } from './debtor-files.component';

type Filter = 'all' | 'debt' | 'credit' | 'zero';

/** A line of the re-allocation form: one of the unit's charges and how much of this payment goes to it. */
interface SplitLine { charge: Charge; mine: number; max: number; amount: string; }

/**
 * 16.12.2026: every unit's balance on one page: open and overdue debt, advance (overpayment) and net. A unit opens with its open
 * charges and its payments; an advance can be applied to the debts or refunded, and a payment can be moved to other charges.
 */
@Component({
  selector: 'app-balances',
  imports: [FormsModule, RouterLink, LucideDynamicIcon, PageHeaderComponent, EmptyStateComponent, ModalComponent, StatCardComponent, MoneyPipe, TrDatePipe, DebtorFilesComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page">
      <app-page-header title="Daire bakiyeleri" subtitle="Her dairenin açık borcu, gecikmişi ve avansı (fazla ödemesi) tek listede" icon="scale" module="m-payment">
        <button class="btn btn-secondary" (click)="files.openAll()"><svg lucideIcon="file-down"></svg>Borç dosyaları</button>
        <button class="btn btn-secondary" (click)="excel()"><svg lucideIcon="file-spreadsheet"></svg>Excel</button>
      </app-page-header>

      <section class="grid grid-cols-2 lg:grid-cols-4 gap-3 sm:gap-4">
        <app-stat label="Toplam açık borç" [value]="fmt(totals().open)" [hint]="totals().debtors + ' daire'" icon="receipt-text" module="m-finance" />
        <app-stat label="Gecikmiş" [value]="fmt(totals().overdue)" icon="hourglass" module="m-ticket" [tone]="totals().overdue > 0 ? 'danger' : null" />
        <app-stat label="Toplam avans" [value]="fmt(totals().credit)" [hint]="totals().creditors + ' daire'" icon="piggy-bank" module="m-payment" [tone]="totals().credit > 0 ? 'success' : null" />
        <app-stat label="Net alacak" [value]="fmt(totals().open - totals().credit)" icon="scale" module="m-report" />
      </section>

      <div class="card card-pad row items-end gap-3">
        <div class="segmented" role="group" aria-label="Süzgeç">
          @for (f of filters; track f.key) {
            <button [class.active]="filter() === f.key" (click)="filter.set(f.key)" [attr.aria-pressed]="filter() === f.key">{{ f.label }} <span class="num muted">{{ count(f.key) }}</span></button>
          }
        </div>
        <span class="spacer"></span>
        <div class="field min-w-[14rem]"><label for="bq">Ara</label>
          <input id="bq" class="input" type="search" [ngModel]="q()" (ngModelChange)="q.set($event)" placeholder="Daire ya da sakin adı" /></div>
      </div>

      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>Daire</th><th>Sakin</th><th class="right">Açık borç</th><th class="right">Gecikmiş</th><th class="right">Avans</th><th class="right">Net</th><th></th></tr></thead>
          <tbody>
            @if (!loaded()) { <tr><td colspan="7"><div class="skeleton h-24"></div></td></tr> }
            @for (r of rows(); track r.unitId) {
              <tr class="cursor-pointer hover:bg-[var(--c-surface-2)]" (click)="openUnit(r)">
                <td class="whitespace-nowrap font-semibold">{{ label(r) }}</td>
                <td class="max-w-56"><span class="block truncate" [title]="r.residentName ?? ''">{{ r.residentName ?? 'Boş daire' }}</span></td>
                <td class="right num">@if (r.openMinorUnits) { {{ r.openMinorUnits | money }} <span class="block text-xs muted">{{ r.openChargeCount }} kalem</span> } @else { <span class="muted">—</span> }</td>
                <td class="right num" [style.color]="r.overdueMinorUnits ? 'var(--c-danger)' : null">@if (r.overdueMinorUnits) { {{ r.overdueMinorUnits | money }} } @else { <span class="muted">—</span> }</td>
                <td class="right num" [style.color]="r.creditMinorUnits ? 'var(--c-success)' : null">@if (r.creditMinorUnits) { {{ r.creditMinorUnits | money }} } @else { <span class="muted">—</span> }</td>
                <td class="right num font-bold">{{ r.netMinorUnits | money }}</td>
                <td class="right whitespace-nowrap">
                  @if (r.openMinorUnits > 0) { <button class="btn btn-ghost btn-sm" (click)="$event.stopPropagation(); files.forUnit(r.unitId)" title="Borç dosyasını indir (Excel)" [attr.aria-label]="label(r) + ' borç dosyasını indir'"><svg lucideIcon="file-spreadsheet"></svg></button> }
                  <button class="btn btn-ghost btn-sm" (click)="$event.stopPropagation(); openUnit(r)" [attr.aria-label]="label(r) + ' ayrıntısı'"><svg lucideIcon="chevron-right"></svg></button></td>
              </tr>
            } @empty {
              @if (loaded()) { <tr><td colspan="7"><app-empty title="Bu süzgece uyan daire yok" icon="scale" module="m-payment" /></td></tr> }
            }
          </tbody>
        </table>
      </div>
    </div>

    <app-debtor-files #files />

    <!-- A unit: open charges, payments and what can be done with an advance. -->
    <app-modal [open]="!!unit()" [title]="unit() ? label(unit()!) : ''" [subtitle]="unit()?.residentName ?? 'Boş daire'" (closed)="unit.set(null)">
      @if (unit(); as u) {
        <div class="stack">
          <div class="grid grid-cols-3 gap-2 text-center">
            <div class="card p-3"><p class="text-xs muted font-semibold">Açık borç</p><p class="num font-extrabold">{{ (account()?.openMinorUnits ?? u.openMinorUnits) | money }}</p></div>
            <div class="card p-3"><p class="text-xs muted font-semibold">Gecikmiş</p><p class="num font-extrabold" [style.color]="(account()?.overdueMinorUnits ?? 0) ? 'var(--c-danger)' : null">{{ (account()?.overdueMinorUnits ?? u.overdueMinorUnits) | money }}</p></div>
            <div class="card p-3"><p class="text-xs muted font-semibold">Avans</p><p class="num font-extrabold" [style.color]="credit() ? 'var(--c-success)' : null">{{ credit() | money }}</p></div>
          </div>

          @if (credit() > 0 && session.isManager()) {
            <div class="card p-3 row gap-2" style="border-color:var(--c-success)">
              <svg lucideIcon="piggy-bank" class="size-5 shrink-0" style="color:var(--c-success)"></svg>
              <p class="flex-1 text-sm min-w-[12rem]">Bu dairenin <strong class="num">{{ credit() | money }}</strong> avansı var.</p>
              <button class="btn btn-secondary btn-sm" (click)="applyCredit()" [disabled]="busy() || !openCharges().length" [title]="openCharges().length ? 'En eski borçtan başlayarak kapatır' : 'Açık borç yok'">Borçlara dağıt</button>
              <button class="btn btn-ghost btn-sm" (click)="openRefund()" [disabled]="busy()">İade et</button>
            </div>
          }

          <div>
            <h3 class="mb-2">Açık kalemler</h3>
            <div class="list">
              @for (c of openCharges(); track c.id) {
                <div class="list-item py-2">
                  <span class="size-2.5 rounded-full shrink-0" [style.background]="c.chargeTypeColor"></span>
                  <div class="flex-1 min-w-0"><p class="font-semibold truncate" [title]="c.description">{{ c.description }}</p>
                    <p class="text-xs muted">{{ c.chargeTypeName }} · son ödeme {{ c.dueDate | trDate }}@if (c.paidMinorUnits) { · {{ c.paidMinorUnits | money }} ödendi }</p></div>
                  <span class="num font-bold" [style.color]="c.dueDate < today ? 'var(--c-danger)' : null">{{ c.remainingMinorUnits | money }}</span>
                </div>
              } @empty { <p class="muted text-sm">Açık borç yok.</p> }
            </div>
          </div>

          <div>
            <div class="row mb-2"><h3 class="flex-1">Ödemeler</h3>
              @if (!session.isAuditorOnly()) { <a class="text-sm font-semibold" routerLink="/panel/yonetim/tahsilat" [queryParams]="{ daire: u.unitId }">Tahsilat ekranı</a> }</div>
            <div class="list">
              @for (p of payments().slice(0, paymentsShown()); track p.entryId) {
                <div class="list-item py-2 items-start">
                  <div class="flex-1 min-w-0">
                    <p class="font-semibold">{{ p.amountMinorUnits | money }} <span class="text-xs muted font-normal">· {{ p.date | trDate }}@if (p.receiptNumber) { · makbuz {{ p.receiptNumber }} }</span></p>
                    <p class="text-xs muted">
                      @for (a of p.allocations; track a.chargeId; let last = $last) { {{ a.chargeDescription }} {{ a.amountMinorUnits | money }}@if (!last) { · } }
                      @if (!p.allocations.length) { Hiçbir borca dağıtılmadı }
                      @if (p.leftMinorUnits > 0) { <span style="color:var(--c-success)"> · {{ p.leftMinorUnits | money }} avans</span> }
                    </p>
                  </div>
                  @if (session.isManager()) {
                    <button class="btn btn-ghost btn-sm shrink-0" (click)="openSplit(p)" [attr.aria-label]="p.date + ' tarihli ödemeyi yeniden dağıt'" title="Hangi borçları kapattığını değiştir"><svg lucideIcon="repeat"></svg>Dağıt</button>
                  }
                </div>
              } @empty { <p class="muted text-sm">Ödeme yok.</p> }
            </div>
            @if (payments().length > paymentsShown()) {
              <button class="btn btn-ghost btn-sm mt-2" (click)="paymentsShown.set(paymentsShown() + 10)">Daha fazla ödeme ({{ payments().length - paymentsShown() }})</button>
            }
          </div>
        </div>
      }
    </app-modal>

    <!-- Refund of an advance: the money leaves the bank as an expense. -->
    <app-modal [open]="refundOpen()" title="Avans iadesi" subtitle="Avans kapanır; iade edilen para gider olarak (Avans iadesi) hesaptan düşer" (closed)="refundOpen.set(false)">
      <div class="stack">
        <div class="grid sm:grid-cols-2 gap-3">
          <div class="field"><label for="ra">Tutar (₺)</label><input id="ra" class="input num" inputmode="decimal" [(ngModel)]="refundAmount" aria-describedby="ra-hint" />
            <p id="ra-hint" class="text-xs muted">En fazla {{ credit() | money }}</p></div>
          <div class="field"><label for="rd">Tarih</label><input id="rd" class="input" type="date" [(ngModel)]="refundDate" [max]="today" /></div>
          <div class="field sm:col-span-2"><label for="racc">Ödendiği hesap</label>
            <select id="racc" class="select" [(ngModel)]="refundAccount">@for (a of accounts(); track a.id) { <option [value]="a.id">{{ a.name }}</option> }</select></div>
          <div class="field sm:col-span-2"><label for="rn">Not <span class="muted font-normal">(isteğe bağlı)</span></label><input id="rn" class="input" [(ngModel)]="refundNote" maxlength="120" placeholder="Ör. Taşındı, IBAN'a iade" /></div>
        </div>
        <div class="row justify-end"><button class="btn btn-ghost" (click)="refundOpen.set(false)">Vazgeç</button><button class="btn btn-primary" (click)="refund()" [disabled]="busy()">İade et</button></div>
      </div>
    </app-modal>

    <!-- Moving one payment between the unit's charges. -->
    <app-modal [open]="!!split()" title="Ödemeyi yeniden dağıt" [subtitle]="split() ? money(split()!.amountMinorUnits) + ' · ' + split()!.date.split('-').reverse().join('.') : null" (closed)="split.set(null)">
      @if (split(); as p) {
        <div class="stack">
          <p class="text-sm muted">Ödemenin hangi borçları kapatacağını yazın. Dağıtılmayan kısım dairenin avansı olur. Tutar ve tarih değişmez.</p>
          <div class="list">
            @for (l of lines(); track l.charge.id) {
              <div class="list-item py-2 gap-3">
                <div class="flex-1 min-w-0"><p class="font-semibold truncate" [title]="l.charge.description">{{ l.charge.description }}</p>
                  <p class="text-xs muted">son ödeme {{ l.charge.dueDate | trDate }} · en fazla {{ l.max | money }}</p></div>
                <input class="input num w-32 text-right" inputmode="decimal" [(ngModel)]="l.amount" (ngModelChange)="touch()" [attr.aria-label]="l.charge.description + ' için tutar'" placeholder="0,00" />
                <button class="btn btn-ghost btn-sm" (click)="fill(l)" [attr.aria-label]="l.charge.description + ' tamamını kapat'" title="Kalanın tamamı">Tamamı</button>
              </div>
            } @empty { <p class="muted text-sm">Bu dairede dağıtılabilecek borç yok.</p> }
          </div>
          <div class="row text-sm">
            <span class="flex-1">Dağıtılan <strong class="num">{{ splitTotal() | money }}</strong></span>
            <span [style.color]="splitLeft() < 0 ? 'var(--c-danger)' : 'var(--c-success)'">@if (splitLeft() < 0) { {{ -splitLeft() | money }} fazla } @else { Avans olur: <strong class="num">{{ splitLeft() | money }}</strong> }</span>
          </div>
          <div class="row justify-end"><button class="btn btn-ghost" (click)="clearSplit()">Temizle</button><span class="spacer"></span>
            <button class="btn btn-ghost" (click)="split.set(null)">Vazgeç</button>
            <button class="btn btn-primary" (click)="saveSplit()" [disabled]="busy() || splitLeft() < 0">Kaydet</button></div>
        </div>
      }
    </app-modal>
  `
})
export class BalancesPage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  readonly money = money;
  readonly today = todayIso();
  readonly filters: { key: Filter; label: string }[] = [
    { key: 'all', label: 'Hepsi' }, { key: 'debt', label: 'Borçlu' }, { key: 'credit', label: 'Avanslı' }, { key: 'zero', label: 'Sıfır' }
  ];
  readonly items = signal<UnitBalance[]>([]);
  readonly loaded = signal(false);
  readonly filter = signal<Filter>('all');
  readonly q = signal('');
  readonly busy = signal(false);
  readonly accounts = signal<Account[]>([]);

  readonly totals = computed(() => {
    const all = this.items();
    return {
      open: all.reduce((s, r) => s + r.openMinorUnits, 0), overdue: all.reduce((s, r) => s + r.overdueMinorUnits, 0),
      credit: all.reduce((s, r) => s + r.creditMinorUnits, 0),
      debtors: all.filter(r => r.openMinorUnits > 0).length, creditors: all.filter(r => r.creditMinorUnits > 0).length
    };
  });
  readonly rows = computed(() => {
    const q = this.q().trim().toLocaleLowerCase('tr');
    return this.items().filter(r => this.matches(r, this.filter()))
      .filter(r => !q || `${r.blockName} ${r.unitNumber} ${r.residentName ?? ''}`.toLocaleLowerCase('tr').includes(q));
  });

  constructor() {
    effect(() => {
      if (!this.session.propertyId()) return;
      this.load();
      this.api.accounts().subscribe(a => this.accounts.set(a.filter(x => x.isActive)));
    });
  }

  load(): void {
    this.api.balances().subscribe({ next: r => { this.items.set(r); this.loaded.set(true); }, error: e => { this.loaded.set(true); this.toast.error(errorText(e)); } });
  }

  private matches(r: UnitBalance, f: Filter): boolean {
    return f === 'all' || (f === 'debt' && r.openMinorUnits > 0) || (f === 'credit' && r.creditMinorUnits > 0)
      || (f === 'zero' && r.openMinorUnits === 0 && r.creditMinorUnits === 0);
  }
  count(f: Filter): number { return this.items().filter(r => this.matches(r, f)).length; }
  /** "H-5" already names its block; "5" in "A Blok" does not. */
  label(r: { blockName: string; unitNumber: string }): string { return r.unitNumber.includes('-') ? r.unitNumber : `${r.blockName} / ${r.unitNumber}`; }
  fmt(v: number): string { return money(v); }

  excel(): void {
    this.api.download(this.api.balancesXlsxUrl()).subscribe({ next: b => saveBlob(b, `daire-bakiyeleri-${this.today}.xlsx`), error: e => this.toast.error(errorText(e)) });
  }

  // ---- A unit ----
  readonly unit = signal<UnitBalance | null>(null);
  readonly account = signal<{ charges: Charge[]; openMinorUnits: number; overdueMinorUnits: number; creditMinorUnits: number } | null>(null);
  readonly payments = signal<UnitPayment[]>([]);
  readonly paymentsShown = signal(10);
  readonly credit = computed(() => this.account()?.creditMinorUnits ?? this.unit()?.creditMinorUnits ?? 0);
  readonly openCharges = computed(() => (this.account()?.charges ?? [])
    .filter(c => c.remainingMinorUnits > 0 && c.status !== ChargeStatus.Cancelled).sort((a, b) => a.dueDate.localeCompare(b.dueDate)));

  openUnit(r: UnitBalance): void {
    this.unit.set(r); this.account.set(null); this.payments.set([]); this.paymentsShown.set(10);
    this.reloadUnit();
  }
  private reloadUnit(): void {
    const u = this.unit(); if (!u) return;
    this.api.unitAccount(u.unitId).subscribe(a => this.account.set(a));
    this.api.unitPayments(u.unitId).subscribe(p => this.payments.set(p));
  }
  /** After a change: the unit's figures and its row on the list. */
  private refresh(): void { this.reloadUnit(); this.load(); }

  async applyCredit(): Promise<void> {
    const u = this.unit(); if (!u) return;
    const r = await this.confirm.ask({ title: 'Avans borçlara dağıtılsın mı?', text: `${money(this.credit())} en eski vadeli borçtan başlayarak kapatılır.`, confirmText: 'Dağıt' });
    if (!r.ok) return;
    this.busy.set(true);
    this.api.applyCredit(u.unitId).subscribe({
      next: x => { this.busy.set(false); this.toast.success(`${money(x.appliedMinorUnits)} borçlara dağıtıldı.`); this.refresh(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  readonly refundOpen = signal(false);
  refundAmount = ''; refundDate = todayIso(); refundAccount = ''; refundNote = '';
  openRefund(): void {
    this.refundAmount = (this.credit() / 100).toLocaleString('tr-TR', { minimumFractionDigits: 2 });
    this.refundDate = todayIso(); this.refundNote = ''; this.refundAccount ||= this.accounts()[0]?.id ?? '';
    this.refundOpen.set(true);
  }
  refund(): void {
    const u = this.unit(); const amount = parseMoney(this.refundAmount);
    if (!u || !amount) { this.toast.error('Tutarı yazın.'); return; }
    if (amount > this.credit()) { this.toast.error(`İade avanstan (${money(this.credit())}) fazla olamaz.`); return; }
    this.busy.set(true);
    this.api.refundCredit(u.unitId, { financialAccountId: this.refundAccount, amountMinorUnits: amount, date: this.refundDate, description: this.refundNote.trim() || null }).subscribe({
      next: () => { this.busy.set(false); this.refundOpen.set(false); this.toast.success(`${money(amount)} iade edildi; gider olarak yazıldı.`); this.refresh(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  // ---- Moving a payment ----
  readonly split = signal<UnitPayment | null>(null);
  readonly lines = signal<SplitLine[]>([]);
  private readonly version = signal(0);
  readonly splitTotal = computed(() => { this.version(); return this.lines().reduce((s, l) => s + (parseMoney(l.amount) ?? 0), 0); });
  readonly splitLeft = computed(() => (this.split()?.amountMinorUnits ?? 0) - this.splitTotal());

  openSplit(p: UnitPayment): void {
    const charges = (this.account()?.charges ?? []).filter(c => c.status !== ChargeStatus.Cancelled);
    const mine = new Map(p.allocations.map(a => [a.chargeId, a.amountMinorUnits]));
    // The charges this payment is on now and every charge that still has something to pay, oldest first.
    const list = charges.filter(c => mine.has(c.id) || c.remainingMinorUnits > 0).sort((a, b) => a.dueDate.localeCompare(b.dueDate))
      .map(c => {
        const m = mine.get(c.id) ?? 0;
        return { charge: c, mine: m, max: c.remainingMinorUnits + m, amount: m ? (m / 100).toLocaleString('tr-TR', { minimumFractionDigits: 2 }) : '' };
      });
    this.lines.set(list); this.version.set(0); this.split.set(p);
  }
  touch(): void { this.version.update(v => v + 1); }
  fill(l: SplitLine): void {
    const others = this.splitTotal() - (parseMoney(l.amount) ?? 0);
    const room = Math.max(0, Math.min(l.max, (this.split()?.amountMinorUnits ?? 0) - others));
    l.amount = room ? (room / 100).toLocaleString('tr-TR', { minimumFractionDigits: 2 }) : '';
    this.touch();
  }
  clearSplit(): void { for (const l of this.lines()) l.amount = ''; this.touch(); }
  saveSplit(): void {
    const p = this.split(); if (!p) return;
    const allocations = this.lines().map(l => ({ chargeId: l.charge.id, amountMinorUnits: parseMoney(l.amount) ?? 0, line: l })).filter(a => a.amountMinorUnits > 0);
    const over = allocations.find(a => a.amountMinorUnits > a.line.max);
    if (over) { this.toast.error(`"${over.line.charge.description}" için en fazla ${money(over.line.max)} yazılabilir.`); return; }
    this.busy.set(true);
    this.api.reallocatePayment(p.entryId, allocations.map(({ chargeId, amountMinorUnits }) => ({ chargeId, amountMinorUnits }))).subscribe({
      next: x => {
        this.busy.set(false); this.split.set(null);
        this.toast.success(x.leftMinorUnits > 0 ? `Ödeme dağıtıldı; ${money(x.leftMinorUnits)} avans oldu.` : 'Ödeme dağıtıldı.');
        this.refresh();
      },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
}
