import { Component, computed, effect, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { Account, Expense, ExpenseCategory, ExpenseFile } from '../../core/models';
import { money, parseMoney, saveBlob, todayIso } from '../../core/format';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { ConfirmService } from '../../ui/confirm.service';
import { EmptyStateComponent } from '../../ui/empty-state.component';
import { ModalComponent } from '../../ui/modal.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { MoneyPipe, TrDatePipe } from '../../ui/pipes';

const CATEGORIES = ['Elektrik', 'Su', 'Doğalgaz', 'Temizlik', 'Güvenlik', 'Asansör bakım', 'Bahçe', 'Personel maaş', 'SGK', 'Sigorta', 'Banka masrafı', 'Tamir-bakım', 'Kırtasiye', 'Diğer'];

@Component({
  selector: 'app-expenses',
  imports: [FormsModule, LucideDynamicIcon, PageHeaderComponent, EmptyStateComponent, ModalComponent, MoneyPipe, TrDatePipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page">
      <app-page-header title="Giderler" subtitle="Faturalar, maaşlar ve bakım; belgesiz giderler denetim raporunda ayrıca listelenir" icon="banknote" module="m-announce">
        <button class="btn btn-secondary" (click)="excel()"><svg lucideIcon="file-spreadsheet"></svg>Excel</button>
        @if (session.isManager()) { <button class="btn btn-secondary" (click)="openTypes()"><svg lucideIcon="layers"></svg>Gider türleri</button>
          <button class="btn btn-primary" (click)="openNew()"><svg lucideIcon="plus"></svg>Gider ekle</button> }
      </app-page-header>

      <div class="card card-pad row items-end">
        <div class="field"><label for="ff">Başlangıç</label><input id="ff" class="input" type="date" [(ngModel)]="from" (ngModelChange)="load()" /></div>
        <div class="field"><label for="ft">Bitiş</label><input id="ft" class="input" type="date" [(ngModel)]="to" (ngModelChange)="load()" /></div>
        <div class="field min-w-40"><label for="fc">Kategori</label><select id="fc" class="select" [(ngModel)]="fCategory" (ngModelChange)="load()"><option [ngValue]="null">Hepsi</option>@for (c of categoryRows(); track c.name) { <option [ngValue]="c.name">{{ c.name }}</option> }</select></div>
        <div class="field"><label for="fd">Belge</label><select id="fd" class="select" [(ngModel)]="doc" (ngModelChange)="load()"><option [ngValue]="null">Hepsi</option><option [ngValue]="true">Belgeli</option><option [ngValue]="false">Belgesiz</option></select></div>
        <div class="field min-w-48 flex-1"><label for="fq">Ara</label><input id="fq" class="input" type="search" [ngModel]="q()" (ngModelChange)="q.set($event)" placeholder="Açıklama, firma ya da kategori" /></div>
        <div class="text-right"><p class="text-sm muted">{{ live().length }} gider</p><p class="font-display num text-xl font-extrabold">{{ total() | money }}</p></div>
      </div>

      <div class="table-wrap">
        <table class="table">
          <thead><tr><th>Tarih</th><th>Kategori</th><th>Açıklama</th><th>Hesap</th><th>Belge</th><th class="right">Tutar</th><th></th></tr></thead>
          <tbody>
            @for (x of shown(); track x.id) {
              <tr [style.opacity]="x.isReversed ? .5 : 1">
                <td class="whitespace-nowrap">{{ x.expenseDate | trDate }}</td>
                <td>@if (session.isManager() && !x.isReversed) {
                    <button type="button" class="chip cursor-pointer hover:ring-1 hover:ring-[var(--c-border-strong)]" (click)="editCategory(x)" [attr.aria-label]="x.category + ' kategorisini değiştir'" title="Kategoriyi değiştir">{{ x.category }}<svg lucideIcon="pencil" class="w-3 h-3 opacity-60"></svg></button>
                  } @else { <span class="chip">{{ x.category }}</span> }</td>
                <!-- 16.12.2026: a bank text as title (older statement expenses) is shown under the payee, two lines at most. -->
                <td class="max-w-sm">@if (x.vendorName && x.title !== x.vendorName && x.title.length > 60) {
                    <p class="font-semibold">{{ x.vendorName }}</p><p class="text-xs muted line-clamp-2" [title]="x.title">{{ x.title }}</p>
                  } @else {
                    <p class="font-semibold line-clamp-2" [title]="x.title">{{ x.title }}</p>@if (x.vendorName && x.vendorName !== x.title) { <p class="text-xs muted">{{ x.vendorName }}</p> }
                  }</td>
                <td class="text-sm max-w-48"><span class="block truncate" [title]="accountName(x.financialAccountId)">{{ accountName(x.financialAccountId) }}</span></td>
                <td>@if (x.hasDocument) { <span class="chip chip-success">Var</span> } @else { <span class="chip chip-warning" [title]="x.noDocumentReason ?? ''">Yok</span> }
                  @if (x.sharedWithResidents) { <span class="chip chip-info" title="Malik ve kiracılar görüyor">Sakinlere açık</span> }</td>
                <td class="right num font-bold">@if (x.isReversed) { <s>{{ x.amountMinorUnits | money }}</s> } @else { {{ x.amountMinorUnits | money }} }</td>
                <td class="right whitespace-nowrap">
                  <button class="btn btn-ghost btn-sm" (click)="openDocs(x)" aria-label="Belgeler"><svg lucideIcon="paperclip"></svg></button>
                  @if (session.isManager() && !x.isReversed) {
                    <button class="btn btn-ghost btn-sm" (click)="editDetails(x)" aria-label="Başlığı ve kime ödendiğini düzenle" title="Düzenle"><svg lucideIcon="pencil"></svg></button>
                    @if (!x.hasDocument) { <button class="btn btn-ghost btn-sm" (click)="markDoc(x)" title="Belge geldi"><svg lucideIcon="file-text"></svg></button> }
                    @if (x.ledgerEntryId) { <button class="btn btn-ghost btn-sm" (click)="reverse(x)" aria-label="Gideri iptal et"><svg lucideIcon="rotate-ccw"></svg></button> }
                  }
                </td>
              </tr>
            } @empty { <tr><td colspan="7"><app-empty title="Gider yok" icon="banknote" module="m-announce" /></td></tr> }
          </tbody>
        </table>
      </div>
    </div>

    <app-modal [open]="open()" title="Gider ekle" (closed)="open.set(false)">
      <div class="stack">
        <div class="grid sm:grid-cols-2 gap-3">
          <div class="field"><label for="ec">Kategori</label><input id="ec" class="input" list="cats" [(ngModel)]="category" /><datalist id="cats">@for (c of allCategories(); track c) { <option [value]="c"></option> }</datalist></div>
          <div class="field"><label for="ea">Tutar (₺)</label><input id="ea" class="input num" inputmode="decimal" [(ngModel)]="amount" /></div>
          <div class="field sm:col-span-2"><label for="et">Açıklama</label><input id="et" class="input" [(ngModel)]="title" placeholder="Ör. Kasım ortak alan elektrik faturası" maxlength="200" /></div>
          <div class="field"><label for="ev">Tedarikçi</label><input id="ev" class="input" [(ngModel)]="vendor" /></div>
          <div class="field"><label for="ed">Tarih</label><input id="ed" class="input" type="date" [(ngModel)]="date" [max]="today" /></div>
          <div class="field sm:col-span-2"><label for="eacc">Ödendiği hesap</label><select id="eacc" class="select" [(ngModel)]="accountId">@for (a of accounts(); track a.id) { <option [value]="a.id">{{ a.name }}</option> }</select></div>
        </div>
        <label class="switch"><input type="checkbox" [(ngModel)]="hasDocument" /><span>Fatura ya da fiş var</span></label>
        @if (!hasDocument) { <div class="field"><label for="er">Belge neden yok?</label><input id="er" class="input" [(ngModel)]="reason" placeholder="Ör. Fatura sonra gelecek" /></div> }
        @else {
          <!-- 15.12.2026: the bill itself (PDF or photo) can be attached while the expense is entered. -->
          <div class="field"><label for="ef">Fatura ya da fiş <span class="muted font-normal">(PDF ya da fotoğraf, isteğe bağlı)</span></label>
            <input id="ef" class="input" type="file" accept="application/pdf,image/jpeg,image/png" (change)="newFile = $any($event.target).files?.[0] ?? null" /></div>
          <label class="switch"><input type="checkbox" [(ngModel)]="newShare" /><span>Malik ve kiracılar görsün (yakıt, elektrik, su faturası gibi)</span></label>
        }
        <div class="row justify-end sticky bottom-0 -mx-5 -mb-5 px-5 py-3 border-t border-[var(--c-border)] bg-[var(--c-surface)]"><button class="btn btn-ghost" (click)="open.set(false)">Vazgeç</button><button class="btn btn-primary" (click)="save()" [disabled]="busy()">Kaydet</button></div>
      </div>
    </app-modal>
    <!-- 16.12.2026: the site's expense categories: add, rename, merge, hide, delete when unused. -->
    <app-modal [open]="typesOpen()" title="Gider türleri" subtitle="Yeniden adlandırınca ya da birleştirince giderler ve banka ekstresi ezberi de yeni ada geçer" (closed)="typesOpen.set(false)">
      <div class="stack">
        <div class="row gap-2">
          <input class="input flex-1" [(ngModel)]="newType" maxlength="80" placeholder="Yeni gider türü, ör. Muhasebe" aria-label="Yeni gider türü" (keyup.enter)="addType()" />
          <button class="btn btn-secondary" (click)="addType()" [disabled]="busy() || !newType.trim()"><svg lucideIcon="plus"></svg>Ekle</button>
        </div>
        <div class="list">
          @for (c of categoryRows(); track c.name) {
            <div class="list-item py-2" [style.opacity]="c.isHidden ? .6 : 1">
              @if (renaming() === c.name) {
                <input class="input flex-1 min-w-0" list="cats3" [(ngModel)]="renameTo" maxlength="80" [attr.aria-label]="c.name + ' için yeni ad'" (keyup.enter)="saveRename(c)" (keydown.escape)="$event.preventDefault(); $event.stopPropagation(); renaming.set(null)" />
                <datalist id="cats3">@for (o of categoryRows(); track o.name) { @if (o.name !== c.name) { <option [value]="o.name"></option> } }</datalist>
                <button class="btn btn-primary btn-sm" (click)="saveRename(c)" [disabled]="busy() || !renameTo.trim()">Kaydet</button>
                <button class="btn btn-ghost btn-sm" (click)="renaming.set(null)">Vazgeç</button>
              } @else {
                <div class="flex-1 min-w-0"><p class="font-semibold truncate">{{ c.name }}@if (c.isHidden) { <span class="chip ml-1">Gizli</span> }</p>
                  <p class="text-xs muted">{{ c.expenseCount ? c.expenseCount + ' gider · ' + money(c.totalMinorUnits) : 'Henüz gider yok' }}</p></div>
                <button class="btn btn-ghost btn-sm" (click)="startRename(c)" [attr.aria-label]="c.name + ' adını değiştir ya da birleştir'" title="Yeniden adlandır / birleştir"><svg lucideIcon="pencil"></svg></button>
                <button class="btn btn-ghost btn-sm" (click)="toggleHidden(c)" [attr.aria-label]="c.isHidden ? c.name + ' türünü göster' : c.name + ' türünü gizle'" [title]="c.isHidden ? 'Listelerde göster' : 'Listelerde gizle'"><svg [lucideIcon]="c.isHidden ? 'eye' : 'eye-off'"></svg></button>
                @if (!c.expenseCount) { <button class="btn btn-ghost btn-sm" (click)="deleteType(c)" [attr.aria-label]="c.name + ' türünü sil'" title="Sil"><svg lucideIcon="trash"></svg></button> }
              }
            </div>
          } @empty { <p class="muted text-sm">Henüz gider türü yok.</p> }
        </div>
        <p class="text-xs muted">Gider olan bir tür silinemez: başka bir türün adını yazarak birleştirin ya da gizleyin. Gizli türler eski giderlerde kalır, yeni giderde önerilmez.</p>
      </div>
    </app-modal>
    <!-- 16.12.2026: the text of an expense; amount, date and account change only by reversing and entering it again. -->
    <app-modal [open]="!!detailsOf()" title="Gideri düzenle" [subtitle]="detailsOf() ? (detailsOf()!.expenseDate | trDate) + ' · ' + (detailsOf()!.amountMinorUnits | money) : null" (closed)="detailsOf.set(null)">
      <div class="stack">
        <div class="field"><label for="dt">Başlık</label><input id="dt" class="input" [(ngModel)]="dTitle" maxlength="180" /></div>
        <div class="field"><label for="dv">Kime ödendi</label><input id="dv" class="input" [(ngModel)]="dVendor" maxlength="120" /></div>
        @if (!detailsOf()?.hasDocument) { <div class="field"><label for="dn">Belge neden yok?</label><input id="dn" class="input" [(ngModel)]="dNote" maxlength="240" /></div> }
        <p class="text-xs muted">Tutar, tarih ya da hesap yanlışsa gideri iptal edip yeniden girin; kategori için kategori düğmesini kullanın.</p>
        <div class="row justify-end"><button class="btn btn-ghost" (click)="detailsOf.set(null)">Vazgeç</button><button class="btn btn-primary" (click)="saveDetails()" [disabled]="busy() || !dTitle.trim()">Kaydet</button></div>
      </div>
    </app-modal>
    <app-modal [open]="!!catOf()" title="Kategoriyi değiştir" [subtitle]="catOf()?.title ?? null" (closed)="catOf.set(null)">
      <div class="stack">
        <div class="field"><label for="cc">Kategori</label>
          <input id="cc" class="input" list="cats2" [(ngModel)]="newCategory" maxlength="80" aria-describedby="cc-hint" />
          <datalist id="cats2">@for (c of allCategories(); track c) { <option [value]="c"></option> }</datalist>
          <p id="cc-hint" class="text-xs muted">Gider banka ekstresinden geldiyse aynı fatura bir dahaki ekstrede bu kategoriyle kendiliğinden işlenir.</p></div>
        <div class="row justify-end"><button class="btn btn-ghost" (click)="catOf.set(null)">Vazgeç</button><button class="btn btn-primary" (click)="saveCategory()" [disabled]="busy() || !newCategory.trim()">Kaydet</button></div>
      </div>
    </app-modal>
    <app-modal [open]="!!docsOf()" title="Fiş ve fatura" [subtitle]="docsOf()?.title ?? null" (closed)="docsOf.set(null)">
      <div class="stack">
        <div class="list">
          @for (d of docs(); track d.id) {
            <div class="list-item">
              <span class="icon-tile m-announce" style="width:2.25rem;height:2.25rem"><svg [lucideIcon]="d.contentType === 'application/pdf' ? 'file-text' : 'image'"></svg></span>
              <div class="flex-1 min-w-0"><p class="font-semibold truncate">{{ d.fileName }}</p><p class="text-xs muted">{{ (d.sizeBytes / 1024).toFixed(0) }} KB</p></div>
              <button class="btn btn-ghost btn-sm" (click)="downloadDoc(d)" aria-label="İndir"><svg lucideIcon="download"></svg></button>
              @if (session.isManager()) { <button class="btn btn-ghost btn-sm" (click)="deleteDoc(d)" aria-label="Sil"><svg lucideIcon="trash"></svg></button> }
            </div>
          } @empty { <p class="muted text-sm">Belge yok.</p> }
        </div>
        @if (session.isManager()) {
          <label class="btn btn-secondary self-start"><svg lucideIcon="upload"></svg>Fiş / fatura yükle (PDF ya da fotoğraf)
            <input type="file" accept="application/pdf,image/jpeg,image/png" class="sr-only" (change)="uploadDoc($event)" /></label>
          @if (docs().length) {
            <label class="switch"><input type="checkbox" [checked]="$safeNavigationMigration(docsOf()?.sharedWithResidents)" (change)="share($any($event.target).checked)" />
              <span>Sakinler görsün <span class="muted font-normal">(yakıt, elektrik, su gibi faturalar)</span></span></label>
          }
        }
      </div>
    </app-modal>
  `
})
export class ExpensesPage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  readonly categories = CATEGORIES;
  readonly today = todayIso();
  readonly items = signal<Expense[]>([]);
  readonly accounts = signal<Account[]>([]);
  readonly open = signal(false);
  readonly busy = signal(false);
  /** 18.12.2026: a search over what the dates, category and document filters brought. */
  readonly q = signal('');
  readonly shown = computed(() => {
    const q = this.q().trim().toLocaleLowerCase('tr');
    return q ? this.items().filter(x => `${x.title} ${x.vendorName ?? ''} ${x.category}`.toLocaleLowerCase('tr').includes(q)) : this.items();
  });
  readonly live = computed(() => this.shown().filter(x => !x.isReversed));
  readonly total = computed(() => this.live().reduce((s, x) => s + x.amountMinorUnits, 0));
  from = `${new Date().getFullYear()}-01-01`; to = todayIso(); doc: boolean | null = null; fCategory: string | null = null;
  category = ''; amount = ''; title = ''; vendor = ''; date = todayIso(); accountId = ''; hasDocument = true; reason = '';
  newFile: File | null = null; newShare = false;

  constructor() {
    effect(() => { if (this.session.propertyId()) { this.load(); this.loadCategories(); this.api.accounts().subscribe(a => { this.accounts.set(a.filter(x => x.isActive)); this.accountId ||= this.accounts()[0]?.id ?? ''; }); } });
  }

  load(): void { this.api.expenses({ from: this.from, to: this.to, hasDocument: this.doc ?? undefined, category: this.fCategory ?? undefined }).subscribe(x => this.items.set([...x].sort((a, b) => b.expenseDate.localeCompare(a.expenseDate)))); }
  /** The categories this site already uses first, then the usual ones. */
  readonly categoryRows = signal<ExpenseCategory[]>([]);
  readonly allCategories = computed(() => {
    const own = this.categoryRows().filter(c => !c.isHidden).map(c => c.name);
    return own.length ? own : CATEGORIES;
  });
  readonly money = money;
  readonly typesOpen = signal(false);
  readonly renaming = signal<string | null>(null);
  newType = ''; renameTo = '';
  loadCategories(): void { this.api.expenseCategories().subscribe(c => this.categoryRows.set(c)); }
  openTypes(): void { this.newType = ''; this.renaming.set(null); this.loadCategories(); this.typesOpen.set(true); }
  addType(): void {
    const name = this.newType.trim(); if (!name) return;
    this.busy.set(true);
    this.api.addExpenseCategory(name).subscribe({ next: () => { this.busy.set(false); this.newType = ''; this.toast.success(`"${name}" eklendi.`); this.loadCategories(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); } });
  }
  startRename(c: ExpenseCategory): void { this.renameTo = c.name; this.renaming.set(c.name); }
  async saveRename(c: ExpenseCategory): Promise<void> {
    const to = this.renameTo.trim();
    if (!to || to === c.name) { this.renaming.set(null); return; }
    const target = this.categoryRows().find(x => x.name === to);
    if (target) {
      const r = await this.confirm.ask({ title: `"${c.name}", "${to}" ile birleştirilsin mi?`, text: `${c.expenseCount} gider "${to}" türüne geçer; "${c.name}" listeden kalkar.`, confirmText: 'Birleştir' });
      if (!r.ok) return;
    }
    this.busy.set(true);
    this.api.updateExpenseCategory(c.name, { newName: to }).subscribe({
      next: () => { this.busy.set(false); this.renaming.set(null); this.toast.success(target ? `"${c.name}" → "${to}" birleştirildi.` : `Adı "${to}" oldu.`); this.loadCategories(); this.load(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
  toggleHidden(c: ExpenseCategory): void {
    this.api.updateExpenseCategory(c.name, { isHidden: !c.isHidden }).subscribe({ next: () => this.loadCategories(), error: e => this.toast.error(errorText(e)) });
  }
  async deleteType(c: ExpenseCategory): Promise<void> {
    const r = await this.confirm.ask({ title: `"${c.name}" silinsin mi?`, text: 'Bu türde gider yok; banka ekstresinde bu türe yazılan ezber de silinir.', danger: true, confirmText: 'Sil' });
    if (!r.ok) return;
    this.api.deleteExpenseCategory(c.name).subscribe({ next: () => { this.toast.success(`"${c.name}" silindi.`); this.loadCategories(); }, error: e => this.toast.error(errorText(e)) });
  }
  readonly detailsOf = signal<Expense | null>(null);
  dTitle = ''; dVendor = ''; dNote = '';
  editDetails(x: Expense): void { this.dTitle = x.title; this.dVendor = x.vendorName ?? ''; this.dNote = x.noDocumentReason ?? ''; this.detailsOf.set(x); }
  saveDetails(): void {
    const x = this.detailsOf(); const title = this.dTitle.trim();
    if (!x || !title) return;
    this.busy.set(true);
    this.api.updateExpenseDetails(x.id, { title, vendorName: this.dVendor.trim() || null, noDocumentReason: x.hasDocument ? null : this.dNote.trim() || null }).subscribe({
      next: () => { this.busy.set(false); this.detailsOf.set(null); this.toast.success('Gider güncellendi.'); this.load(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
  readonly catOf = signal<Expense | null>(null);
  newCategory = '';
  editCategory(x: Expense): void { this.newCategory = x.category; this.catOf.set(x); }
  saveCategory(): void {
    const x = this.catOf(); const category = this.newCategory.trim();
    if (!x || !category) return;
    if (category === x.category) { this.catOf.set(null); return; }
    this.busy.set(true);
    this.api.changeExpenseCategory(x.id, category).subscribe({
      next: () => { this.busy.set(false); this.catOf.set(null); this.toast.success(`Kategori "${category}" oldu.`); this.load(); this.loadCategories(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
  readonly docsOf = signal<Expense | null>(null);
  readonly docs = signal<ExpenseFile[]>([]);
  openDocs(x: Expense): void { this.docsOf.set(x); this.docs.set([]); this.api.expenseAttachments(x.id).subscribe(d => this.docs.set(d)); }
  downloadDoc(d: ExpenseFile): void { this.api.download(this.api.expenseAttachmentUrl(d.id)).subscribe({ next: b => saveBlob(b, d.fileName), error: e => this.toast.error(errorText(e)) }); }
  uploadDoc(ev: Event): void {
    const x = this.docsOf(); const file = (ev.target as HTMLInputElement).files?.[0]; if (!x || !file) return;
    this.api.uploadExpenseAttachment(x.id, file).subscribe({ next: () => { this.openDocs(x); this.load(); }, error: e => this.toast.error(errorText(e, 'Belge yüklenemedi.')) });
  }
  deleteDoc(d: ExpenseFile): void {
    const x = this.docsOf(); if (!x) return;
    this.api.deleteExpenseAttachment(x.id, d.id).subscribe({ next: () => { this.openDocs(x); this.load(); }, error: e => this.toast.error(errorText(e)) });
  }
  share(on: boolean): void {
    const x = this.docsOf(); if (!x) return;
    this.api.shareExpense(x.id, on).subscribe({ next: () => { this.docsOf.set({ ...x, sharedWithResidents: on }); this.load(); this.toast.success(on ? 'Sakinler bu faturayı görüyor.' : 'Fatura sakinlerden gizlendi.'); },
      error: e => this.toast.error(errorText(e)) });
  }
  accountName(id: string): string { return this.accounts().find(a => a.id === id)?.name ?? ''; }
  openNew(): void { this.category = ''; this.amount = ''; this.title = ''; this.vendor = ''; this.date = todayIso(); this.hasDocument = true; this.reason = ''; this.newFile = null; this.newShare = false; this.open.set(true); }

  save(): void {
    const amount = parseMoney(this.amount);
    if (!this.category.trim() || !this.title.trim() || !amount) { this.toast.error('Kategori, açıklama ve tutar zorunludur.'); return; }
    if (!this.hasDocument && !this.reason.trim()) { this.toast.error('Belgenin neden olmadığını yazın.'); return; }
    this.busy.set(true);
    this.api.recordExpense({ financialAccountId: this.accountId, category: this.category.trim(), title: this.title.trim(), vendorName: this.vendor.trim() || null,
      amountMinorUnits: amount, expenseDate: this.date, hasDocument: this.hasDocument, noDocumentReason: this.hasDocument ? null : this.reason.trim() }).subscribe({
      next: (created: { id: string }) => {
        const file = this.hasDocument ? this.newFile : null, share = this.hasDocument && this.newShare;
        const done = (text: string) => { this.busy.set(false); this.open.set(false); this.toast.success(text); this.load(); this.loadCategories(); };
        if (!file && !share) { done('Gider kaydedildi.'); return; }
        // The file goes up first; sharing waits for it, since a shared bill without its file shows nothing to residents.
        const shareIt = () => share ? this.api.shareExpense(created.id, true).subscribe({ next: () => done('Gider ve belge kaydedildi; sakinler görüyor.'), error: () => done('Gider kaydedildi; paylaşılamadı.') }) : done('Gider ve belge kaydedildi.');
        if (file) this.api.uploadExpenseAttachment(created.id, file).subscribe({ next: () => shareIt(), error: e => done('Gider kaydedildi; belge yüklenemedi: ' + errorText(e)) });
        else shareIt();
      },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  /** 07.12.2026: the list as shown (dates and document filter) as Excel. */
  excel(): void {
    this.api.download(this.api.expensesXlsxUrl({ from: this.from, to: this.to, hasDocument: this.doc ?? undefined, category: this.fCategory ?? undefined }))
      .subscribe({ next: b => saveBlob(b, `giderler-${this.from}-${this.to}.xlsx`), error: e => this.toast.error(errorText(e)) });
  }

  markDoc(x: Expense): void { this.api.markExpenseDocument(x.id).subscribe({ next: () => { this.toast.success('Belge işaretlendi.'); this.load(); }, error: e => this.toast.error(errorText(e)) }); }

  async reverse(x: Expense): Promise<void> {
    const r = await this.confirm.ask({ title: 'Gider iptal edilsin mi?', text: `${x.title} · ${money(x.amountMinorUnits)}. Kayıt silinmez; iptal kaydı oluşur.`, reasonLabel: 'Gerekçe', danger: true, confirmText: 'İptal et' });
    if (!r.ok) return;
    this.api.reverseEntry(x.ledgerEntryId!, r.reason).subscribe({ next: () => { this.toast.success('Gider iptal edildi.'); this.load(); }, error: e => this.toast.error(errorText(e)) });
  }
}
