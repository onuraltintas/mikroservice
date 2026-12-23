import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { AgingRow, ChargeStatus, LedgerQuery, LedgerRow, METHOD_LABEL, Structure, Unit, UnitAccount } from '../../core/models';
import { daysUntil, money, parseMoney, saveBlob, todayIso } from '../../core/format';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { ConfirmService } from '../../ui/confirm.service';
import { ModalComponent } from '../../ui/modal.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { MoneyPipe, TrDatePipe } from '../../ui/pipes';
import { CollectDialogComponent, CollectTarget } from './collect-dialog.component';
import { DebtorFilesComponent } from './debtor-files.component';

@Component({
  selector: 'app-collections',
  imports: [FormsModule, LucideDynamicIcon, PageHeaderComponent, ModalComponent, MoneyPipe, TrDatePipe, CollectDialogComponent, DebtorFilesComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page">
      <app-page-header title="Tahsilat" subtitle="Elden ya da havaleyle gelen ödemeyi girin; borçlara sırayla mahsup edilir ve makbuz kesilir" icon="hand-coins" module="m-payment">
        <button type="button" class="btn btn-secondary btn-sm" (click)="files.openAll()"><svg lucideIcon="file-spreadsheet"></svg>Borç dosyaları</button>
        @if (session.isManager()) {
          <button type="button" class="btn btn-secondary btn-sm" (click)="openRemind()"><svg lucideIcon="bell-ring"></svg>Borçlulara hatırlat</button>
          <button type="button" class="btn btn-ghost btn-sm" (click)="runLateFees()" title="Gecikme tazminatını işlet"><svg lucideIcon="percent"></svg>Gecikme tazminatı</button>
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
          <!-- 15.12.2026: on a phone the list is part of the page (no scroll inside a scroll). -->
          <div class="list md:max-h-[70vh] md:overflow-y-auto">
            @for (u of unitList(); track u.id) {
              <div class="list-item !py-2 !pl-0 !pr-3 gap-2" [style.background]="unit()?.id === u.id ? 'var(--c-brand-tint)' : null">
                <button type="button" class="flex-1 min-w-0 flex items-center gap-3 pl-4 py-1.5 text-left bg-transparent border-0 cursor-pointer min-h-[44px]"
                        (click)="pick(u)" [attr.aria-current]="unit()?.id === u.id ? 'true' : null">
                  <span class="flex-1 min-w-0"><span class="block font-semibold truncate">{{ u.blockName }} / {{ u.unitNumber }}</span><span class="block text-xs muted truncate">{{ resident(u) }}</span></span>
                  @if (balance(u.id); as b) {
                    @if (b.balanceMinorUnits > 0) { <span class="num text-sm font-bold shrink-0 whitespace-nowrap" [style.color]="b.maxOverdueDays > 0 ? 'var(--c-danger)' : null">{{ b.balanceMinorUnits | money }}</span> }
                  }
                </button>
                @if ((balance(u.id)?.balanceMinorUnits ?? 0) > 0) {
                  <button type="button" class="btn btn-ghost btn-icon btn-sm shrink-0 max-md:min-h-[44px]" (click)="files.forUnit(u.id)" title="Borç dosyasını indir (Excel)" [attr.aria-label]="u.blockName + ' / ' + u.unitNumber + ' borç dosyasını indir'"><svg lucideIcon="file-spreadsheet"></svg></button>
                }
                @if (session.isManager() && (balance(u.id)?.balanceMinorUnits ?? 0) > 0) {
                  <button type="button" class="btn btn-primary btn-sm shrink-0" (click)="collect(u, $event)" [attr.aria-label]="u.blockName + ' / ' + u.unitNumber + ' tahsil et'">Tahsil et</button>
                }
              </div>
            } @empty {
              <p class="px-4 py-6 text-center text-sm muted">{{ q() ? 'Eşleşen daire yok.' : filter() === 'debtors' ? 'Açık borç yok.' : 'Daire yok.' }}</p>
            }
          </div>
        </div>

        <!-- Unit account -->
        <div class="stack scroll-mt-20" id="unit-card">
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
              @if ((account()?.openMinorUnits ?? 0) > 0) { <button type="button" class="btn btn-secondary" (click)="files.forUnit(unit()!.id)"><svg lucideIcon="file-spreadsheet"></svg>Borç dosyası</button> }
              @if (session.isManager()) { <button type="button" class="btn btn-primary" (click)="collect(unit()!)"><svg lucideIcon="hand-coins"></svg>Tahsil et</button> }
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

          <!-- 18.12.2026: payments with filters, read page by page; the count, the total and the Excel cover every matching payment. -->
          <div class="card overflow-hidden" id="payments">
            <div class="px-5 pt-4 pb-3 stack gap-3 border-b border-[var(--c-border)]">
              <div class="row flex-wrap">
                <h3 class="flex-1 min-w-40">Tahsilatlar</h3>
                <button type="button" class="btn btn-ghost btn-sm max-md:min-h-[44px]" (click)="paymentsExcel()" [disabled]="!payCount()"><svg lucideIcon="file-spreadsheet"></svg>Excel</button>
              </div>
              <div class="grid gap-2 sm:grid-cols-[minmax(0,1.4fr)_minmax(0,1fr)_minmax(0,1fr)]">
                <div><label class="sr-only" for="pq">Tahsilat ara</label>
                  <input id="pq" class="input" type="search" [ngModel]="payQ()" (ngModelChange)="searchPayments($event)" placeholder="Makbuz no, açıklama ya da daire" /></div>
                <div><label class="sr-only" for="pm">Ay</label>
                  <input id="pm" class="input" type="month" [ngModel]="payMonth()" (ngModelChange)="payMonth.set($event); loadPayments()" title="Ay (boş = tüm zamanlar)" /></div>
                <div><label class="sr-only" for="pw">Ödeme yöntemi</label>
                  <select id="pw" class="select" [ngModel]="payMethod()" (ngModelChange)="payMethod.set($event); loadPayments()">
                    <option [ngValue]="null">Tüm yöntemler</option>
                    @for (m of methods; track m.id) { <option [ngValue]="m.id">{{ m.label }}</option> }
                  </select></div>
              </div>
              <div class="row flex-wrap gap-2">
                @if (unit(); as u) {
                  <label class="check max-md:min-h-[44px]"><input type="checkbox" [ngModel]="payOnlyUnit()" (ngModelChange)="payOnlyUnit.set($event); loadPayments()" /><span>Yalnızca {{ u.blockName }} / {{ u.unitNumber }}</span></label>
                }
                <span class="flex-1"></span>
                <p class="text-sm muted num" aria-live="polite">{{ payCount() }} tahsilat · <span class="font-bold" style="color:var(--c-text)">{{ payTotal() | money }}</span></p>
              </div>
            </div>
            <div class="list">
              @for (p of payments(); track p.id) {
                <div class="list-item max-sm:flex-wrap max-sm:!gap-y-1" [style.opacity]="p.isReversed ? .55 : 1">
                  <span class="icon-tile m-payment max-sm:hidden" style="width:2.25rem;height:2.25rem"><svg lucideIcon="receipt"></svg></span>
                  <div class="flex-1 min-w-0 max-sm:min-w-[55%]"><p class="font-semibold">{{ p.blockName }} / {{ p.unitNumber }} · {{ method(p.paymentMethod) }}</p>
                    <p class="text-xs muted truncate">{{ p.entryDate | trDate }}@if (p.receiptNumber) { · {{ p.receiptNumber }} }@if (p.description) { · {{ p.description }} }</p></div>
                  @if (p.isReversed) { <span class="chip chip-danger">İptal</span> }
                  <span class="num font-bold whitespace-nowrap">{{ p.amountMinorUnits | money }}</span>
                  <div class="flex shrink-0 max-sm:w-full max-sm:justify-end">
                  <button type="button" class="btn btn-ghost btn-sm max-md:min-h-[44px]" (click)="receipt(p.id, p.receiptNumber)" aria-label="Makbuzu indir"><svg lucideIcon="file-down"></svg></button>
                  @if (session.isManager() && !p.isReversed && p.paymentMethod !== 4) {
                    <label class="btn btn-ghost btn-sm max-md:min-h-[44px]" title="Dekont ekle (PDF ya da fotoğraf)" aria-label="Dekont ekle"><svg lucideIcon="paperclip"></svg><input type="file" accept="application/pdf,image/jpeg,image/png" class="sr-only" (change)="attachDekont(p.id, $event)" /></label>
                  }
                  <button type="button" class="btn btn-ghost btn-sm max-md:min-h-[44px]" (click)="dekont(p.id)" title="Dekontu aç" aria-label="Dekontu aç"><svg lucideIcon="file-text"></svg></button>
                  @if (session.isManager() && !p.isReversed) { <button type="button" class="btn btn-ghost btn-sm max-md:min-h-[44px]" (click)="reverse(p)" aria-label="Tahsilatı iptal et"><svg lucideIcon="rotate-ccw"></svg></button> }
                  </div>
                </div>
              } @empty { <p class="px-5 py-5 muted text-sm">{{ payFiltered() ? 'Bu filtrelere uyan tahsilat yok.' : 'Henüz tahsilat yok.' }}</p> }
            </div>
            @if (payments().length < payCount()) {
              <div class="p-3 border-t border-[var(--c-border)]">
                <button type="button" class="btn btn-ghost btn-sm w-full max-md:min-h-[44px]" (click)="morePayments()" [disabled]="payLoading()">Daha fazla göster ({{ payCount() - payments().length }} kaldı)</button>
              </div>
            }
          </div>
        </div>
      </div>
    </div>

    <!-- 15.12.2026: one payment form for the panel -->
    <app-collect-dialog [target]="collectTarget()" (closed)="collectTarget.set(null)" (paid)="afterPaid()" />
    <app-debtor-files #files />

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
            <div class="list rounded-[var(--r-md)] border border-[var(--c-border)]">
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

          <div class="row justify-end sticky bottom-0 -mx-5 -mb-5 px-5 py-3 border-t border-[var(--c-border)] bg-[var(--c-surface)]">
            <button type="button" class="btn btn-ghost" (click)="remindOpen.set(false)">Vazgeç</button>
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
  readonly payments = signal<LedgerRow[]>([]);
  readonly payCount = signal(0);
  readonly payTotal = signal(0);
  readonly payLoading = signal(false);
  readonly payQ = signal('');
  readonly payMonth = signal('');
  readonly payMethod = signal<number | null>(null);
  /** On by default once a flat is picked: its payments are what the manager looks for. */
  readonly payOnlyUnit = signal(true);
  readonly methods = Object.entries(METHOD_LABEL).map(([id, label]) => ({ id: +id, label }));
  private payRun = 0;
  private payTimer: ReturnType<typeof setTimeout> | undefined;
  readonly unit = signal<Unit | null>(null);
  readonly account = signal<UnitAccount | null>(null);
  readonly q = signal('');
  readonly filter = signal<'debtors' | 'all'>('debtors');
  /** The flat the payment form is open for. */
  readonly collectTarget = signal<CollectTarget | null>(null);
  readonly busy = signal(false);
  readonly remindOpen = signal(false);
  readonly remindBusy = signal(false);
  readonly remindUnitIds = signal<Set<string>>(new Set());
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
    this.loadPayments();
  }
  /** The payments the filters show, every one of them, as Excel. */
  paymentsExcel(): void {
    const q = this.payQuery();
    const name = ['tahsilatlar', this.payMonth() || 'tum', q.unitId ? `${this.unit()!.blockName}-${this.unit()!.unitNumber}` : ''].filter(Boolean).join('-').replace(/\s+/g, '');
    this.api.download(this.api.ledgerXlsxUrl(q)).subscribe({ next: b => saveBlob(b, `${name}.xlsx`), error: e => this.toast.error(errorText(e)) });
  }

  payFiltered(): boolean { return !!(this.payQ().trim() || this.payMonth() || this.payMethod() || this.payQuery().unitId); }

  private payQuery(): LedgerQuery {
    const m = this.payMonth();
    const end = m ? new Date(+m.slice(0, 4), +m.slice(5, 7), 0).getDate() : 0;
    return {
      entryType: 3,
      from: m ? `${m}-01` : undefined, to: m ? `${m}-${end}` : undefined,
      unitId: this.payOnlyUnit() && this.unit() ? this.unit()!.id : undefined,
      paymentMethod: this.payMethod() ?? undefined,
      q: this.payQ().trim() || undefined
    };
  }

  searchPayments(text: string): void {
    this.payQ.set(text);
    clearTimeout(this.payTimer);
    this.payTimer = setTimeout(() => this.loadPayments(), 300);
  }

  loadPayments(): void { this.readPayments(0); }
  morePayments(): void { if (!this.payLoading()) this.readPayments(this.payments().length); }

  private readPayments(skip: number): void {
    const run = ++this.payRun;
    this.payLoading.set(true);
    this.api.ledgerPage({ ...this.payQuery(), skip, take: 30 }).subscribe({
      next: page => {
        if (run !== this.payRun) return;
        this.payments.set(skip ? [...this.payments(), ...page.items] : page.items);
        this.payCount.set(page.totalCount); this.payTotal.set(page.totalMinorUnits);
        this.payLoading.set(false);
      },
      error: e => { if (run === this.payRun) { this.payLoading.set(false); this.toast.error(errorText(e)); } }
    });
  }

  balance(unitId: string): AgingRow | undefined { return this.aging().find(a => a.unitId === unitId); }
  resident(u: Unit): string { return u.activeOccupancies.map(o => o.fullName).join(', ') || 'Boş'; }
  method(m?: number | null): string { return METHOD_LABEL[m ?? 1]; }

  pick(u: Unit, reveal = true): void {
    const changed = this.unit()?.id !== u.id;
    this.unit.set(u); this.account.set(null);
    if (changed && this.payOnlyUnit()) this.loadPayments();
    this.api.unitAccount(u.id).subscribe(a => this.account.set(a));
    // On a phone the flat's card is below the list: bring it into view.
    if (reveal && typeof window !== 'undefined' && window.matchMedia('(max-width: 767.98px)').matches)
      setTimeout(() => document.getElementById('unit-card')?.scrollIntoView({ behavior: 'smooth', block: 'start' }), 50);
  }

  /** Opens the payment form for a flat (from its row or its card). */
  collect(u: Unit, ev?: Event): void {
    ev?.stopPropagation();
    this.collectTarget.set({ unitId: u.id, label: `${u.blockName} / ${u.unitNumber}`, resident: this.resident(u) });
  }

  /** After a payment the lists and the open flat's card are refreshed. */
  afterPaid(): void {
    this.api.aging().subscribe(a => this.aging.set(a));
    this.loadPayments();
    if (this.unit()) this.pick(this.unit()!, false);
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
