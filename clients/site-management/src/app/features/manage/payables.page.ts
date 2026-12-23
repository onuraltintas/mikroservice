import { Component, computed, effect, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { Account, ExpenseCategory, InvoiceScan, Payable, PayableCandidate, PayableFile, RecurringPayable } from '../../core/models';
import { date as fmtDate, money, parseMoney, saveBlob, thisPeriod, todayIso } from '../../core/format';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { ConfirmService } from '../../ui/confirm.service';
import { EmptyStateComponent } from '../../ui/empty-state.component';
import { ModalComponent } from '../../ui/modal.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { MoneyPipe, TrDatePipe } from '../../ui/pipes';
import { StatCardComponent } from '../../ui/stat-card.component';

type Tab = 'open' | 'paid' | 'cancelled' | 'all';

/**
 * 16.12.2026: the site's own bills (salary, accountant, elevator maintenance…) before they are paid. "Öde" writes the expense;
 * an expense from the bank statement with the same payee and amount closes the bill by itself. Managers are reminded 3 days
 * before, on the day and when a bill is late (in the panel's notifications and by e-mail).
 */
@Component({
  selector: 'app-payables',
  imports: [FormsModule, LucideDynamicIcon, PageHeaderComponent, EmptyStateComponent, ModalComponent, StatCardComponent, MoneyPipe, TrDatePipe],
  styles: [`
    .input-warn { border-color: var(--c-warning); box-shadow: 0 0 0 3px color-mix(in srgb, var(--c-warning) 22%, transparent); }
    .warn-tag { margin-left: .35rem; font-size: .7rem; font-weight: 700; color: var(--c-warning); text-transform: none; }
  `],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page relative" (dragover)="dragOver($event)" (dragleave)="dragging.set(false)" (drop)="drop($event)">
      @if (dragging()) {
        <div class="absolute inset-0 z-20 grid place-items-center rounded-2xl border-2 border-dashed border-[var(--c-brand)] bg-[var(--c-surface)]/90 pointer-events-none">
          <p class="font-bold text-lg"><svg lucideIcon="upload" class="inline size-5 -mt-1"></svg> Faturayı bırakın</p>
        </div>
      }
      <input #billInput type="file" class="sr-only" accept=".pdf,.xml,.jpg,.jpeg,.png,application/pdf,application/xml,text/xml,image/jpeg,image/png" (change)="pickBill($event)" aria-hidden="true" tabindex="-1" />
      <app-page-header title="Ödenecekler" subtitle="Sitenin ödeyeceği faturalar, maaşlar ve bakımlar; son ödeme günü yaklaşınca hatırlatılır" icon="calendar-clock" module="m-finance">
        @if (session.isManager()) {
          <button class="btn btn-secondary" (click)="openRecurring()"><svg lucideIcon="repeat"></svg>Her ay gelenler</button>
          <button class="btn btn-secondary" (click)="openNew()"><svg lucideIcon="plus"></svg>Elle ekle</button>
          <button class="btn btn-primary" (click)="billInput.click()" [disabled]="scanning()" title="PDF, e-fatura XML ya da fotoğraf; sayfaya sürükleyip de bırakabilirsiniz">
            <svg [lucideIcon]="scanning() ? 'hourglass' : 'upload'"></svg>{{ scanning() ? 'Fatura okunuyor…' : 'Fatura yükle' }}</button>
        }
      </app-page-header>

      <section class="grid grid-cols-2 lg:grid-cols-4 gap-3 sm:gap-4">
        <app-stat label="Ödenecek toplam" [value]="fmt(open().reduce(sum, 0))" [hint]="open().length + ' kayıt'" icon="calendar-clock" module="m-finance" />
        <app-stat label="Gecikmiş" [value]="fmt(overdue().reduce(sum, 0))" [hint]="overdue().length + ' kayıt'" icon="triangle-exclamation-point" module="m-ticket" [tone]="overdue().length ? 'danger' : null" />
        <app-stat label="7 gün içinde" [value]="fmt(week().reduce(sum, 0))" [hint]="week().length + ' kayıt'" icon="hourglass" module="m-notice" [tone]="week().length ? 'warning' : null" />
        <app-stat label="Bu ay ödenen" [value]="fmt(paidThisMonth())" icon="circle-check" module="m-payment" />
      </section>

      <div class="card card-pad row items-end gap-3">
        <div class="segmented" role="group" aria-label="Durum">
          @for (t of tabs; track t.key) {
            <button [class.active]="tab() === t.key" (click)="tab.set(t.key)" [attr.aria-pressed]="tab() === t.key">{{ t.label }} <span class="num muted">{{ count(t.key) }}</span></button>
          }
        </div>
        <span class="spacer"></span>
        <div class="field min-w-40"><label for="pm">Son ödeme ayı</label><input id="pm" class="input" type="month" [ngModel]="month()" (ngModelChange)="month.set($event)" /></div>
        <div class="field min-w-[14rem]"><label for="pq">Ara</label><input id="pq" class="input" type="search" [ngModel]="q()" (ngModelChange)="q.set($event)" placeholder="Kime, gider türü ya da başlık" /></div>
      </div>

      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>Son ödeme</th><th>Kime</th><th>Ne için</th><th class="right">Tutar</th><th class="right">Kalan</th><th>Durum</th><th></th></tr></thead>
          <tbody>
            @if (!loaded()) { <tr><td colspan="7"><div class="skeleton h-24"></div></td></tr> }
            @for (p of rows(); track p.id) {
              <tr [style.opacity]="p.status === 'cancelled' ? .55 : 1">
                <td class="whitespace-nowrap">{{ p.dueDate | trDate }}
                  @if (p.status === 'open' || p.status === 'partial') { <span class="block text-xs font-semibold" [style.color]="p.isOverdue ? 'var(--c-danger)' : p.daysToDue <= 3 ? 'var(--c-warning)' : 'var(--c-text-muted)'">{{ dueText(p) }}</span> }</td>
                <td class="max-w-48"><p class="font-semibold truncate" [title]="p.payeeName">{{ p.payeeName }}</p>@if (p.recurringPayableId) { <p class="text-xs muted"><svg lucideIcon="repeat" class="size-3 inline -mt-0.5"></svg> Her ay</p> }</td>
                <td class="max-w-sm"><span class="chip">{{ p.category }}</span><p class="text-sm mt-1 line-clamp-2" [title]="p.title">{{ p.title }}</p>
                  @if (p.invoiceNumber) { <p class="text-xs muted">Fatura no {{ p.invoiceNumber }}</p> }</td>
                <td class="right num">{{ p.amountMinorUnits | money }}</td>
                <td class="right num font-bold">@if (p.status === 'cancelled') { <span class="muted">—</span> } @else { {{ p.remainingMinorUnits | money }} }</td>
                <td><span class="chip" [class]="statusChip(p)">{{ statusText(p) }}</span></td>
                <td class="right whitespace-nowrap">
                  @if (session.isManager() && (p.status === 'open' || p.status === 'partial')) {
                    <button class="btn btn-primary btn-sm" (click)="openPay(p)" [attr.aria-label]="p.payeeName + ' öde'">Öde</button>
                    <button class="btn btn-ghost btn-sm" (click)="openLink(p)" [attr.aria-label]="p.payeeName + ' için kayıtlı gideri bağla'" title="Ödendi, gider zaten kayıtlı (ekstreden gelmiş olabilir)"><svg lucideIcon="check-check"></svg></button>
                    <button class="btn btn-ghost btn-sm" (click)="openEdit(p)" [attr.aria-label]="p.payeeName + ' düzenle'"><svg lucideIcon="pencil"></svg></button>
                    <button class="btn btn-ghost btn-sm" (click)="openFiles(p)" [attr.aria-label]="p.payeeName + ' fatura dosyaları'" title="Fatura dosyaları"><svg lucideIcon="paperclip"></svg>@if (p.files?.length) { <span class="num text-xs">{{ p.files!.length }}</span> }</button>
                    @if (!p.paidMinorUnits) { <button class="btn btn-ghost btn-sm" (click)="cancel(p)" [attr.aria-label]="p.payeeName + ' iptal et'"><svg lucideIcon="ban"></svg></button> }
                  } @else if (p.payments.length) {
                    <span class="text-xs muted">{{ p.payments[p.payments.length - 1].paidOn | trDate }} ödendi</span>
                  }
                  @if (p.status !== 'open' && p.status !== 'partial' && p.files?.length) {
                    <button class="btn btn-ghost btn-sm" (click)="openFiles(p)" [attr.aria-label]="p.payeeName + ' fatura dosyaları'"><svg lucideIcon="paperclip"></svg><span class="num text-xs">{{ p.files!.length }}</span></button>
                  }
                </td>
              </tr>
            } @empty {
              @if (loaded()) { <tr><td colspan="7"><app-empty [title]="tab() === 'open' ? 'Ödenecek bir şey yok' : 'Kayıt yok'" text="Faturaları, maaşları ve bakımları son ödeme tarihiyle ekleyin; zamanı gelince hatırlatılır." icon="calendar-clock" module="m-finance" /></td></tr> }
            }
          </tbody>
        </table>
      </div>
    </div>

    <!-- New or edited bill -->
    <app-modal [open]="formOpen()" [title]="editing() ? 'Ödeneceği düzenle' : scan() ? 'Faturadan ödenecek' : 'Ödenecek ekle'" [subtitle]="scan()?.fileName ?? null" (closed)="formOpen.set(false)">
      <div class="stack">
        @if (scan(); as s) {
          <div class="card p-3 row gap-2 items-start" [style.border-color]="s.uncertain.length || s.message ? 'var(--c-warning)' : 'var(--c-success)'">
            <svg [lucideIcon]="s.uncertain.length || s.message ? 'triangle-exclamation-point' : 'circle-check'" class="size-5 shrink-0 mt-0.5"
                 [style.color]="s.uncertain.length || s.message ? 'var(--c-warning)' : 'var(--c-success)'"></svg>
            <div class="flex-1 min-w-0 text-sm">
              <p class="font-semibold">{{ sourceText(s.source) }}@if (s.knownVendor) { · <span style="color:var(--c-success)">tanınan firma</span> }</p>
              @if (s.message) { <p class="muted">{{ s.message }}</p> }
              @if (s.taxNumber || s.subscriberNo) { <p class="text-xs muted">@if (s.taxNumber) { VKN {{ s.taxNumber }} } @if (s.subscriberNo) { · Abone/sözleşme no {{ s.subscriberNo }} }</p> }
            </div>
          </div>
          @if (s.duplicatePayableId) {
            <p class="text-sm font-semibold" style="color:var(--c-danger)"><svg lucideIcon="triangle-exclamation-point" class="inline size-4 -mt-0.5"></svg> Bu fatura daha önce eklenmiş (aynı fatura no). Yine de kaydedebilirsiniz.</p>
          }
        }
        <div class="grid sm:grid-cols-2 gap-3">
          <div class="field sm:col-span-2"><label for="fp">Kime ödenecek @if (warn('payeeName')) { <span class="warn-tag">kontrol edin</span> }</label><input id="fp" class="input" [class.input-warn]="warn('payeeName')" list="payees" [(ngModel)]="f.payeeName" maxlength="120" placeholder="Ör. Kılıç Asansör" />
            <datalist id="payees">@for (x of payees(); track x) { <option [value]="x"></option> }</datalist></div>
          <div class="field"><label for="fc">Gider türü</label><input id="fc" class="input" list="pcats" [(ngModel)]="f.category" maxlength="80" />
            <datalist id="pcats">@for (c of categories(); track c) { <option [value]="c"></option> }</datalist></div>
          <div class="field"><label for="fa">Tutar (₺) @if (warn('amount')) { <span class="warn-tag">kontrol edin</span> }</label><input id="fa" class="input num" [class.input-warn]="warn('amount')" inputmode="decimal" [(ngModel)]="f.amount" /></div>
          <div class="field sm:col-span-2"><label for="ft">Ne için</label><input id="ft" class="input" [(ngModel)]="f.title" maxlength="180" placeholder="Ör. Aralık asansör bakımı" /></div>
          <div class="field"><label for="fd">Son ödeme tarihi @if (warn('dueDate')) { <span class="warn-tag">kontrol edin</span> }</label><input id="fd" class="input" [class.input-warn]="warn('dueDate')" type="date" [(ngModel)]="f.dueDate" /></div>
          <div class="field"><label for="fi">Fatura no <span class="muted font-normal">(isteğe bağlı)</span> @if (warn('invoiceNumber')) { <span class="warn-tag">kontrol edin</span> }</label><input id="fi" class="input" [class.input-warn]="warn('invoiceNumber')" [(ngModel)]="f.invoiceNumber" maxlength="60" /></div>
          <div class="field sm:col-span-2"><label for="fn">Not <span class="muted font-normal">(isteğe bağlı)</span></label><input id="fn" class="input" [(ngModel)]="f.note" maxlength="400" /></div>
        </div>
        @if (!editing()) {
          <!-- Already paid: the expense is written at once, with the bill attached. -->
          <label class="switch"><input type="checkbox" [(ngModel)]="f.paid" /><span>Ödendi; gider olarak da yaz</span></label>
          @if (f.paid) {
            <div class="grid sm:grid-cols-2 gap-3">
              <div class="field"><label for="fpd">Ödeme tarihi</label><input id="fpd" class="input" type="date" [(ngModel)]="f.paidOn" [max]="today" /></div>
              <div class="field"><label for="fpa">Ödendiği hesap</label><select id="fpa" class="select" [(ngModel)]="f.accountId">@for (a of accounts(); track a.id) { <option [value]="a.id">{{ a.name }}</option> }</select></div>
            </div>
          }
        }
        <div class="row justify-end"><button class="btn btn-ghost" (click)="formOpen.set(false)">Vazgeç</button><button class="btn btn-primary" (click)="saveForm()" [disabled]="busy()">Kaydet</button></div>
      </div>
    </app-modal>

    <!-- Paying a bill writes the expense -->
    <app-modal [open]="!!payOf()" title="Öde" [subtitle]="payOf() ? payOf()!.payeeName + ' · ' + payOf()!.title : null" (closed)="payOf.set(null)">
      <div class="stack">
        <div class="grid sm:grid-cols-2 gap-3">
          <div class="field"><label for="pa">Ödenen tutar (₺)</label><input id="pa" class="input num" inputmode="decimal" [(ngModel)]="pay.amount" aria-describedby="pa-hint" />
            <p id="pa-hint" class="text-xs muted">Kalan {{ (payOf()?.remainingMinorUnits ?? 0) | money }}; bir kısmını da ödeyebilirsiniz.</p></div>
          <div class="field"><label for="pd">Ödeme tarihi</label><input id="pd" class="input" type="date" [(ngModel)]="pay.date" [max]="today" /></div>
          <div class="field sm:col-span-2"><label for="pacc">Ödendiği hesap</label>
            <select id="pacc" class="select" [(ngModel)]="pay.accountId">@for (a of accounts(); track a.id) { <option [value]="a.id">{{ a.name }}</option> }</select></div>
        </div>
        <label class="switch"><input type="checkbox" [(ngModel)]="pay.hasDocument" /><span>Fatura ya da dekont var</span></label>
        @if (!pay.hasDocument) { <div class="field"><label for="pr">Belge neden yok? <span class="muted font-normal">(isteğe bağlı)</span></label><input id="pr" class="input" [(ngModel)]="pay.reason" placeholder="Ör. Fatura sonra gelecek" /></div> }
        <p class="text-xs muted">Ödeme, Giderler'e "{{ payOf()?.category }}" türünde yazılır. Belgeyi oradan ekleyebilirsiniz.</p>
        <div class="row justify-end"><button class="btn btn-ghost" (click)="payOf.set(null)">Vazgeç</button><button class="btn btn-primary" (click)="savePay()" [disabled]="busy()">Ödendi olarak kaydet</button></div>
      </div>
    </app-modal>

    <!-- An expense already in the books pays the bill -->
    <app-modal [open]="!!linkOf()" title="Kayıtlı gideri bağla" subtitle="Ödeme yapılmış ve gider zaten kayıtlıysa (ör. banka ekstresinden) onu seçin; yeni gider yazılmaz" (closed)="linkOf.set(null)">
      <div class="stack">
        <div class="list">
          @for (c of candidates(); track c.expenseId) {
            <div class="list-item py-2">
              <div class="flex-1 min-w-0"><p class="font-semibold truncate" [title]="c.title">{{ c.vendorName || c.title }}@if (c.likely) { <span class="chip chip-success ml-1">Uygun</span> }</p>
                <p class="text-xs muted truncate">{{ c.expenseDate | trDate }} · {{ c.category }}@if (c.vendorName) { · {{ c.title }} }</p></div>
              <span class="num font-bold">{{ c.amountMinorUnits | money }}</span>
              <button class="btn btn-secondary btn-sm" (click)="link(c)" [disabled]="busy()">Bağla</button>
            </div>
          } @empty { <p class="muted text-sm">{{ candidatesLoaded() ? 'Bağlanabilecek gider yok (son ödeme tarihinden 60 gün önce ve sonra, kalan tutardan küçük ya da eşit).' : 'Yükleniyor…' }}</p> }
        </div>
      </div>
    </app-modal>

    <!-- A payable's bill files -->
    <app-modal [open]="!!filesOf()" title="Fatura dosyaları" [subtitle]="filesOf() ? filesOf()!.payeeName + ' · ' + filesOf()!.title : null" (closed)="filesOf.set(null)">
      <div class="stack">
        <div class="list">
          @for (d of filesOf()?.files ?? []; track d.id) {
            <div class="list-item">
              <span class="icon-tile m-announce" style="width:2.25rem;height:2.25rem"><svg [lucideIcon]="d.contentType === 'application/pdf' ? 'file-text' : d.contentType === 'application/xml' ? 'file-code' : 'image'"></svg></span>
              <div class="flex-1 min-w-0"><p class="font-semibold truncate">{{ d.fileName }}</p><p class="text-xs muted">{{ (d.sizeBytes / 1024).toFixed(0) }} KB · {{ d.uploadedAtUtc.slice(0, 10) | trDate }}</p></div>
              <button class="btn btn-ghost btn-sm" (click)="downloadFile(d)" [attr.aria-label]="d.fileName + ' indir'"><svg lucideIcon="download"></svg></button>
            </div>
          } @empty { <p class="muted text-sm">Dosya yok.</p> }
        </div>
        @if (session.isManager()) {
          <label class="btn btn-secondary self-start"><svg lucideIcon="upload"></svg>Dosya ekle (PDF, XML ya da fotoğraf)
            <input type="file" class="sr-only" accept=".pdf,.xml,.jpg,.jpeg,.png,application/pdf,application/xml,text/xml,image/jpeg,image/png" (change)="uploadFile($event)" /></label>
          <p class="text-xs muted">Ödeme yapılınca PDF ve fotoğraflar gidere de belge olarak eklenir.</p>
        }
      </div>
    </app-modal>

    <!-- Monthly bills -->
    <app-modal [open]="recurringOpen()" title="Her ay gelenler" subtitle="Maaş, muhasebe, asansör bakımı gibi her ay ödenenler; her ayın kaydı kendiliğinden açılır" (closed)="recurringOpen.set(false)">
      <div class="stack">
        <div class="list">
          @for (r of recurring(); track r.id) {
            <div class="list-item py-2" [style.opacity]="r.isActive ? 1 : .55">
              <div class="flex-1 min-w-0"><p class="font-semibold truncate">{{ r.payeeName }} · {{ r.amountMinorUnits | money }}@if (!r.isActive) { <span class="chip ml-1">Durduruldu</span> }</p>
                <p class="text-xs muted truncate">{{ r.title }} · {{ r.category }} · her ayın {{ r.dayOfMonth }}. günü</p></div>
              <button class="btn btn-ghost btn-sm" (click)="editRecurring(r)" [attr.aria-label]="r.payeeName + ' düzenle'"><svg lucideIcon="pencil"></svg></button>
            </div>
          } @empty { <p class="muted text-sm">Henüz yok.</p> }
        </div>
        <div class="card p-3 stack">
          <h3>{{ rf.id ? 'Düzenle' : 'Yeni ekle' }}</h3>
          <div class="grid sm:grid-cols-2 gap-3">
            <div class="field sm:col-span-2"><label for="rp">Kime ödenecek</label><input id="rp" class="input" list="payees" [(ngModel)]="rf.payeeName" maxlength="120" /></div>
            <div class="field"><label for="rc">Gider türü</label><input id="rc" class="input" list="pcats" [(ngModel)]="rf.category" maxlength="80" /></div>
            <div class="field"><label for="ra">Aylık tutar (₺)</label><input id="ra" class="input num" inputmode="decimal" [(ngModel)]="rf.amount" /></div>
            <div class="field sm:col-span-2"><label for="rt">Ne için</label><input id="rt" class="input" [(ngModel)]="rf.title" maxlength="160" placeholder="Ör. Görevli maaşı" aria-describedby="rt-hint" />
              <p id="rt-hint" class="text-xs muted">Kayda ay adı eklenir: "Görevli maaşı (Ocak 2027)".</p></div>
            <div class="field"><label for="rd">Ayın kaçında ödenir</label><input id="rd" class="input num" type="number" min="1" max="28" [(ngModel)]="rf.day" /></div>
            <div class="field"><label for="rs">Başlangıç ayı</label><input id="rs" class="input" type="month" [(ngModel)]="rf.start" /></div>
          </div>
          @if (rf.id) { <label class="switch"><input type="checkbox" [(ngModel)]="rf.active" /><span>Devam ediyor (kapatınca yeni ay açılmaz)</span></label> }
          <div class="row justify-end">@if (rf.id) { <button class="btn btn-ghost" (click)="resetRecurring()">Yeni ekle</button> }
            <button class="btn btn-primary" (click)="saveRecurring()" [disabled]="busy()">Kaydet</button></div>
        </div>
      </div>
    </app-modal>
  `
})
export class PayablesPage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  private readonly route = inject(ActivatedRoute);
  readonly today = todayIso();
  readonly tabs: { key: Tab; label: string }[] = [
    { key: 'open', label: 'Ödenecek' }, { key: 'paid', label: 'Ödendi' }, { key: 'cancelled', label: 'İptal' }, { key: 'all', label: 'Tümü' }
  ];
  readonly items = signal<Payable[]>([]);
  readonly loaded = signal(false);
  readonly tab = signal<Tab>('open');
  readonly q = signal('');
  /** 18.12.2026: a month narrows the list to bills due in it (empty = every month). */
  readonly month = signal('');
  readonly busy = signal(false);
  readonly accounts = signal<Account[]>([]);
  readonly categoryRows = signal<ExpenseCategory[]>([]);
  readonly sum = (s: number, p: Payable) => s + p.remainingMinorUnits;

  readonly open = computed(() => this.items().filter(p => p.status === 'open' || p.status === 'partial'));
  readonly overdue = computed(() => this.open().filter(p => p.isOverdue));
  readonly week = computed(() => this.open().filter(p => p.daysToDue >= 0 && p.daysToDue <= 7));
  readonly paidThisMonth = computed(() => {
    const month = thisPeriod();
    return this.items().flatMap(p => p.payments).filter(x => x.paidOn.startsWith(month)).reduce((s, x) => s + x.amountMinorUnits, 0);
  });
  readonly rows = computed(() => {
    const q = this.q().trim().toLocaleLowerCase('tr');
    const m = this.month();
    return this.items().filter(p => this.inTab(p, this.tab()))
      .filter(p => !m || p.dueDate.startsWith(m))
      .filter(p => !q || `${p.payeeName} ${p.category} ${p.title} ${p.invoiceNumber ?? ''} ${p.note ?? ''}`.toLocaleLowerCase('tr').includes(q));
  });
  readonly categories = computed(() => this.categoryRows().filter(c => !c.isHidden).map(c => c.name));
  readonly payees = computed(() => [...new Set([...this.items().map(p => p.payeeName), ...this.recurring().map(r => r.payeeName)])].sort((a, b) => a.localeCompare(b, 'tr')));

  constructor() {
    effect(() => {
      if (!this.session.propertyId()) return;
      this.load();
      this.api.accounts().subscribe(a => this.accounts.set(a.filter(x => x.isActive)));
      this.api.expenseCategories().subscribe(c => this.categoryRows.set(c));
      this.api.recurringPayables().subscribe(r => this.recurring.set(r));
    });
    if (this.route.snapshot.queryParamMap.get('yeni')) queueMicrotask(() => this.openNew());
  }

  /** Reads every bill, 1000 at a time, so the counts and totals never miss the oldest ones (18.12.2026). */
  load(): void { this.readFrom(0, []); }
  private readFrom(skip: number, acc: Payable[]): void {
    this.api.payables('all', undefined, skip, 1000).subscribe({
      next: x => {
        const all = [...acc, ...x];
        if (x.length === 1000) { this.readFrom(skip + 1000, all); return; }
        this.items.set(all); this.loaded.set(true);
      },
      error: e => { this.loaded.set(true); this.toast.error(errorText(e)); }
    });
  }
  private inTab(p: Payable, t: Tab): boolean {
    return t === 'all' || (t === 'open' && (p.status === 'open' || p.status === 'partial')) || p.status === t;
  }
  count(t: Tab): number { const m = this.month(); return this.items().filter(p => this.inTab(p, t) && (!m || p.dueDate.startsWith(m))).length; }
  fmt(v: number): string { return money(v); }
  dueText(p: Payable): string {
    if (p.isOverdue) return `${-p.daysToDue} gün gecikti`;
    if (p.daysToDue === 0) return 'Bugün';
    if (p.daysToDue === 1) return 'Yarın';
    return `${p.daysToDue} gün kaldı`;
  }
  statusText(p: Payable): string {
    return { open: p.isOverdue ? 'Gecikti' : 'Ödenecek', partial: 'Kısmen ödendi', paid: 'Ödendi', cancelled: 'İptal' }[p.status];
  }
  statusChip(p: Payable): string {
    return p.status === 'paid' ? 'chip-success' : p.status === 'cancelled' ? '' : p.isOverdue ? 'chip-danger' : p.status === 'partial' ? 'chip-info' : 'chip-warning';
  }

  // ---- New / edit ----
  readonly formOpen = signal(false);
  readonly editing = signal<Payable | null>(null);
  f = this.emptyForm();
  private emptyForm() {
    return { payeeName: '', category: '', title: '', amount: '', dueDate: todayIso(), invoiceNumber: '', note: '', paid: false, paidOn: todayIso(),
      accountId: this.accounts()[0]?.id ?? '' };
  }
  openNew(): void {
    this.editing.set(null); this.scan.set(null);
    this.f = this.emptyForm();
    this.formOpen.set(true);
  }
  openEdit(p: Payable): void {
    this.editing.set(p); this.scan.set(null);
    this.f = { ...this.emptyForm(), payeeName: p.payeeName, category: p.category, title: p.title, amount: this.tl(p.amountMinorUnits),
      dueDate: p.dueDate, invoiceNumber: p.invoiceNumber ?? '', note: p.note ?? '' };
    this.formOpen.set(true);
  }
  private tl(minor: number): string { return (minor / 100).toLocaleString('tr-TR', { minimumFractionDigits: 2 }); }

  // ---- A bill's file: read it into the form (16.12.2026) ----
  readonly scanning = signal(false);
  readonly dragging = signal(false);
  readonly scan = signal<InvoiceScan | null>(null);
  warn(field: string): boolean { return this.scan()?.uncertain.includes(field) ?? false; }
  sourceText(source: string): string {
    if (source.includes('xml')) return 'e-Fatura XML dosyasından okundu';
    if (source.includes('qr')) return 'Faturanın karekodundan okundu' + (source.includes('+') ? '; kalan alanlar yazısından' : '');
    if (source.includes('pdf')) return 'PDF faturanın yazısından okundu';
    if (source.includes('ocr')) return 'Fotoğraftaki yazıdan okundu';
    return 'Dosya eklendi';
  }
  dragOver(ev: DragEvent): void {
    if (!this.session.isManager() || !ev.dataTransfer?.types.includes('Files')) return;
    ev.preventDefault(); this.dragging.set(true);
  }
  drop(ev: DragEvent): void {
    if (!this.session.isManager()) return;
    ev.preventDefault(); this.dragging.set(false);
    const file = ev.dataTransfer?.files?.[0]; if (file) this.startScan(file);
  }
  pickBill(ev: Event): void {
    const input = ev.target as HTMLInputElement; const file = input.files?.[0]; input.value = '';
    if (file) this.startScan(file);
  }
  private startScan(file: File): void {
    if (file.size > 10 * 1024 * 1024) { this.toast.error('Dosya 10 MB’tan büyük olamaz.'); return; }
    this.scanning.set(true);
    this.api.scanPayable(file).subscribe({
      next: s => {
        this.scanning.set(false); this.editing.set(null); this.scan.set(s);
        const category = s.category ?? '';
        this.f = { ...this.emptyForm(), payeeName: s.payeeName ?? '', category, title: s.title ?? '', amount: s.amountMinorUnits ? this.tl(s.amountMinorUnits) : '',
          dueDate: s.dueDate ?? '', invoiceNumber: s.invoiceNumber ?? '' };
        this.formOpen.set(true);
      },
      error: e => { this.scanning.set(false); this.toast.error(errorText(e, 'Fatura okunamadı.')); }
    });
  }

  // ---- Files of a payable ----
  readonly filesOf = signal<Payable | null>(null);
  openFiles(p: Payable): void { this.filesOf.set(p); }
  downloadFile(d: PayableFile): void {
    this.api.download(this.api.payableFileUrl(d.id)).subscribe({ next: b => saveBlob(b, d.fileName), error: e => this.toast.error(errorText(e)) });
  }
  uploadFile(ev: Event): void {
    const p = this.filesOf(); const input = ev.target as HTMLInputElement; const file = input.files?.[0]; input.value = '';
    if (!p || !file) return;
    this.api.addPayableFile(p.id, file).subscribe({
      next: d => { this.filesOf.set({ ...p, files: [...(p.files ?? []), d] }); this.toast.success('Dosya eklendi.'); this.load(); },
      error: e => this.toast.error(errorText(e, 'Dosya yüklenemedi.'))
    });
  }
  saveForm(): void {
    const amount = parseMoney(this.f.amount);
    if (!this.f.payeeName.trim() || !this.f.category.trim() || !amount || !this.f.dueDate) { this.toast.error('Kime, gider türü, tutar ve son ödeme tarihi zorunludur.'); return; }
    const scan = this.scan();
    const body = { payeeName: this.f.payeeName.trim(), category: this.f.category.trim(), title: this.f.title.trim() || this.f.category.trim(), amountMinorUnits: amount,
      dueDate: this.f.dueDate, invoiceNumber: this.f.invoiceNumber.trim() || null, note: this.f.note.trim() || null, fileIds: scan ? [scan.fileId] : undefined };
    const edit = this.editing();
    const payNow = !edit && this.f.paid;
    if (payNow && !this.f.accountId) { this.toast.error('Ödendiği hesabı seçin.'); return; }
    this.busy.set(true);
    const done = (text: string) => { this.busy.set(false); this.formOpen.set(false); this.scan.set(null); this.toast.success(text); this.load(); };
    (edit ? this.api.updatePayable(edit.id, body) : this.api.createPayable(body)).subscribe({
      next: created => {
        if (!payNow) { done(edit ? 'Kaydedildi.' : `Eklendi; son ödeme gününden (${fmtDate(body.dueDate)}) 3 gün önce hatırlatılır.`); return; }
        this.api.payPayable(created.id, { financialAccountId: this.f.accountId, amountMinorUnits: amount, paidOn: this.f.paidOn, hasDocument: false, noDocumentReason: null }).subscribe({
          next: () => done(scan ? 'Kaydedildi ve ödendi; fatura gidere eklendi.' : 'Kaydedildi ve ödendi; gider yazıldı.'),
          error: e => { done('Kaydedildi ama ödeme yazılamadı.'); this.toast.error(errorText(e)); }
        });
      },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
  async cancel(p: Payable): Promise<void> {
    const r = await this.confirm.ask({ title: 'İptal edilsin mi?', text: `${p.payeeName} · ${p.title} · ${money(p.amountMinorUnits)}. Kayıt silinmez, "İptal" sekmesinde kalır.`, reasonLabel: 'Gerekçe', danger: true, confirmText: 'İptal et' });
    if (!r.ok) return;
    this.api.cancelPayable(p.id, r.reason).subscribe({ next: () => { this.toast.success('İptal edildi.'); this.load(); }, error: e => this.toast.error(errorText(e)) });
  }

  // ---- Pay ----
  readonly payOf = signal<Payable | null>(null);
  pay = { amount: '', date: todayIso(), accountId: '', hasDocument: false, reason: '' };
  openPay(p: Payable): void {
    this.pay = { amount: (p.remainingMinorUnits / 100).toLocaleString('tr-TR', { minimumFractionDigits: 2 }), date: todayIso(),
      accountId: this.pay.accountId || this.accounts()[0]?.id || '', hasDocument: false, reason: '' };
    this.payOf.set(p);
  }
  savePay(): void {
    const p = this.payOf(); const amount = parseMoney(this.pay.amount);
    if (!p || !amount) { this.toast.error('Tutarı yazın.'); return; }
    if (amount > p.remainingMinorUnits) { this.toast.error(`Kalan tutardan (${money(p.remainingMinorUnits)}) fazla ödenemez.`); return; }
    this.busy.set(true);
    this.api.payPayable(p.id, { financialAccountId: this.pay.accountId, amountMinorUnits: amount, paidOn: this.pay.date, hasDocument: this.pay.hasDocument,
      noDocumentReason: this.pay.hasDocument ? null : this.pay.reason.trim() || null }).subscribe({
      next: x => { this.busy.set(false); this.payOf.set(null); this.toast.success(x.status === 'paid' ? 'Ödendi; gider yazıldı.' : `Ödeme yazıldı; ${money(x.remainingMinorUnits)} kaldı.`); this.load(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  // ---- Link an expense ----
  readonly linkOf = signal<Payable | null>(null);
  readonly candidates = signal<PayableCandidate[]>([]);
  readonly candidatesLoaded = signal(false);
  openLink(p: Payable): void {
    this.candidates.set([]); this.candidatesLoaded.set(false); this.linkOf.set(p);
    this.api.payableCandidates(p.id).subscribe({ next: c => { this.candidates.set(c); this.candidatesLoaded.set(true); }, error: e => { this.candidatesLoaded.set(true); this.toast.error(errorText(e)); } });
  }
  link(c: PayableCandidate): void {
    const p = this.linkOf(); if (!p) return;
    this.busy.set(true);
    this.api.linkPayableExpense(p.id, c.expenseId).subscribe({
      next: x => { this.busy.set(false); this.linkOf.set(null); this.toast.success(x.status === 'paid' ? 'Gider bağlandı; ödendi.' : `Gider bağlandı; ${money(x.remainingMinorUnits)} kaldı.`); this.load(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  // ---- Monthly bills ----
  readonly recurringOpen = signal(false);
  readonly recurring = signal<RecurringPayable[]>([]);
  rf = { id: '', payeeName: '', category: '', title: '', amount: '', day: 5, start: thisPeriod(), active: true };
  openRecurring(): void { this.resetRecurring(); this.api.recurringPayables().subscribe(r => this.recurring.set(r)); this.recurringOpen.set(true); }
  resetRecurring(): void { this.rf = { id: '', payeeName: '', category: '', title: '', amount: '', day: 5, start: thisPeriod(), active: true }; }
  editRecurring(r: RecurringPayable): void {
    this.rf = { id: r.id, payeeName: r.payeeName, category: r.category, title: r.title, amount: (r.amountMinorUnits / 100).toLocaleString('tr-TR', { minimumFractionDigits: 2 }),
      day: r.dayOfMonth, start: r.startPeriod, active: r.isActive };
  }
  saveRecurring(): void {
    const amount = parseMoney(this.rf.amount); const day = Number(this.rf.day);
    if (!this.rf.payeeName.trim() || !this.rf.category.trim() || !this.rf.title.trim() || !amount) { this.toast.error('Kime, gider türü, ne için ve tutar zorunludur.'); return; }
    if (!(day >= 1 && day <= 28)) { this.toast.error('Ödeme günü 1 ile 28 arasında olmalıdır.'); return; }
    this.busy.set(true);
    this.api.saveRecurringPayable(this.rf.id || null, { payeeName: this.rf.payeeName.trim(), category: this.rf.category.trim(), title: this.rf.title.trim(),
      amountMinorUnits: amount, dayOfMonth: day, startPeriod: this.rf.start, isActive: this.rf.active }).subscribe({
      next: () => {
        this.busy.set(false); this.toast.success(this.rf.id ? 'Kaydedildi.' : 'Eklendi; bu ayın kaydı açıldı.');
        this.resetRecurring(); this.api.recurringPayables().subscribe(r => this.recurring.set(r)); this.load();
      },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
}
