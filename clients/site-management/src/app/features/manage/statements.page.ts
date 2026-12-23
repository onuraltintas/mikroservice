import { Component, computed, effect, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { Pager } from '../../core/pager';
import { Account, BankLineDirection, BankLineMatchStatus, StatementImport, StatementImportSummary, StatementLine, Structure } from '../../core/models';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { MoneyPipe, TrDatePipe } from '../../ui/pipes';

interface Decision { unitId: string; category: string; ignore: boolean; rule: boolean; force: boolean; }
const EXPENSE_CATEGORIES = ['Elektrik', 'Su', 'Doğalgaz', 'Temizlik', 'Güvenlik', 'Asansör bakım', 'Bahçe', 'Personel maaş', 'SGK', 'Sigorta', 'Banka masrafı', 'Tamir-bakım', 'Kırtasiye', 'Diğer'];

/** 15.12.2026: last day of the previous statement as the default start, money already in the books shown as such, remembered billers. */
@Component({
  selector: 'app-statements',
  imports: [FormsModule, LucideDynamicIcon, PageHeaderComponent, MoneyPipe, TrDatePipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page">
      <app-page-header title="Banka ekstresi" subtitle="Bankanızdan indirdiğiniz Excel dosyasını yükleyin (bankanız yalnız CSV ya da MT940 veriyorsa onlar da olur); gelen ödemeler dairelerle, giden ödemeler gider kategorileriyle eşleşir" icon="file-spreadsheet" module="m-payment" />

      <div class="card card-pad grid gap-4 md:grid-cols-[1fr_12rem_auto] md:items-end">
        <div class="field"><label for="acc">Hangi hesabın ekstresi?</label>
          <select id="acc" class="select" [ngModel]="accountId()" (ngModelChange)="accountId.set($event)">@for (a of bankAccounts(); track a.id) { <option [value]="a.id">{{ a.name }}{{ a.iban ? ' · ' + a.iban.slice(-4) : '' }}</option> }</select></div>
        <div class="field"><label for="since">Başlangıç tarihi</label>
          <input id="since" type="date" class="input" [ngModel]="notBefore()" (ngModelChange)="notBefore.set($event)" aria-describedby="since-hint" /></div>
        <label class="btn btn-primary cursor-pointer" [class.opacity-50]="busy() || !accountId()">
          <svg lucideIcon="upload"></svg>Ekstre seç ve yükle
          <input type="file" class="sr-only" accept=".xlsx,.csv,.txt,.sta,.mt940" (change)="upload($any($event.target))" [disabled]="busy() || !accountId()" />
        </label>
        <p id="since-hint" class="text-sm muted md:col-span-3">
          @if (lastDate()) { Bu hesabın son yüklenen ekstresi <strong>{{ lastDate() | trDate }}</strong> tarihinde bitiyor. Başlangıç tarihinden önceki hareketler alınmaz; aynı gün içinde önceden okunan satırlar da atlanır. }
          @else { Bu hesaba henüz ekstre yüklenmedi. Eski programdan aktardığınız ya da elle girdiğiniz dönemi tekrar almamak için başlangıç tarihi girin (ör. aktarımın bittiği günün ertesi). }
        </p>
      </div>
      <div class="alert"><svg lucideIcon="info"></svg><span>Elle girdiğiniz ya da eski programdan aktarılan bir ödeme veya gider ekstrede de görünürse (aynı tutar, 3 güne kadar fark) ikinci kez kaydedilmez, "Zaten kayıtlı" diye gösterilir. Eşleşme puanı ayarlardaki eşiğin (varsayılan 85) üstündeki satırlar kendiliğinden işlenir.</span></div>

      <!-- 16.12.2026: earlier uploads; opening one checks its waiting lines again against what was entered by hand since. -->
      @if (imports().length) {
        <details class="card card-pad" [open]="!result()">
          <summary class="cursor-pointer font-semibold">Önceki yüklemeler <span class="muted font-normal">({{ imports().length }})</span>@if (waitingTotal()) { <span class="chip chip-warning ml-2">{{ waitingTotal() }} satır karar bekliyor</span> }</summary>
          <div class="table-wrap mt-3">
            <table class="table">
              <thead><tr><th>Yüklendi</th><th>Dosya</th><th>Dönem</th><th class="right">Satır</th><th class="right">İşlenen</th><th class="right">Zaten kayıtlı</th><th class="right">Bekleyen</th><th></th></tr></thead>
              <tbody>
                @for (i of imports(); track i.importId) {
                  <tr [class.font-semibold]="opened() === i.importId">
                    <td class="whitespace-nowrap">{{ i.uploadedAtUtc | trDate }}</td>
                    <td class="max-w-48"><span class="block truncate" [title]="i.sourceFileName">{{ i.sourceFileName }}</span></td>
                    <td class="whitespace-nowrap text-sm">@if (i.firstDate) { {{ i.firstDate | trDate }} – {{ i.lastDate | trDate }} } @else { — }</td>
                    <td class="right num">{{ i.lines }}</td>
                    <td class="right num">{{ i.applied }}</td>
                    <td class="right num">{{ i.alreadyRecorded }}</td>
                    <td class="right num">@if (i.waiting) { <span class="chip chip-warning">{{ i.waiting }}</span> } @else { 0 }</td>
                    <td class="right"><button class="btn btn-ghost btn-sm" (click)="openImport(i)" [disabled]="busy() || !i.lines">{{ i.waiting ? 'Karar ver' : 'Aç' }}</button></td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          @if (pager.more()) { <button type="button" class="btn btn-ghost btn-sm w-full mt-2 max-md:min-h-[44px]" (click)="pager.next()" [disabled]="pager.loading()">Daha eski yüklemeler</button> }
        </details>
      }

      @if (result(); as r) {
        @if (openedImport(); as o) { <p class="text-sm muted">Açılan yükleme: <strong>{{ o.sourceFileName }}</strong> · {{ o.uploadedAtUtc | trDate }}</p> }
        @if (r.gapWarning) { <div class="alert alert-warning" role="alert"><svg lucideIcon="triangle-exclamation-point"></svg><span>{{ r.gapWarning }}</span></div> }
        <div class="grid grid-cols-2 lg:grid-cols-5 gap-3 stagger">
          <div class="card card-pad"><p class="text-sm muted">Yeni satır</p><p class="font-display num text-2xl font-extrabold">{{ r.newLines }}</p></div>
          <div class="card card-pad"><p class="text-sm muted">Kendiliğinden işlenen</p><p class="font-display num text-2xl font-extrabold" style="color:var(--c-success)">{{ r.autoApplied }}</p></div>
          <div class="card card-pad"><p class="text-sm muted">Zaten kayıtlı</p><p class="font-display num text-2xl font-extrabold" style="color:var(--c-info)">{{ recorded().length }}</p></div>
          <div class="card card-pad"><p class="text-sm muted">Önceden okunan / önceki dönem</p><p class="font-display num text-2xl font-extrabold">{{ r.skippedDuplicates }} / {{ r.skippedBeforeCutoff }}</p></div>
          <div class="card card-pad col-span-2 lg:col-span-1"><p class="text-sm muted">Karar bekleyen</p><p class="font-display num text-2xl font-extrabold" style="color:var(--c-warning)">{{ waiting().length }}</p></div>
        </div>

        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>Tarih</th><th>Kim / açıklama</th><th class="right">Tutar</th><th>Eşleşme</th><th>Karar</th></tr></thead>
            <tbody>
              @for (l of lines(); track l.lineId) {
                <tr [style.opacity]="l.matchStatus === 3 || l.matchStatus === 4 || (l.matchStatus === 5 && !d(l).force) ? .6 : 1">
                  <td class="whitespace-nowrap">{{ l.transactionDate | trDate }}</td>
                  <td class="max-w-xs"><p class="truncate font-semibold">{{ l.counterpartyName ?? '—' }}</p><p class="text-xs muted truncate" [title]="l.description">{{ l.description }}</p></td>
                  <td class="right num font-bold whitespace-nowrap" [style.color]="l.direction === 1 ? 'var(--c-success)' : 'var(--c-danger)'">{{ l.direction === 1 ? '+' : '−' }}{{ l.amountMinorUnits | money }}</td>
                  <td>
                    @if (l.matchStatus === 3) { <span class="chip chip-success">İşlendi{{ l.suggestedUnitLabel ? ' · ' + l.suggestedUnitLabel : '' }}</span> }
                    @else if (l.matchStatus === 4) { <span class="chip">Yok sayıldı</span> }
                    @else if (l.matchStatus === 5) { <span class="chip chip-info" title="Bu para elle ya da aktarımla zaten kaydedilmiş">Zaten kayıtlı{{ l.suggestedUnitLabel ? ' · ' + l.suggestedUnitLabel : '' }}</span> }
                    @else if (l.matchedNoticeId) { <span class="chip chip-info">Bildirimle eşleşti</span> }
                    @else if (l.suggestedUnitLabel || l.suggestedExpenseCategory) { <span class="chip" [class.chip-success]="l.matchScore >= 85" [class.chip-warning]="l.matchScore < 85">{{ l.suggestedUnitLabel ?? l.suggestedExpenseCategory }} · {{ l.matchScore }}</span> }
                    @else { <span class="chip chip-danger">Eşleşmedi</span> }
                  </td>
                  <td class="min-w-56">
                    @if (l.matchStatus === 5) {
                      <label class="check text-xs" title="Bu satırı yine de yeni bir ödeme ya da gider olarak kaydet"><input type="checkbox" [(ngModel)]="d(l).force" (ngModelChange)="forceTick.set(forceTick() + 1)" />Yine de işle</label>
                    }
                    @if (l.matchStatus === 1 || l.matchStatus === 2 || (l.matchStatus === 5 && d(l).force)) {
                      <div class="row gap-2" [class.mt-2]="l.matchStatus === 5">
                        @if (l.direction === 1) {
                          <select class="select !min-h-9 text-sm flex-1" [(ngModel)]="d(l).unitId" [disabled]="d(l).ignore" aria-label="Daire">
                            <option value="">Daire seçin</option>@for (u of units(); track u.id) { <option [value]="u.id">{{ u.blockName }} / {{ u.unitNumber }}</option> }</select>
                        } @else {
                          <select class="select !min-h-9 text-sm flex-1" [(ngModel)]="d(l).category" [disabled]="d(l).ignore" aria-label="Gider kategorisi">
                            <option value="">Kategori seçin</option>
                            @if (l.suggestedExpenseCategory && !categories().includes(l.suggestedExpenseCategory)) { <option>{{ l.suggestedExpenseCategory }}</option> }
                            @for (c of categories(); track c) { <option>{{ c }}</option> }</select>
                        }
                        @if (l.counterpartyName) {
                          <label class="check text-xs" [title]="'Bir dahaki sefere ' + l.counterpartyName + ' aynı şekilde eşleşsin'"><input type="checkbox" [(ngModel)]="d(l).rule" [disabled]="d(l).ignore" />Hatırla</label>
                        }
                        @if (l.matchStatus !== 5) { <label class="check text-xs"><input type="checkbox" [(ngModel)]="d(l).ignore" />Atla</label> }
                      </div>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        @if (waiting().length > 0 || forced().length > 0) {
          <div class="card card-pad row sticky bottom-20 lg:bottom-4">
            <p class="flex-1 text-sm">Seçtiğiniz satırlar tahsilat ya da gider olarak işlenir; havale bildirimi eşleşenler bildirimi onaylar. "Hatırla" işaretli karşı taraflar bir dahaki ekstrede kendiliğinden eşleşir.</p>
            <button class="btn btn-primary" (click)="apply()" [disabled]="busy()"><svg lucideIcon="check"></svg>Kararları uygula</button>
          </div>
        }
      }
    </div>
  `
})
export class StatementsPage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  /** The categories this site already uses first (e.g. "Elektrik G Blok"), then the usual ones. */
  readonly siteCategories = signal<string[]>([]);
  readonly categories = computed(() => this.siteCategories().length ? this.siteCategories() : EXPENSE_CATEGORIES);
  /** 18.12.2026: page by page (the list stopped at 100). */
  readonly pager = new Pager<StatementImportSummary>((skip, take) => this.api.statementImports(skip, take), 30);
  readonly imports = this.pager.items;
  readonly opened = signal<string | null>(null);
  readonly openedImport = computed(() => this.imports().find(i => i.importId === this.opened()) ?? null);
  readonly waitingTotal = computed(() => this.imports().reduce((s, i) => s + i.waiting, 0));
  loadImports(): void { this.pager.reload(); }

  openImport(i: StatementImportSummary): void {
    this.busy.set(true);
    this.api.recheckStatement(i.importId).subscribe({
      next: lines => {
        this.busy.set(false); this.decisions.clear(); this.opened.set(i.importId); this.lines.set(lines);
        const recorded = lines.filter(l => l.matchStatus === BankLineMatchStatus.AlreadyRecorded).length;
        this.result.set({ importId: i.importId, newLines: lines.length, skippedDuplicates: 0, skippedBeforeCutoff: 0, gapWarning: null, lines,
          autoApplied: lines.filter(l => l.matchStatus === BankLineMatchStatus.Applied).length, alreadyRecorded: recorded });
        if (recorded > i.alreadyRecorded) this.toast.info(`${recorded - i.alreadyRecorded} satır elle girilmiş bir kayıtla eşleşti: "Zaten kayıtlı".`);
        this.loadImports();
      },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
  readonly accounts = signal<Account[]>([]);
  readonly structure = signal<Structure | null>(null);
  readonly result = signal<StatementImport | null>(null);
  readonly lines = signal<StatementLine[]>([]);
  readonly busy = signal(false);
  readonly accountId = signal('');
  readonly lastDate = signal<string | null>(null);
  readonly notBefore = signal('');
  readonly forceTick = signal(0);
  private decisions = new Map<string, Decision>();

  readonly bankAccounts = computed(() => this.accounts().filter(a => a.accountType === 2 && a.isActive));
  readonly units = computed(() => (this.structure()?.blocks ?? []).flatMap(b => b.units));
  readonly waiting = computed(() => this.lines().filter(l => l.matchStatus === BankLineMatchStatus.Unmatched || l.matchStatus === BankLineMatchStatus.Suggested));
  readonly recorded = computed(() => this.lines().filter(l => l.matchStatus === BankLineMatchStatus.AlreadyRecorded));
  readonly forced = computed(() => { this.forceTick(); return this.recorded().filter(l => this.d(l).force); });

  constructor() {
    effect(() => {
      if (!this.session.propertyId()) return;
      this.api.accounts().subscribe(a => { this.accounts.set(a); if (!this.accountId()) this.accountId.set(this.bankAccounts()[0]?.id ?? ''); });
      this.api.structure().subscribe(s => this.structure.set(s));
      this.api.expenseCategories().subscribe(c => this.siteCategories.set(c.filter(x => !x.isHidden).map(x => x.name)));
      this.loadImports();
    });
    effect(() => {
      const id = this.accountId();
      this.lastDate.set(null); this.notBefore.set('');
      if (!id) return;
      this.api.statementStatus(id).subscribe({ next: s => { this.lastDate.set(s.lastStatementDate ?? null); this.notBefore.set(s.lastStatementDate ?? ''); }, error: () => {} });
    });
  }

  d(l: StatementLine): Decision {
    let x = this.decisions.get(l.lineId);
    if (!x) {
      // An expense line with a named biller is remembered by default: next month's bill is recorded by itself.
      x = { unitId: l.suggestedUnitId ?? '', category: l.suggestedExpenseCategory ?? '', ignore: false, force: false,
        rule: l.direction === BankLineDirection.Out && !!l.counterpartyName };
      this.decisions.set(l.lineId, x);
    }
    return x;
  }

  upload(input: HTMLInputElement): void {
    const file = input.files?.[0]; input.value = '';
    if (!file) return;
    this.busy.set(true);
    this.api.uploadStatement(this.accountId(), file, this.notBefore() || null).subscribe({
      next: r => {
        this.busy.set(false); this.decisions.clear(); this.opened.set(null); this.result.set(r); this.lines.set(r.lines); this.loadImports();
        const last = r.lines.reduce((m, l) => l.transactionDate > m ? l.transactionDate : m, this.lastDate() ?? '');
        if (last) { this.lastDate.set(last); this.notBefore.set(last); }
        this.toast.success(`${r.newLines} satır okundu, ${r.autoApplied} satır kendiliğinden işlendi${r.alreadyRecorded ? `, ${r.alreadyRecorded} satır zaten kayıtlı` : ''}.`);
      },
      error: e => { this.busy.set(false); this.toast.error(errorText(e, 'Ekstre okunamadı. Bankanızın Excel ya da CSV çıktısını deneyin.')); }
    });
  }

  apply(): void {
    const pick = [...this.waiting(), ...this.recorded().filter(l => this.d(l).force)];
    const decisions = pick.map(l => { const x = this.d(l); return { lineId: l.lineId, targetUnitId: l.direction === BankLineDirection.In && x.unitId ? x.unitId : null,
      expenseCategory: l.direction === BankLineDirection.Out && x.category ? x.category : null, ignore: x.ignore, saveAsRule: x.rule, force: x.force }; })
      .filter(x => x.ignore || x.targetUnitId || x.expenseCategory);
    if (decisions.length === 0) { this.toast.info('Önce satırlar için daire ya da kategori seçin.'); return; }
    this.busy.set(true);
    this.api.applyStatement(this.result()!.importId, decisions).subscribe({
      next: r => { this.busy.set(false); this.toast.success(`${r.payments} tahsilat, ${r.expenses} gider işlendi; ${r.linkedToNotices} bildirim onaylandı${r.rulesSaved ? `, ${r.rulesSaved} karşı taraf hatırlanacak` : ''}.`);
        this.api.statementLines(this.result()!.importId).subscribe(l => this.lines.set(l)); this.loadImports(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
}
