import { ExemptionsPanel } from './exemptions.panel';
import { Component, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { Account, CardSettings, FinanceSettings, NotificationSettings, PeriodLock, PlanStatus } from '../../core/models';
import { money, parseMoney, thisPeriod, period } from '../../core/format';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { ConfirmService } from '../../ui/confirm.service';
import { formatIban, validIban } from '../../ui/iban';
import { ModalComponent } from '../../ui/modal.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { MoneyPipe, TrDatePipe, TrDateTimePipe } from '../../ui/pipes';

type Tab = 'finans' | 'hesaplar' | 'muafiyet' | 'kart' | 'bildirim' | 'donem' | 'plan';

@Component({
  selector: 'app-settings',
  imports: [FormsModule, RouterLink, LucideDynamicIcon, PageHeaderComponent, ModalComponent, MoneyPipe, TrDatePipe, TrDateTimePipe, ExemptionsPanel],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page">
      <app-page-header title="Site ayarları" subtitle="Gecikme tazminatı, hesaplar, muafiyetler, kartla ödeme, hatırlatmalar ve abonelik" icon="settings" module="m-structure" />
      <div class="segmented self-start">@for (t of tabs; track t.id) { <button [class.active]="tab() === t.id" (click)="tab.set(t.id)">{{ t.label }}</button> }</div>

      @if (tab() === 'finans' && fin(); as f) {
        <div class="grid gap-4 lg:grid-cols-2">
          <div class="card card-pad stack m-finance">
            <div class="row"><span class="icon-tile"><svg lucideIcon="percent"></svg></span><h2 class="flex-1">Gecikme tazminatı</h2><label class="switch"><input type="checkbox" [(ngModel)]="f.lateFeeEnabled" aria-label="Gecikme tazminatı" /></label></div>
            <p class="text-sm muted">KMK m.20: geciken borca aylık en çok %5 (bileşik olmayan) tazminat işlenebilir; oranı yönetim planı belirler. Kapalıyken hiç işlenmez.</p>
            <fieldset class="stack" [disabled]="!f.lateFeeEnabled" [style.opacity]="f.lateFeeEnabled ? 1 : .5">
              <div class="grid grid-cols-2 gap-3">
                <div class="field"><label for="lp">Aylık oran (%)</label><input id="lp" class="input num" type="number" min="0" max="5" step="0.1" [(ngModel)]="f.monthlyLateFeePercent" /></div>
                <div class="field"><label for="lg">Hoşgörü süresi (gün)</label><input id="lg" class="input num" type="number" min="0" max="60" [(ngModel)]="f.lateFeeGraceDays" /></div>
                <div class="field"><label for="lm">En az tazminat (₺)</label><input id="lm" class="input num" inputmode="decimal" [(ngModel)]="minFee" /></div>
                <div class="field"><label for="lf">Hesap başlangıcı</label><select id="lf" class="select" [(ngModel)]="f.lateFeeFromDueDate"><option [ngValue]="true">Vade tarihinden</option><option [ngValue]="false">Hoşgörü bitiminden</option></select></div>
              </div>
            </fieldset>
          </div>
          <div class="card card-pad stack m-payment">
            <div class="row"><span class="icon-tile"><svg lucideIcon="scale"></svg></span><h2>Mahsup ve paylaşım</h2></div>
            <div class="field"><label for="ao">Ödeme önce neye sayılsın?</label><select id="ao" class="select" [(ngModel)]="f.allocationOrder"><option [ngValue]="1">Önce gecikme tazminatı, sonra en eski borç (TBK m.100)</option><option [ngValue]="2">Önce ana borç</option></select></div>
            <div class="field"><label for="mm">Ay ortasında taşınmada</label><select id="mm" class="select" [(ngModel)]="f.midMonthMoveRule"><option [ngValue]="1">Borç dönem başındaki kişiye</option><option [ngValue]="2">Gün sayısına göre bölünür</option></select></div>
            <label class="switch"><input type="checkbox" [(ngModel)]="f.ownerSeesTenantBalance" /><span>Kat maliki, kiracısının borcunu görebilsin</span></label>
            <div class="field"><label for="th">Ekstre otomatik işleme eşiği</label><input id="th" class="input num w-32" type="number" min="0" max="100" [(ngModel)]="f.statementAutoApplyThreshold" />
              <span class="hint">Eşleşme puanı bu değer ve üstü olan satırlar onaysız işlenir (0 = hiçbiri). Ödeme kodu 100, havale bildirimi 95, IBAN 90.</span></div>
          </div>
        </div>
        <button class="btn btn-primary self-start" (click)="saveFinance()" [disabled]="busy()"><svg lucideIcon="check"></svg>Kaydet</button>
      }

      @if (tab() === 'muafiyet') { <app-exemptions /> }

      @if (tab() === 'hesaplar') {
        <div class="grid gap-3 md:grid-cols-2 stagger">
          @for (a of accounts(); track a.id) {
            <div class="card card-pad stack card-accent" [class]="a.accountType === 2 ? 'm-payment' : 'm-finance'" [style.opacity]="a.isActive ? 1 : .55">
              <div class="row"><span class="icon-tile"><svg [lucideIcon]="a.accountType === 2 ? 'landmark' : 'wallet'"></svg></span>
                <div class="flex-1"><h3>{{ a.name }}</h3><p class="text-sm muted">{{ a.bankName ?? (a.accountType === 1 ? 'Kasa' : '') }}</p></div>
                <button class="btn btn-ghost btn-sm" (click)="editAccount(a)"><svg lucideIcon="pencil"></svg></button></div>
              @if (a.iban) { <p class="font-mono num font-bold">{{ iban(a.iban) }}</p> }
              <div class="row gap-2">@if (a.showToResidents) { <span class="chip chip-brand">Sakinlere görünür</span> } @if (!a.isActive) { <span class="chip">Kapalı</span> }
                <span class="chip">Açılış {{ a.openingBalanceMinorUnits | money }}</span></div>
            </div>
          }
        </div>
        <button class="btn btn-secondary self-start" (click)="editAccount(null)"><svg lucideIcon="plus"></svg>Hesap ekle</button>
      }

      @if (tab() === 'kart' && card(); as c) {
        <div class="grid gap-4 lg:grid-cols-[1.3fr_1fr]">
          <div class="card card-pad stack m-payment">
            <div class="row"><span class="icon-tile"><svg lucideIcon="credit-card"></svg></span><h2 class="flex-1">Kartla ödeme</h2><label class="switch"><input type="checkbox" [(ngModel)]="c.isEnabled" aria-label="Kartla ödeme açık" /></label></div>
            <p class="text-sm muted">Para doğrudan sitenin kendi iyzico ya da PayTR üye işyeri hesabına geçer. Anahtarlar şifreli saklanır; bir daha gösterilmez.</p>
            <div class="segmented self-start"><button [class.active]="c.providerKey === 'iyzico'" (click)="c.providerKey = 'iyzico'">iyzico</button><button [class.active]="c.providerKey === 'paytr'" (click)="c.providerKey = 'paytr'">PayTR</button></div>
            <div class="grid sm:grid-cols-2 gap-3">
              <div class="field"><label for="ck">{{ c.providerKey === 'paytr' ? 'Mağaza no (merchant_id)' : 'API anahtarı' }}</label><input id="ck" class="input font-mono" [(ngModel)]="c.merchantIdOrApiKey" autocomplete="off" /></div>
              <div class="field"><label for="cs">{{ c.providerKey === 'paytr' ? 'merchant_key' : 'Gizli anahtar' }}</label><input id="cs" class="input font-mono" type="password" [(ngModel)]="secret" [placeholder]="c.hasSecret ? '•••••• kayıtlı (değiştirmek için yazın)' : ''" autocomplete="new-password" /></div>
              @if (c.providerKey === 'paytr') { <div class="field"><label for="ct">merchant_salt</label><input id="ct" class="input font-mono" type="password" [(ngModel)]="salt" [placeholder]="c.hasSalt ? '•••••• kayıtlı' : ''" autocomplete="new-password" /></div> }
              @if (c.providerKey === 'paytr') { <p class="text-xs muted sm:col-span-2">PayTR mağaza panelinde <b>Bildirim URL</b> olarak <span class="font-mono select-all">{{ paytrNotifyUrl }}</span> yazın.</p> }
              <div class="field"><label for="cc">Komisyon oranı (%)</label><input id="cc" class="input num" type="number" min="0" max="10" step="0.01" [(ngModel)]="c.commissionPercent" /></div>
              <div class="field"><label for="cm">En az ödeme (₺)</label><input id="cm" class="input num" inputmode="decimal" [(ngModel)]="minCard" /></div>
              <div class="field"><label for="ca">Paranın geçtiği hesap</label><select id="ca" class="select" [(ngModel)]="c.settlementAccountId">@for (a of accounts(); track a.id) { <option [value]="a.id">{{ a.name }}</option> }</select></div>
            </div>
            <label class="switch"><input type="checkbox" [(ngModel)]="c.passCommissionToResident" /><span>Komisyonu ödeyen sakin karşılasın (kapalıysa site gideri olur)</span></label>
            <label class="switch"><input type="checkbox" [(ngModel)]="c.testMode" /><span>Test modu (gerçek para çekilmez)</span></label>
            <button class="btn btn-primary self-start" (click)="saveCard()" [disabled]="busy()"><svg lucideIcon="check"></svg>Kaydet</button>
          </div>
          <div class="card card-pad stack self-start">
            <h3>Örnek</h3>
            <p class="text-sm">1.000,00 ₺ aidat, %{{ c.commissionPercent }} komisyon:</p>
            @if (c.passCommissionToResident) { <p class="text-sm">Sakin <strong>{{ example(c) | money }}</strong> öder; siteye 1.000,00 ₺ kalır.</p> }
            @else { <p class="text-sm">Sakin 1.000,00 ₺ öder; komisyon <strong>{{ example(c) - 100000 | money }}</strong> site gideri olarak yazılır.</p> }
            <p class="hint">Komisyonun sakine yansıtılması sözleşmenize ve bankanızın kurallarına uygun olmalıdır.</p>
          </div>
        </div>
      }

      @if (tab() === 'bildirim' && notif(); as n) {
        <div class="card card-pad stack m-announce max-w-2xl">
          <div class="row"><span class="icon-tile"><svg lucideIcon="calendar-clock"></svg></span><h2>Otomatik hatırlatmalar</h2></div>
          <p class="text-sm muted">Hatırlatmalar yalnız ödenmemiş borçlar için, her borç ve tür için bir kez, her gün 09:00'dan sonra gider.</p>
          <div class="grid sm:grid-cols-2 gap-3">
            <div class="field"><label for="rb">Vadeden kaç gün önce (0 = gönderme)</label><input id="rb" class="input num" type="number" min="0" max="15" [(ngModel)]="n.reminderDaysBefore" /></div>
            <div class="field"><label for="ro">Gecikmeden kaç gün sonra</label><input id="ro" class="input num" [(ngModel)]="n.overdueReminderDays" placeholder="1,7,30" /><span class="hint">Virgülle ayırın, en çok 6 gün.</span></div>
          </div>
          <label class="switch"><input type="checkbox" [(ngModel)]="n.reminderOnDueDate" /><span>Son ödeme gününde hatırlat</span></label>
          <label class="switch"><input type="checkbox" [(ngModel)]="n.notifyOwnerOfTenantDebt" /><span>Kiracı geciktirince kat malikine de haber ver</span></label>
          <label class="switch"><input type="checkbox" [(ngModel)]="n.notifyNewCharges" /><span>Yeni borç yazılınca borçluya bildir</span></label>
          <div class="row"><button class="btn btn-primary" (click)="saveNotif()" [disabled]="busy()"><svg lucideIcon="check"></svg>Kaydet</button>
            <button class="btn btn-secondary" (click)="runReminders()"><svg lucideIcon="send"></svg>Bugünün hatırlatmalarını şimdi gönder</button></div>
        </div>

        <div class="card card-pad stack m-notice max-w-2xl mt-4">
          <div class="row"><span class="icon-tile"><svg lucideIcon="smartphone"></svg></span><h2 class="flex-1">SMS</h2>
            @if (n.smsMonthlyLimit > 0) { <span class="chip" [class.chip-warning]="n.smsUsedThisMonth >= n.smsMonthlyLimit">Bu ay {{ n.smsUsedThisMonth }} / {{ n.smsMonthlyLimit }}</span> }
          </div>
          @if (n.smsMonthlyLimit > 0) {
            <p class="text-sm muted">SMS'ler OnAl Site Takip hesabından, uygulama ve e-postaya ek olarak gider. Telefon numarası olan ve SMS'i kapatmamış
              kişilere gönderilir; aylık hak dolunca o ay yalnız uygulama ve e-posta kullanılır.</p>
            <label class="switch"><input type="checkbox" [(ngModel)]="n.smsBeforeDue" /><span>Son ödeme öncesi ve son gün hatırlatması</span></label>
            <label class="switch"><input type="checkbox" [(ngModel)]="n.smsOverdue" /><span>Gecikmiş borç hatırlatması</span></label>
            <label class="switch"><input type="checkbox" [(ngModel)]="n.smsPaymentReceived" /><span>Ödeme alındı (makbuz bilgisi)</span></label>
            <label class="switch"><input type="checkbox" [(ngModel)]="n.smsBroadcast" /><span>Mesaj gönder ekranında "SMS de gönder" seçeneği</span></label>
            <div class="row"><button class="btn btn-primary" (click)="saveNotif()" [disabled]="busy()"><svg lucideIcon="check"></svg>Kaydet</button></div>
          } @else {
            <p class="text-sm muted">Bu site için SMS hakkı tanımlı değil. Aylık SMS paketi için OnAl ile iletişime geçin; hak tanımlanınca burada hangi
              mesajların SMS ile de gideceğini seçebilirsiniz.</p>
            <a class="btn btn-secondary self-start" routerLink="/iletisim"><svg lucideIcon="message-square"></svg>İletişime geç</a>
          }
        </div>
      }

      @if (tab() === 'donem') {
        <div class="card card-pad stack max-w-2xl m-report">
          <div class="row"><span class="icon-tile"><svg lucideIcon="lock"></svg></span><h2>Dönem kilidi</h2></div>
          <p class="text-sm muted">Kapanan ay kilitlenince o aya tarihli borç, tahsilat ve gider girilemez ve iptal edilemez. Kilidi yalnız sistem yöneticisi açabilir.</p>
          <div class="row"><input class="input !w-auto" type="month" [(ngModel)]="lockPeriod" [max]="lastMonth" aria-label="Dönem" /><button class="btn btn-primary" (click)="lock()" [disabled]="!lockPeriod"><svg lucideIcon="lock"></svg>Kilitle</button></div>
          <div class="list">@for (l of locks(); track l.period) { <div class="list-item"><svg lucideIcon="lock" class="size-4 muted"></svg><span class="flex-1 font-semibold">{{ periodText(l.period) }}</span><span class="text-xs muted">{{ l.lockedAtUtc | trDateTime }}</span></div> }
            @empty { <p class="muted text-sm">Kilitli dönem yok.</p> }</div>
        </div>
      }

      @if (tab() === 'plan') {
        <div class="card card-pad stack max-w-2xl m-finance">
          <div class="row"><span class="icon-tile"><svg lucideIcon="sparkles"></svg></span><h2 class="flex-1">Abonelik</h2>
            @if (session.plan(); as p) { <span class="chip" [class.chip-danger]="p.status === 3" [class.chip-info]="p.status === 1" [class.chip-success]="p.status === 2">{{ planStatus(p.status) }}</span> }</div>
          @if (session.plan(); as p) {
            <div class="grid sm:grid-cols-3 gap-3">
              <div class="p-4 rounded-[var(--r-md)]" style="background:var(--c-surface-2)"><p class="text-sm muted">Plan</p><p class="font-bold">{{ p.planName ?? '—' }}</p></div>
              <div class="p-4 rounded-[var(--r-md)]" style="background:var(--c-surface-2)"><p class="text-sm muted">Bitiş</p><p class="font-bold">{{ p.endsAtUtc ? (p.endsAtUtc | trDate) : 'Süresiz' }}</p></div>
              <div class="p-4 rounded-[var(--r-md)]" style="background:var(--c-surface-2)"><p class="text-sm muted">Daire</p><p class="font-bold">{{ p.unitCount }} / {{ p.unitLimit ?? 'sınırsız' }}</p></div>
            </div>
            @if (p.unitLimit) { <div class="h-2 rounded-full overflow-hidden" style="background:var(--c-surface-3)"><div class="h-full" style="background:var(--c-brand)" [style.width.%]="p.unitCount * 100 / p.unitLimit"></div></div> }
          }
          <p class="text-sm">Plan almak ya da yükseltmek için <a routerLink="/fiyatlar">fiyatlara</a> bakın ya da <a routerLink="/iletisim">bize yazın</a>; havale/EFT ile ödemeniz onaylanınca planınız açılır.</p>
          <p class="hint">Abonelik bittiğinde site salt okunur olur: sakinler ödeme yapmaya ve bildirim göndermeye devam eder, yönetim değişiklik yapamaz. Verileriniz silinmez.</p>
        </div>
      }
    </div>

    <app-modal [open]="!!account()" [title]="account()?.id ? 'Hesabı düzenle' : 'Hesap ekle'" (closed)="account.set(null)">
      @if (account(); as a) {
        <div class="stack">
          <div class="segmented self-start"><button [class.active]="a.accountType === 2" (click)="a.accountType = 2">Banka</button><button [class.active]="a.accountType === 1" (click)="a.accountType = 1">Kasa</button></div>
          <div class="field"><label for="an">Hesap adı</label><input id="an" class="input" [(ngModel)]="a.name" /></div>
          @if (a.accountType === 2) {
            <div class="field"><label for="ai">IBAN</label><input id="ai" class="input font-mono" [class.invalid]="a.iban && !validIban(a.iban)" [(ngModel)]="a.iban" />
              @if (a.iban && !validIban(a.iban)) { <span class="error-text">IBAN geçerli değil.</span> }</div>
            <div class="field"><label for="ah">Hesap sahibi</label><input id="ah" class="input" [(ngModel)]="a.accountHolderName" placeholder="Ör. Çınar Park Sitesi Yönetimi" /></div>
            <label class="switch"><input type="checkbox" [(ngModel)]="a.showToResidents" /><span>Sakinlere ödeme hesabı olarak göster</span></label>
          }
          <div class="field"><label for="ao2">Açılış bakiyesi (₺)</label><input id="ao2" class="input num" inputmode="decimal" [(ngModel)]="opening" /></div>
          <label class="switch"><input type="checkbox" [(ngModel)]="a.isActive" /><span>Etkin</span></label>
          <div class="row justify-end"><button class="btn btn-secondary" (click)="account.set(null)">Vazgeç</button><button class="btn btn-primary" (click)="saveAccount()" [disabled]="busy()">Kaydet</button></div>
        </div>
      }
    </app-modal>
  `
})
export class SettingsPage {
  /** PayTR posts payment results here (shared payment service, 28.11.2026). */
  readonly paytrNotifyUrl = `${typeof location === 'undefined' ? 'https://onalsitetakip.com' : location.origin}/api/payments/callbacks/paytr`;
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  readonly sekme = input<string>();
  readonly validIban = validIban;
  readonly lastMonth = thisPeriod(-1);
  readonly tabs: { id: Tab; label: string }[] = [
    { id: 'finans', label: 'Finans' }, { id: 'hesaplar', label: 'Hesaplar' }, { id: 'muafiyet', label: 'Muafiyetler' }, { id: 'kart', label: 'Kartla ödeme' },
    { id: 'bildirim', label: 'Hatırlatmalar' }, { id: 'donem', label: 'Dönem kilidi' }, { id: 'plan', label: 'Abonelik' }
  ];
  readonly tab = signal<Tab>('finans');
  readonly fin = signal<FinanceSettings | null>(null);
  readonly accounts = signal<Account[]>([]);
  readonly card = signal<CardSettings | null>(null);
  readonly notif = signal<NotificationSettings | null>(null);
  readonly locks = signal<PeriodLock[]>([]);
  readonly account = signal<(Omit<Account, 'id'> & { id: string | null }) | null>(null);
  readonly busy = signal(false);
  minFee = ''; secret = ''; salt = ''; minCard = ''; opening = ''; lockPeriod = thisPeriod(-1);

  constructor() {
    effect(() => { const s = this.sekme() as Tab; if (s && this.tabs.some(t => t.id === s)) this.tab.set(s); });
    effect(() => { if (this.session.propertyId()) this.load(); });
  }

  load(): void {
    this.api.financeSettings().subscribe(f => { this.fin.set(f); this.minFee = money(f.lateFeeMinimumMinorUnits, false); });
    this.api.accounts().subscribe(a => this.accounts.set(a));
    this.api.cardSettings().subscribe({ next: c => { this.card.set({ ...c, providerKey: c.providerKey || 'iyzico', settlementAccountId: c.settlementAccountId ?? this.accounts()[0]?.id ?? null }); this.minCard = money(c.minAmountMinorUnits, false); },
      error: () => this.card.set({ providerKey: 'iyzico', isEnabled: false, testMode: true, merchantIdOrApiKey: '', hasSecret: false, hasSalt: false, commissionPercent: 2.49, passCommissionToResident: true, minAmountMinorUnits: 0, settlementAccountId: null }) });
    this.api.notificationSettings().subscribe(n => this.notif.set(n));
    this.api.periodLocks().subscribe(l => this.locks.set([...l].sort((a, b) => b.period.localeCompare(a.period))));
  }

  iban(v: string): string { return formatIban(v); }
  periodText(p: string): string { return period(p); }
  planStatus(s: PlanStatus): string { return ['Sınırsız', 'Deneme', 'Etkin', 'Süresi doldu'][s]; }
  example(c: CardSettings): number { const r = (c.commissionPercent || 0) / 100; return c.passCommissionToResident ? Math.ceil(100000 / (1 - r)) : Math.round(100000 + 100000 * r); }

  private done(text: string): void { this.busy.set(false); this.toast.success(text); }
  private fail(e: unknown): void { this.busy.set(false); this.toast.error(errorText(e)); }

  saveFinance(): void {
    const f = this.fin()!;
    if (f.monthlyLateFeePercent > 5) { this.toast.error('KMK m.20 uyarınca aylık oran %5\'i geçemez.'); return; }
    this.busy.set(true);
    this.api.saveFinanceSettings({ ...f, lateFeeMinimumMinorUnits: parseMoney(this.minFee) ?? 0 }).subscribe({ next: x => { this.fin.set(x); this.done('Finans ayarları kaydedildi.'); }, error: e => this.fail(e) });
  }

  editAccount(a: Account | null): void {
    this.opening = money(a?.openingBalanceMinorUnits ?? 0, false);
    this.account.set(a ? { ...a } : { id: null, name: '', accountType: 2, bankName: null, iban: '', accountHolderName: this.session.property()?.name + ' Yönetimi', openingBalanceMinorUnits: 0, showToResidents: true, isActive: true });
  }

  saveAccount(): void {
    const { id, ...a } = this.account()!;
    if (!a.name.trim()) { this.toast.error('Hesaba ad verin.'); return; }
    if (a.accountType === 2 && a.iban && !validIban(a.iban)) { this.toast.error('IBAN geçerli değil.'); return; }
    this.busy.set(true);
    this.api.saveAccount(id, { ...a, iban: a.accountType === 2 ? (a.iban ?? '').replace(/\s/g, '').toUpperCase() || null : null, openingBalanceMinorUnits: parseMoney(this.opening) ?? 0 }).subscribe({
      next: () => { this.account.set(null); this.done('Hesap kaydedildi.'); this.api.accounts().subscribe(x => this.accounts.set(x)); }, error: e => this.fail(e)
    });
  }

  saveCard(): void {
    const c = this.card()!;
    if (c.isEnabled && !c.merchantIdOrApiKey) { this.toast.error('Anahtar bilgilerini girin.'); return; }
    this.busy.set(true);
    this.api.saveCardSettings({ providerKey: c.providerKey, isEnabled: c.isEnabled, testMode: c.testMode, merchantIdOrApiKey: c.merchantIdOrApiKey, secret: this.secret || null,
      salt: this.salt || null, commissionPercent: +c.commissionPercent, passCommissionToResident: c.passCommissionToResident, minAmountMinorUnits: parseMoney(this.minCard) ?? 0,
      settlementAccountId: c.settlementAccountId }).subscribe({ next: x => { this.card.set(x); this.secret = ''; this.salt = ''; this.done('Kartla ödeme ayarları kaydedildi.'); }, error: e => this.fail(e) });
  }

  saveNotif(): void {
    this.busy.set(true);
    this.api.saveNotificationSettings(this.notif()!).subscribe({ next: n => { this.notif.set(n); this.done('Bildirim ve SMS ayarları kaydedildi.'); }, error: e => this.fail(e) });
  }

  runReminders(): void { this.api.runReminders().subscribe({ next: r => this.toast.success(r.sent ? `${r.sent} hatırlatma gönderildi.` : 'Bugün gönderilecek hatırlatma yok.'), error: e => this.toast.error(errorText(e)) }); }

  async lock(): Promise<void> {
    const r = await this.confirm.ask({ title: `${period(this.lockPeriod)} kilitlensin mi?`, text: 'Kilidi yalnız sistem yöneticisi açabilir.', confirmText: 'Kilitle' });
    if (!r.ok) return;
    this.api.lockPeriod(this.lockPeriod).subscribe({ next: () => { this.toast.success('Dönem kilitlendi.'); this.api.periodLocks().subscribe(l => this.locks.set(l)); }, error: e => this.toast.error(errorText(e)) });
  }
}
