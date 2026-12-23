import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { AgingRow, AmountLine, BudgetActual, BudgetLine, ChargeType, Expense, IncomeExpense, TrialBalance } from '../../core/models';
import { money, parseMoney, saveBlob, todayIso } from '../../core/format';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { MoneyPipe, TrDatePipe } from '../../ui/pipes';

type Tab = 'ozet' | 'mizan' | 'butce' | 'yaslandirma' | 'giderler';

@Component({
  selector: 'app-reports',
  imports: [FormsModule, LucideDynamicIcon, PageHeaderComponent, MoneyPipe, TrDatePipe],
  styles: [`
    .bar { height:.6rem; border-radius:999px; background:var(--c-surface-3); overflow:hidden; }
    .bar > span { display:block; height:100%; border-radius:999px; background: var(--accent, var(--c-brand)); transition: width var(--d-slow) var(--ease); }
  `],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page">
      <app-page-header title="Raporlar" subtitle="Değiştirilemez defterden; denetim kuruluna ve genel kurula hazır" icon="chart-column" module="m-report">
        <button class="btn btn-secondary" (click)="board('pdf')" [disabled]="busy()" title="Türe göre gelir, ay ay gider, kasa ve imza alanı"><svg lucideIcon="file-down"></svg>Kurul raporu (PDF)</button>
        <button class="btn btn-secondary" (click)="board('xlsx')" [disabled]="busy()"><svg lucideIcon="file-spreadsheet"></svg>Kurul raporu (Excel)</button>
        <button class="btn btn-primary" (click)="pdf()" [disabled]="busy()"><svg lucideIcon="file-down"></svg>Denetim raporu (PDF)</button>
      </app-page-header>

      <div class="card card-pad row items-end">
        <div class="field"><label for="rf">Başlangıç</label><input id="rf" class="input" type="date" [(ngModel)]="from" (ngModelChange)="load()" /></div>
        <div class="field"><label for="rt">Bitiş</label><input id="rt" class="input" type="date" [(ngModel)]="to" [max]="today" (ngModelChange)="load()" /></div>
        <div class="row gap-1">
          <button class="btn btn-ghost btn-sm" (click)="range('month')">Bu ay</button><button class="btn btn-ghost btn-sm" (click)="range('lastMonth')">Geçen ay</button>
          <button class="btn btn-ghost btn-sm" (click)="range('year')">Bu yıl</button><button class="btn btn-ghost btn-sm" (click)="range('lastYear')">Geçen yıl</button>
        </div>
        <span class="spacer"></span>
        <button class="btn btn-secondary" (click)="excel()"><svg lucideIcon="file-spreadsheet"></svg>Excel</button>
      </div>

      <div class="segmented self-start">@for (t of tabs; track t.id) { <button [class.active]="tab() === t.id" (click)="tab.set(t.id)">{{ t.label }}</button> }</div>

      @if (tab() === 'ozet') {
        @if (ie(); as r) {
          <div class="grid-cards stagger">
            <div class="card card-pad card-accent m-finance"><p class="text-sm muted font-semibold">Tahakkuk</p><p class="font-display num text-2xl font-extrabold">{{ r.totalAccruedMinorUnits | money }}</p></div>
            <div class="card card-pad card-accent m-payment"><p class="text-sm muted font-semibold">Tahsilat</p><p class="font-display num text-2xl font-extrabold" style="color:var(--c-success)">{{ r.totalCollectedMinorUnits | money }}</p></div>
            <div class="card card-pad card-accent m-ticket"><p class="text-sm muted font-semibold">Gider</p><p class="font-display num text-2xl font-extrabold" style="color:var(--c-danger)">{{ r.totalExpenseMinorUnits | money }}</p></div>
            <div class="card card-pad card-accent m-report"><p class="text-sm muted font-semibold">Net nakit</p><p class="font-display num text-2xl font-extrabold">{{ r.netCashMinorUnits | money }}</p></div>
          </div>
          <div class="grid gap-4 lg:grid-cols-3">
            @for (g of groups(r); track g.title) {
              <div class="card card-pad stack" [class]="g.module">
                <h3>{{ g.title }}</h3>
                @for (l of g.lines; track l.key) {
                  <div><div class="row text-sm"><span class="flex-1 font-semibold">{{ l.label }}</span><span class="num font-bold">{{ l.amountMinorUnits | money }}</span></div>
                    <div class="bar mt-1.5"><span [style.width.%]="pct(l, g.lines)"></span></div></div>
                } @empty { <p class="muted text-sm">Kayıt yok.</p> }
              </div>
            }
          </div>
          <div class="table-wrap">
            <table class="table">
              <thead><tr><th>Hesap</th><th class="right">Dönem başı</th><th class="right">Giriş</th><th class="right">Çıkış</th><th class="right">Dönem sonu</th></tr></thead>
              <tbody>@for (a of r.accounts; track a.name) {
                <tr><td><p class="font-semibold">{{ a.name }}</p>@if (a.iban) { <p class="text-xs muted font-mono">{{ a.iban }}</p> }</td><td class="right num">{{ a.openingMinorUnits | money }}</td>
                  <td class="right num" style="color:var(--c-success)">{{ a.inMinorUnits | money }}</td><td class="right num" style="color:var(--c-danger)">{{ a.outMinorUnits | money }}</td><td class="right num font-bold">{{ a.closingMinorUnits | money }}</td></tr>
              }</tbody>
            </table>
          </div>
        } @else { <div class="card card-pad"><div class="skeleton h-40"></div></div> }
      }

      @if (tab() === 'mizan' && tb(); as r) {
        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>Daire</th><th>Sakin</th><th class="right">Devreden</th><th class="right">Borç</th><th class="right">Alacak</th><th class="right">Bakiye</th></tr></thead>
            <tbody>
              @for (x of r.rows; track x.unitId) {
                <tr><td class="font-semibold whitespace-nowrap">{{ x.blockName }} / {{ x.unitNumber }}</td><td class="text-sm">{{ x.residents ?? '—' }}</td><td class="right num">{{ x.openingMinorUnits | money }}</td>
                  <td class="right num">{{ x.debitMinorUnits | money }}</td><td class="right num">{{ x.creditMinorUnits | money }}</td><td class="right num font-bold" [style.color]="x.closingMinorUnits > 0 ? 'var(--c-danger)' : null">{{ x.closingMinorUnits | money }}</td></tr>
              }
              <tr style="background:var(--c-surface-2)"><td class="font-extrabold" colspan="2">Toplam</td><td class="right num font-bold">{{ r.openingMinorUnits | money }}</td><td class="right num font-bold">{{ r.debitMinorUnits | money }}</td><td class="right num font-bold">{{ r.creditMinorUnits | money }}</td><td class="right num font-extrabold">{{ r.closingMinorUnits | money }}</td></tr>
            </tbody>
          </table>
        </div>
      }

      @if (tab() === 'butce') {
        <div class="grid gap-4 lg:grid-cols-[1.4fr_1fr]">
          <div class="table-wrap self-start">
            <table class="table">
              <thead><tr><th>Kalem</th><th class="right">Bütçe</th><th class="right">Gerçekleşen</th><th class="right">Fark</th><th class="w-32">%</th></tr></thead>
              <tbody>
                @for (l of ba()?.lines ?? []; track l.kind + l.category) {
                  <tr><td><span class="chip mr-1" [class.chip-success]="l.kind === 1" [class.chip-warning]="l.kind === 2">{{ l.kind === 1 ? 'Gelir' : 'Gider' }}</span>{{ l.label }}</td>
                    <td class="right num">{{ l.plannedMinorUnits | money }}</td><td class="right num font-bold">{{ l.actualMinorUnits | money }}</td>
                    <td class="right num" [style.color]="(l.kind === 2 ? -l.varianceMinorUnits : l.varianceMinorUnits) < 0 ? 'var(--c-danger)' : 'var(--c-success)'">{{ l.varianceMinorUnits | money }}</td>
                    <td>@if (l.realizedPercent !== null && l.realizedPercent !== undefined) { <div class="bar m-report"><span [style.width.%]="min(l.realizedPercent, 100)"></span></div><span class="text-xs muted num">%{{ l.realizedPercent }}</span> }</td></tr>
                } @empty { <tr><td colspan="5" class="muted">{{ year }} için bütçe yok. Sağdan bütçeyi girin.</td></tr> }
              </tbody>
            </table>
          </div>
          <div class="card card-pad stack self-start m-report">
            <div class="row"><h3 class="flex-1">{{ year }} bütçesi</h3><input class="input !w-24 num" type="number" [(ngModel)]="year" (ngModelChange)="loadBudget()" aria-label="Yıl" /></div>
            <p class="text-sm muted">Genel kurulun onayladığı yıllık bütçe. Gelir satırları borç türüne, gider satırları gider kategorisine göre karşılaştırılır.</p>
            @for (l of budget(); track $index; let i = $index) {
              <div class="grid grid-cols-[5rem_1fr_7rem_auto] gap-2 items-center">
                <select class="select !min-h-9 text-sm" [(ngModel)]="l.kind" [disabled]="!session.isManager()" aria-label="Tür"><option [ngValue]="1">Gelir</option><option [ngValue]="2">Gider</option></select>
                @if (l.kind === 1) { <select class="select !min-h-9 text-sm" [(ngModel)]="l.category" [disabled]="!session.isManager()" aria-label="Borç türü">@for (t of types(); track t.id) { <option [value]="t.code">{{ t.name }}</option> }</select> }
                @else { <input class="input !min-h-9 text-sm" [(ngModel)]="l.category" list="bcat" [disabled]="!session.isManager()" aria-label="Kategori" /> }
                <input class="input !min-h-9 text-sm num" inputmode="decimal" [(ngModel)]="amounts[i]" [disabled]="!session.isManager()" aria-label="Tutar" />
                @if (session.isManager()) { <button class="btn btn-ghost btn-icon btn-sm" (click)="removeLine(i)" aria-label="Satırı sil"><svg lucideIcon="x"></svg></button> }
              </div>
            }
            <datalist id="bcat">@for (c of expenseCats(); track c) { <option [value]="c"></option> }</datalist>
            @if (session.isManager()) {
              <div class="row"><button class="btn btn-ghost btn-sm" (click)="addLine(1)"><svg lucideIcon="plus"></svg>Gelir</button><button class="btn btn-ghost btn-sm" (click)="addLine(2)"><svg lucideIcon="plus"></svg>Gider</button>
                <span class="spacer"></span><button class="btn btn-primary btn-sm" (click)="saveBudget()" [disabled]="busy()">Kaydet</button></div>
            }
          </div>
        </div>
      }

      @if (tab() === 'yaslandirma') {
        <div class="grid-cards">
          @for (b of buckets(); track b.label) { <div class="card card-pad"><p class="text-sm muted font-semibold">{{ b.label }}</p><p class="font-display num text-xl font-extrabold">{{ b.total | money }}</p><p class="text-xs muted">{{ b.count }} daire</p></div> }
        </div>
        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>Daire</th><th>Sakin</th><th class="right">Tahakkuk</th><th class="right">Ödenen</th><th class="right">Bakiye</th><th>Gecikme</th></tr></thead>
            <tbody>@for (a of agingSorted(); track a.unitId) {
              <tr><td class="font-semibold">{{ a.blockName }} / {{ a.unitNumber }}</td><td class="text-sm">{{ a.primaryResidentName ?? '—' }}</td><td class="right num">{{ a.totalAssessedMinorUnits | money }}</td>
                <td class="right num">{{ a.totalPaidMinorUnits | money }}</td><td class="right num font-bold">{{ a.balanceMinorUnits | money }}</td>
                <td><span class="chip" [class.chip-danger]="a.maxOverdueDays > 30" [class.chip-warning]="a.maxOverdueDays > 0 && a.maxOverdueDays <= 30">{{ a.agingBucket }}</span></td></tr>
            }</tbody>
          </table>
        </div>
      }

      @if (tab() === 'giderler') {
        <div class="alert alert-warning"><svg lucideIcon="triangle-exclamation-point"></svg><span>Belgesiz giderler denetim raporunda ayrıca listelenir. Toplam {{ undocTotal() | money }}.</span></div>
        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>Tarih</th><th>Kategori</th><th>Açıklama</th><th>Gerekçe</th><th class="right">Tutar</th></tr></thead>
            <tbody>@for (x of undocumented(); track x.id) {
              <tr [style.opacity]="x.isReversed ? .5 : 1"><td>{{ x.expenseDate | trDate }}</td><td><span class="chip">{{ x.category }}</span></td><td>{{ x.title }}</td><td class="text-sm">{{ x.noDocumentReason ?? '—' }}</td><td class="right num font-bold">{{ x.amountMinorUnits | money }}</td></tr>
            } @empty { <tr><td colspan="5" class="muted">Seçilen dönemde belgesiz gider yok.</td></tr> }</tbody>
          </table>
        </div>
      }
    </div>
  `
})
export class ReportsPage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  readonly sekme = input<string>();
  readonly today = todayIso();
  readonly tabs: { id: Tab; label: string }[] = [
    { id: 'ozet', label: 'Gelir-gider' }, { id: 'mizan', label: 'Mizan' }, { id: 'butce', label: 'Bütçe' }, { id: 'yaslandirma', label: 'Yaşlandırma' }, { id: 'giderler', label: 'Belgesiz giderler' }
  ];
  readonly tab = signal<Tab>('ozet');
  readonly ie = signal<IncomeExpense | null>(null);
  readonly tb = signal<TrialBalance | null>(null);
  readonly ba = signal<BudgetActual | null>(null);
  readonly aging = signal<AgingRow[]>([]);
  readonly undocumented = signal<Expense[]>([]);
  readonly types = signal<ChargeType[]>([]);
  readonly budget = signal<BudgetLine[]>([]);
  readonly busy = signal(false);
  from = `${new Date().getFullYear()}-01-01`; to = todayIso(); year = new Date().getFullYear();
  amounts: string[] = [];

  readonly agingSorted = computed(() => [...this.aging()].filter(a => a.balanceMinorUnits !== 0).sort((a, b) => b.maxOverdueDays - a.maxOverdueDays || b.balanceMinorUnits - a.balanceMinorUnits));
  readonly buckets = computed(() => {
    const names = ['Güncel', '0–30 Gün', '31–60 Gün', '61–90 Gün', '90+ Gün'];
    return names.map(n => { const rows = this.aging().filter(a => a.agingBucket === n && a.balanceMinorUnits > 0); return { label: n, count: rows.length, total: rows.reduce((s, r) => s + r.balanceMinorUnits, 0) }; });
  });
  readonly undocTotal = computed(() => this.undocumented().filter(x => !x.isReversed).reduce((s, x) => s + x.amountMinorUnits, 0));
  readonly expenseCats = computed(() => (this.ie()?.expenses ?? []).map(e => e.key));

  constructor() {
    effect(() => { const s = this.sekme() as Tab; if (s && this.tabs.some(t => t.id === s)) this.tab.set(s); });
    effect(() => { if (this.session.propertyId()) { this.load(); this.loadBudget(); this.api.chargeTypes().subscribe({ next: t => this.types.set(t), error: () => {} }); } });
  }

  load(): void {
    if (!this.from || !this.to) return;
    this.api.incomeExpense(this.from, this.to).subscribe({ next: r => this.ie.set(r), error: e => this.toast.error(errorText(e)) });
    this.api.trialBalance(this.from, this.to).subscribe({ next: r => this.tb.set(r), error: () => {} });
    this.api.aging().subscribe({ next: r => this.aging.set(r), error: () => {} });
    this.api.expenses({ from: this.from, to: this.to, hasDocument: false }).subscribe({ next: r => this.undocumented.set(r), error: () => {} });
  }

  loadBudget(): void {
    this.api.budgetActual(this.year).subscribe({ next: r => this.ba.set(r), error: () => {} });
    this.api.budget(this.year).subscribe({ next: b => { this.budget.set(b.lines.map(l => ({ ...l }))); this.amounts = b.lines.map(l => money(l.plannedMinorUnits, false)); }, error: () => {} });
  }

  range(kind: 'month' | 'lastMonth' | 'year' | 'lastYear'): void {
    const d = new Date(); const y = d.getFullYear(); const m = d.getMonth();
    const iso = (x: Date) => `${x.getFullYear()}-${String(x.getMonth() + 1).padStart(2, '0')}-${String(x.getDate()).padStart(2, '0')}`;
    if (kind === 'month') { this.from = iso(new Date(y, m, 1)); this.to = todayIso(); }
    if (kind === 'lastMonth') { this.from = iso(new Date(y, m - 1, 1)); this.to = iso(new Date(y, m, 0)); }
    if (kind === 'year') { this.from = `${y}-01-01`; this.to = todayIso(); }
    if (kind === 'lastYear') { this.from = `${y - 1}-01-01`; this.to = `${y - 1}-12-31`; }
    this.load();
  }

  groups(r: IncomeExpense) {
    return [
      { title: 'Tahakkuk (borç türü)', module: 'm-finance', lines: r.accrued },
      { title: 'Tahsilat (yöntem)', module: 'm-payment', lines: r.collected },
      { title: 'Gider (kategori)', module: 'm-ticket', lines: r.expenses }
    ];
  }
  pct(l: AmountLine, all: AmountLine[]): number { const max = Math.max(...all.map(x => Math.abs(x.amountMinorUnits)), 1); return Math.abs(l.amountMinorUnits) * 100 / max; }
  min(a: number, b: number): number { return Math.min(a, b); }

  addLine(kind: number): void { this.budget.update(b => [...b, { kind, category: kind === 1 ? (this.types()[0]?.code ?? 'AIDAT') : '', plannedMinorUnits: 0 }]); this.amounts.push(''); }
  removeLine(i: number): void { this.budget.update(b => b.filter((_, j) => j !== i)); this.amounts.splice(i, 1); }

  saveBudget(): void {
    const lines = this.budget().map((l, i) => ({ ...l, plannedMinorUnits: parseMoney(this.amounts[i]) ?? 0 })).filter(l => l.category.trim());
    this.busy.set(true);
    this.api.saveBudget(this.year, lines).subscribe({ next: () => { this.busy.set(false); this.toast.success('Bütçe kaydedildi.'); this.loadBudget(); }, error: e => { this.busy.set(false); this.toast.error(errorText(e)); } });
  }

  excel(): void {
    const kind = { ozet: 'gelir-gider', mizan: 'mizan', butce: 'butce', yaslandirma: 'yaslandirma', giderler: 'giderler' }[this.tab()];
    this.api.download(this.api.fileUrl(`/reports/${kind}/xlsx`, { from: this.from, to: this.to })).subscribe({ next: b => saveBlob(b, `${kind}-${this.from}-${this.to}.xlsx`), error: e => this.toast.error(errorText(e)) });
  }

  /** 23.12.2026: income by charge type and expenses month by month, for the board and the general assembly. */
  board(format: 'pdf' | 'xlsx'): void {
    this.busy.set(true);
    const url = format === 'pdf' ? '/reports/board/pdf' : '/reports/kurul/xlsx';
    this.api.download(this.api.fileUrl(url, { from: this.from, to: this.to })).subscribe({
      next: b => { this.busy.set(false); saveBlob(b, `gelir-gider-raporu-${this.from}-${this.to}.${format}`); }, error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  pdf(): void {
    this.busy.set(true);
    this.api.download(this.api.fileUrl('/reports/audit/pdf', { from: this.from, to: this.to })).subscribe({
      next: b => { this.busy.set(false); saveBlob(b, `denetim-raporu-${this.from}-${this.to}.pdf`); }, error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
}
