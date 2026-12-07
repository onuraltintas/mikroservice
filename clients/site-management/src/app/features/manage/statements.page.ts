import { Component, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { Account, BankLineDirection, BankLineMatchStatus, StatementImport, StatementLine, Structure } from '../../core/models';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { MoneyPipe, TrDatePipe } from '../../ui/pipes';

interface Decision { unitId: string; category: string; ignore: boolean; rule: boolean; }
const EXPENSE_CATEGORIES = ['Elektrik', 'Su', 'Doğalgaz', 'Temizlik', 'Güvenlik', 'Asansör bakım', 'Bahçe', 'Personel maaş', 'SGK', 'Sigorta', 'Banka masrafı', 'Tamir-bakım', 'Kırtasiye', 'Diğer'];

@Component({
  selector: 'app-statements',
  imports: [FormsModule, LucideDynamicIcon, PageHeaderComponent, MoneyPipe, TrDatePipe],
  template: `
    <div class="page">
      <app-page-header title="Banka ekstresi" subtitle="Bankanızdan indirdiğiniz Excel dosyasını yükleyin (bankanız yalnız CSV ya da MT940 veriyorsa onlar da olur); gelen ödemeler dairelerle, giden ödemeler gider kategorileriyle eşleşir" icon="file-spreadsheet" module="m-payment" />

      <div class="card card-pad row items-end">
        <div class="field min-w-56 flex-1"><label for="acc">Hangi hesabın ekstresi?</label><select id="acc" class="select" [(ngModel)]="accountId">@for (a of bankAccounts(); track a.id) { <option [value]="a.id">{{ a.name }}{{ a.iban ? ' · ' + a.iban.slice(-4) : '' }}</option> }</select></div>
        <label class="btn btn-primary cursor-pointer" [class.opacity-50]="busy()">
          <svg lucideIcon="upload"></svg>Ekstre seç ve yükle
          <input type="file" class="sr-only" accept=".xlsx,.csv,.txt,.sta,.mt940" (change)="upload($any($event.target))" [disabled]="busy() || !accountId" />
        </label>
      </div>
      <div class="alert"><svg lucideIcon="info"></svg><span>Aynı ekstreyi iki kez yüklemekten korkmayın: daha önce işlenen satırlar atlanır. Eşleşme puanı ayarlardaki eşiğin (varsayılan 85) üstündeki satırlar kendiliğinden işlenir.</span></div>

      @if (result(); as r) {
        <div class="grid-cards stagger">
          <div class="card card-pad"><p class="text-sm muted">Yeni satır</p><p class="font-display num text-2xl font-extrabold">{{ r.newLines }}</p></div>
          <div class="card card-pad"><p class="text-sm muted">Kendiliğinden işlenen</p><p class="font-display num text-2xl font-extrabold" style="color:var(--c-success)">{{ r.autoApplied }}</p></div>
          <div class="card card-pad"><p class="text-sm muted">Önceden yüklenmiş</p><p class="font-display num text-2xl font-extrabold">{{ r.skippedDuplicates }}</p></div>
          <div class="card card-pad"><p class="text-sm muted">Karar bekleyen</p><p class="font-display num text-2xl font-extrabold" style="color:var(--c-warning)">{{ waiting().length }}</p></div>
        </div>

        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>Tarih</th><th>Açıklama</th><th class="right">Tutar</th><th>Eşleşme</th><th>Karar</th></tr></thead>
            <tbody>
              @for (l of lines(); track l.lineId) {
                <tr [style.opacity]="l.matchStatus === 3 || l.matchStatus === 4 ? .6 : 1">
                  <td class="whitespace-nowrap">{{ l.transactionDate | trDate }}</td>
                  <td class="max-w-xs"><p class="truncate font-semibold">{{ l.counterpartyName ?? '—' }}</p><p class="text-xs muted truncate">{{ l.description }}</p></td>
                  <td class="right num font-bold whitespace-nowrap" [style.color]="l.direction === 1 ? 'var(--c-success)' : 'var(--c-danger)'">{{ l.direction === 1 ? '+' : '−' }}{{ l.amountMinorUnits | money }}</td>
                  <td>
                    @if (l.matchStatus === 3) { <span class="chip chip-success">İşlendi</span> }
                    @else if (l.matchStatus === 4) { <span class="chip">Yok sayıldı</span> }
                    @else if (l.matchedNoticeId) { <span class="chip chip-info">Bildirimle eşleşti</span> }
                    @else if (l.suggestedUnitLabel || l.suggestedExpenseCategory) { <span class="chip" [class.chip-success]="l.matchScore >= 85" [class.chip-warning]="l.matchScore < 85">{{ l.suggestedUnitLabel ?? l.suggestedExpenseCategory }} · {{ l.matchScore }}</span> }
                    @else { <span class="chip chip-danger">Eşleşmedi</span> }
                  </td>
                  <td class="min-w-56">
                    @if (l.matchStatus !== 3 && l.matchStatus !== 4) {
                      <div class="row gap-2">
                        @if (l.direction === 1) {
                          <select class="select !min-h-9 text-sm flex-1" [(ngModel)]="d(l).unitId" [disabled]="d(l).ignore" aria-label="Daire">
                            <option value="">Daire seçin</option>@for (u of units(); track u.id) { <option [value]="u.id">{{ u.blockName }} / {{ u.unitNumber }}</option> }</select>
                        } @else {
                          <select class="select !min-h-9 text-sm flex-1" [(ngModel)]="d(l).category" [disabled]="d(l).ignore" aria-label="Gider kategorisi">
                            <option value="">Kategori seçin</option>@for (c of categories; track c) { <option>{{ c }}</option> }</select>
                        }
                        <label class="check text-xs" title="Bir dahaki sefere bu karşı tarafı aynı şekilde eşleştir"><input type="checkbox" [(ngModel)]="d(l).rule" [disabled]="d(l).ignore" />Hatırla</label>
                        <label class="check text-xs"><input type="checkbox" [(ngModel)]="d(l).ignore" />Atla</label>
                      </div>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        @if (waiting().length > 0) {
          <div class="card card-pad row sticky bottom-20 lg:bottom-4">
            <p class="flex-1 text-sm">Seçtiğiniz satırlar tahsilat ya da gider olarak işlenir; havale bildirimi eşleşenler bildirimi onaylar.</p>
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
  readonly categories = EXPENSE_CATEGORIES;
  readonly accounts = signal<Account[]>([]);
  readonly structure = signal<Structure | null>(null);
  readonly result = signal<StatementImport | null>(null);
  readonly lines = signal<StatementLine[]>([]);
  readonly busy = signal(false);
  private decisions = new Map<string, Decision>();
  accountId = '';

  readonly bankAccounts = computed(() => this.accounts().filter(a => a.accountType === 2 && a.isActive));
  readonly units = computed(() => (this.structure()?.blocks ?? []).flatMap(b => b.units));
  readonly waiting = computed(() => this.lines().filter(l => l.matchStatus === BankLineMatchStatus.Unmatched || l.matchStatus === BankLineMatchStatus.Suggested));

  constructor() {
    effect(() => {
      if (!this.session.propertyId()) return;
      this.api.accounts().subscribe(a => { this.accounts.set(a); this.accountId ||= this.bankAccounts()[0]?.id ?? ''; });
      this.api.structure().subscribe(s => this.structure.set(s));
    });
  }

  d(l: StatementLine): Decision {
    let x = this.decisions.get(l.lineId);
    if (!x) { x = { unitId: l.suggestedUnitId ?? '', category: l.suggestedExpenseCategory ?? '', ignore: false, rule: false }; this.decisions.set(l.lineId, x); }
    return x;
  }

  upload(input: HTMLInputElement): void {
    const file = input.files?.[0]; input.value = '';
    if (!file) return;
    this.busy.set(true);
    this.api.uploadStatement(this.accountId, file).subscribe({
      next: r => { this.busy.set(false); this.decisions.clear(); this.result.set(r); this.lines.set(r.lines); this.toast.success(`${r.newLines} satır okundu, ${r.autoApplied} satır kendiliğinden işlendi.`); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e, 'Ekstre okunamadı. Bankanızın Excel ya da CSV çıktısını deneyin.')); }
    });
  }

  apply(): void {
    const decisions = this.waiting().map(l => { const x = this.d(l); return { lineId: l.lineId, targetUnitId: l.direction === BankLineDirection.In && x.unitId ? x.unitId : null,
      expenseCategory: l.direction === BankLineDirection.Out && x.category ? x.category : null, ignore: x.ignore, saveAsRule: x.rule }; })
      .filter(x => x.ignore || x.targetUnitId || x.expenseCategory);
    if (decisions.length === 0) { this.toast.info('Önce satırlar için daire ya da kategori seçin.'); return; }
    this.busy.set(true);
    this.api.applyStatement(this.result()!.importId, decisions).subscribe({
      next: r => { this.busy.set(false); this.toast.success(`${r.payments} tahsilat, ${r.expenses} gider işlendi; ${r.linkedToNotices} bildirim onaylandı.`);
        this.api.statementLines(this.result()!.importId).subscribe(l => this.lines.set(l)); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
}
