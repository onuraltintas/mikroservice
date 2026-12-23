import { Component, DestroyRef, computed, effect, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EMPTY, OperatorFunction, catchError, forkJoin, of } from 'rxjs';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { LiveService } from '../../core/live.service';
import { AgingRow, Announcement, ChargeStatus, FinanceSummary, RecurringPlan, UnitAccount, Account, Charge, PayablesSummary } from '../../core/models';
import { SessionService } from '../../core/session.service';
import { daysUntil, money } from '../../core/format';
import { StatCardComponent } from '../../ui/stat-card.component';
import { MoneyPipe, TrDatePipe, AgoPipe } from '../../ui/pipes';
import { CollectDialogComponent, CollectTarget } from '../manage/collect-dialog.component';

function orElse<S, T>(v: T): OperatorFunction<S, S | T> { return catchError(() => of(v)); }
function orKeep<S>(): OperatorFunction<S, S> { return catchError(() => EMPTY); }

@Component({
  selector: 'app-dashboard',
  imports: [RouterLink, LucideDynamicIcon, StatCardComponent, MoneyPipe, TrDatePipe, AgoPipe, CollectDialogComponent],
  styles: [`
    .ring { --p: 0; width: 7.5rem; height: 7.5rem; border-radius: 50%; display: grid; place-items: center;
      background: conic-gradient(var(--c-brand) calc(var(--p) * 1%), var(--c-surface-3) 0); transition: --p var(--d-slow) var(--ease); }
    .ring > div { width: 5.6rem; height: 5.6rem; border-radius: 50%; background: var(--c-surface); display: grid; place-items: center; }
    .action { display:flex; flex-direction:row; align-items:center; gap:.75rem; padding:.85rem 1rem; min-height:4rem; border-radius:var(--r-lg); background:var(--c-surface); border:1px solid var(--c-border); color:inherit; text-decoration:none; transition: transform var(--d-base) var(--ease), border-color var(--d-fast) ease; }
    .action:hover { transform: translateY(-2px); border-color: var(--accent); text-decoration:none; }
    .hero { background: radial-gradient(600px circle at 0% 0%, color-mix(in srgb, var(--c-brand-2) 35%, transparent), transparent 60%), linear-gradient(135deg, var(--c-brand), var(--c-brand-strong)); color: #fff; }
    html.dark .hero { color: var(--c-on-brand); }
    .debtor-link { color: inherit; text-decoration: none; transition: background-color var(--d-fast) ease; }
    .debtor-link:hover { text-decoration: none; background: color-mix(in srgb, var(--c-brand-tint) 60%, transparent); }
  `],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page">
      <div>
        <p class="muted font-semibold">{{ greeting() }}</p>
        <h1>{{ session.firstName() }} 👋</h1>
      </div>

      <!-- Resident -->
      @if (session.isResident()) {
        <section class="grid gap-4 xl:grid-cols-[1.4fr_1fr]">
          <div class="card card-pad hero stack" style="border:0">
            <p class="font-semibold opacity-90">Ödenecek toplam</p>
            <p class="font-display num text-4xl font-extrabold">{{ myOpen() | money }}</p>
            @if (myOverdue() > 0) { <p class="font-semibold"><svg lucideIcon="triangle-exclamation-point" class="size-4 inline -mt-0.5"></svg> {{ myOverdue() | money }} gecikmiş</p> }
            @else if (nextDue(); as n) { <p class="opacity-90">Sıradaki son ödeme: {{ n.dueDate | trDate }} ({{ dueText(n.dueDate) }})</p> }
            @else { <p class="opacity-90">Açık borcunuz yok. Teşekkürler!</p> }
            <div class="row mt-2">
              <a routerLink="/panel/odemeler" class="btn" style="background:#fff;color:var(--c-brand-strong)"><svg lucideIcon="credit-card"></svg>Öde</a>
              <a routerLink="/panel/odemeler" [queryParams]="{ sekme: 'havale' }" class="btn" style="background:rgb(255 255 255 / .16);color:inherit">Havale bildirimi</a>
            </div>
          </div>
          <div class="card card-pad stack m-announce">
            <div class="row"><h3 class="flex-1">Son duyurular</h3><a routerLink="/panel/duyurular" class="text-sm font-semibold">Tümü</a></div>
            @for (a of announcements().slice(0, 3); track a.id) {
              <div class="row items-start"><span class="icon-tile" style="width:2.25rem;height:2.25rem"><svg lucideIcon="megaphone"></svg></span>
                <div class="flex-1 min-w-0"><p class="font-bold truncate">{{ a.title }}</p><p class="text-sm muted line-clamp-2">{{ a.content }}</p><p class="text-xs muted mt-0.5">{{ a.createdAtUtc | ago }}</p></div></div>
            } @empty { <p class="muted text-sm">Henüz duyuru yok.</p> }
          </div>
        </section>
        @if (myCharges().length > 0) {
          <section class="card overflow-hidden">
            <div class="row px-5 pt-4 pb-2"><h3 class="flex-1">Açık borçlarım</h3><a routerLink="/panel/odemeler" class="text-sm font-semibold">Ayrıntı</a></div>
            <div class="list">
              @for (c of myCharges().slice(0, 5); track c.id) {
                <div class="list-item">
                  <span class="size-2.5 rounded-full shrink-0" [style.background]="c.chargeTypeColor"></span>
                  <div class="flex-1 min-w-0"><p class="font-semibold truncate">{{ c.description }}</p><p class="text-xs muted">{{ c.blockName }} {{ c.unitNumber }} · son ödeme {{ c.dueDate | trDate }}</p></div>
                  <span class="num font-bold" [style.color]="overdue(c) ? 'var(--c-danger)' : null">{{ c.remainingMinorUnits | money }}</span>
                </div>
              }
            </div>
          </section>
        }
      }

      <!-- Management / board / auditor -->
      @if (session.isOversight()) {
        @if (summary(); as s) {
          <!-- 15.12.2026: 2 × 2 on a phone so the debtors are in view without scrolling past four tall cards. -->
          <section class="grid grid-cols-2 lg:grid-cols-4 gap-3 sm:gap-4 stagger">
            <app-stat label="Kasa ve banka" [value]="fmt(s.totalCashAndBankMinorUnits)" icon="landmark" module="m-payment" [link]="session.isAuditorOnly() ? '/panel/raporlar' : '/panel/raporlar'" />
            <app-stat label="Toplam tahsilat" [value]="fmt(s.totalCollectedMinorUnits)" icon="hand-coins" module="m-finance" [hint]="'Tahakkuk: ' + fmt(s.totalAssessedMinorUnits)" />
            <app-stat label="Toplam alacak" [value]="fmt(s.totalOpenMinorUnits)" icon="hourglass" module="m-ticket"
                      [hint]="s.totalOverdueMinorUnits > 0 ? 'Gecikmiş: ' + fmt(s.totalOverdueMinorUnits) : 'Gecikmiş yok'" [hintTone]="s.totalOverdueMinorUnits > 0 ? 'danger' : null" [link]="session.isAuditorOnly() ? null : '/panel/yonetim/tahsilat'" />
            <app-stat label="Giderler" [value]="fmt(s.totalExpenseMinorUnits)" icon="banknote" module="m-announce" [hint]="s.undocumentedExpenseCount + ' belgesiz gider'" />
          </section>
        } @else {
          <section class="grid grid-cols-2 lg:grid-cols-4 gap-3 sm:gap-4">@for (i of [1,2,3,4]; track i) { <div class="card card-pad"><div class="skeleton h-16"></div></div> }</section>
        }

        <!-- Prominent debtors card -->
        <section class="card overflow-hidden">
          <div class="row px-5 pt-4 pb-3 border-b border-[var(--c-border)]">
            <span class="icon-tile m-ticket"><svg lucideIcon="hand-coins"></svg></span>
            <div class="flex-1 min-w-[12rem]">
              <h2>Borçlular</h2>
              @if (agingLoaded()) {
                <p class="text-sm muted num">
                  Toplam açık: <strong class="text-[var(--c-text)]">{{ totalOpen() | money }}</strong> ({{ allDebtors().length }} daire)
                </p>
              }
            </div>
            @if (agingLoaded() && overdueCount() > 0) {
              <span class="chip chip-danger num">{{ (summary()?.totalOverdueMinorUnits ?? 0) | money }} gecikmiş · {{ overdueCount() }} daire</span>
            }
          </div>

          @if (!agingLoaded()) {
            <div class="p-5"><div class="skeleton h-28"></div></div>
          } @else if (topDebtors().length === 0) {
            <div class="px-5 py-8 text-center stack items-center gap-2">
              <span class="icon-tile m-finance"><svg lucideIcon="circle-check"></svg></span>
              <p class="font-semibold">Açık borç yok. Tüm daireler ödemiş.</p>
            </div>
          } @else {
            <div class="list">
              @for (d of topDebtors(); track d.unitId) {
                <div class="list-item !py-0 !pl-0 !pr-3 gap-2">
                  @if (!session.isAuditorOnly()) {
                    <a routerLink="/panel/yonetim/tahsilat" [queryParams]="{ daire: d.unitId }"
                       class="debtor-link flex-1 min-w-0 flex items-center gap-3 px-4 py-3 max-md:min-h-[44px]">
                      <span class="flex-1 min-w-0">
                        <span class="block font-semibold truncate">{{ d.blockName }} / {{ d.unitNumber }}</span>
                        <span class="block text-xs muted truncate">{{ d.primaryResidentName ?? 'Boş daire' }}</span>
                      </span>
                      <span class="text-right shrink-0">
                        <span class="block num font-bold" [style.color]="d.maxOverdueDays > 0 ? 'var(--c-danger)' : null">{{ d.balanceMinorUnits | money }}</span>
                        @if (d.maxOverdueDays > 0) { <span class="block text-xs font-semibold" style="color:var(--c-danger)">{{ d.maxOverdueDays }} gün gecikti</span> }
                      </span>
                    </a>
                  } @else {
                    <div class="flex-1 min-w-0 flex items-center gap-3 px-4 py-3">
                      <span class="flex-1 min-w-0">
                        <span class="block font-semibold truncate">{{ d.blockName }} / {{ d.unitNumber }}</span>
                        <span class="block text-xs muted truncate">{{ d.primaryResidentName ?? 'Boş daire' }}</span>
                      </span>
                      <span class="text-right shrink-0">
                        <span class="block num font-bold" [style.color]="d.maxOverdueDays > 0 ? 'var(--c-danger)' : null">{{ d.balanceMinorUnits | money }}</span>
                        @if (d.maxOverdueDays > 0) { <span class="block text-xs font-semibold" style="color:var(--c-danger)">{{ d.maxOverdueDays }} gün gecikti</span> }
                      </span>
                    </div>
                  }
                  @if (session.isManager()) {
                    <button type="button" class="btn btn-primary btn-sm shrink-0" (click)="collectTarget.set({ unitId: d.unitId, label: d.blockName + ' / ' + d.unitNumber, resident: d.primaryResidentName })"
                            [attr.aria-label]="d.blockName + ' / ' + d.unitNumber + ' tahsil et'">Tahsil et</button>
                  }
                </div>
              }
            </div>
          }

          <div class="row px-4 py-3 border-t border-[var(--c-border)]">
            @if (!session.isAuditorOnly()) {
              <a routerLink="/panel/yonetim/tahsilat" class="btn btn-ghost btn-sm max-md:min-h-[44px]">Tüm borçlular<svg lucideIcon="arrow-right"></svg></a>
              <span class="spacer"></span>
              @if (session.isManager()) {
                <a routerLink="/panel/yonetim/tahsilat" [queryParams]="{ hatirlat: 1 }" class="btn btn-secondary btn-sm max-md:min-h-[44px]"><svg lucideIcon="bell-ring"></svg>Hatırlat</a>
              }
            } @else {
              <a routerLink="/panel/raporlar" [queryParams]="{ sekme: 'yaslandirma' }" class="btn btn-ghost btn-sm max-md:min-h-[44px]">Yaşlandırma raporu<svg lucideIcon="arrow-right"></svg></a>
            }
          </div>
        </section>

        <!-- 16.12.2026: the site's own bills due within a week or late. -->
        @if (!session.isAuditorOnly() && payables(); as ps) {
          <section class="card overflow-hidden">
            <div class="row px-5 pt-4 pb-3 border-b border-[var(--c-border)]">
              <span class="icon-tile m-finance"><svg lucideIcon="calendar-clock"></svg></span>
              <div class="flex-1 min-w-[12rem]"><h2>Ödenecekler</h2>
                <p class="text-sm muted num">@if (ps.openCount) { Toplam <strong class="text-[var(--c-text)]">{{ ps.openMinorUnits | money }}</strong> ({{ ps.openCount }} kayıt) } @else { Ödenecek bir şey yok }</p></div>
              @if (ps.overdueCount) { <span class="chip chip-danger num">{{ ps.overdueMinorUnits | money }} gecikmiş · {{ ps.overdueCount }}</span> }
              @else if (ps.dueThisWeekCount) { <span class="chip chip-warning num">7 gün içinde {{ ps.dueThisWeekCount }}</span> }
            </div>
            @if (ps.upcoming.length) {
              <div class="list">
                @for (p of ps.upcoming; track p.id) {
                  <a routerLink="/panel/yonetim/odenecekler" class="debtor-link list-item">
                    <span class="flex-1 min-w-0"><span class="block font-semibold truncate">{{ p.payeeName }}</span><span class="block text-xs muted truncate">{{ p.title }}</span></span>
                    <span class="text-right shrink-0"><span class="block num font-bold">{{ p.remainingMinorUnits | money }}</span>
                      <span class="block text-xs font-semibold" [style.color]="p.isOverdue ? 'var(--c-danger)' : 'var(--c-warning)'">{{ p.isOverdue ? (-p.daysToDue + ' gün gecikti') : p.daysToDue === 0 ? 'Bugün' : p.daysToDue + ' gün kaldı' }}</span></span>
                  </a>
                }
              </div>
            } @else if (ps.openCount) { <p class="px-5 py-4 text-sm muted">Önümüzdeki 7 günde ödenecek bir şey yok.</p> }
            <div class="row px-4 py-3 border-t border-[var(--c-border)]">
              <a routerLink="/panel/yonetim/odenecekler" class="btn btn-ghost btn-sm max-md:min-h-[44px]">Tümü<svg lucideIcon="arrow-right"></svg></a>
              <span class="spacer"></span>
              @if (session.isManager()) { <a routerLink="/panel/yonetim/odenecekler" [queryParams]="{ yeni: 1 }" class="btn btn-secondary btn-sm max-md:min-h-[44px]"><svg lucideIcon="plus"></svg>Ödenecek ekle</a> }
            </div>
          </section>
        }

        <section class="grid gap-4 xl:grid-cols-[1fr_1.3fr]">
          <div class="card card-pad row gap-6 m-finance">
            <div class="ring" [style.--p]="summary()?.collectionRatePercent ?? 0" role="img" [attr.aria-label]="'Tahsilat oranı yüzde ' + (summary()?.collectionRatePercent ?? 0)">
              <div><span class="font-display num text-2xl font-extrabold">%{{ summary()?.collectionRatePercent ?? 0 }}</span></div>
            </div>
            <div class="flex-1 stack gap-2">
              <h3>Tahsilat oranı</h3>
              <p class="muted text-sm">Yayınlanmış borçların ödenen kısmı. Hatırlatmalar vadeden önce, vade gününde ve gecikmede kendiliğinden gider.</p>
              @if (!session.isAuditorOnly()) { <a routerLink="/panel/yonetim/tahsilat" class="text-sm font-bold">Borçluları gör →</a> }
            </div>
          </div>

          @if (!session.isAuditorOnly()) {
            <div class="grid grid-cols-2 sm:grid-cols-4 xl:grid-cols-2 gap-3 content-start stagger">
              <a class="action m-finance" routerLink="/panel/yonetim/borclandirma" [queryParams]="{ yeni: 1 }"><span class="icon-tile"><svg lucideIcon="receipt-text"></svg></span><span class="font-bold text-sm">Borçlandır</span></a>
              <a class="action m-payment" routerLink="/panel/yonetim/tahsilat" [queryParams]="{ yeni: 1 }"><span class="icon-tile"><svg lucideIcon="hand-coins"></svg></span><span class="font-bold text-sm">Tahsilat gir</span></a>
              <a class="action m-notice" routerLink="/panel/yonetim/odeme-bildirimleri"><span class="icon-tile"><svg lucideIcon="bell-ring"></svg></span><span class="font-bold text-sm">Bildirimler @if (live.pendingNotices() > 0) { <span class="chip chip-danger ml-1">{{ live.pendingNotices() }}</span> }</span></a>
              @if (session.isManager()) {
                <a class="action m-announce" routerLink="/panel/yonetim/mesajlar"><span class="icon-tile"><svg lucideIcon="send"></svg></span><span class="font-bold text-sm">Mesaj gönder</span></a>
              } @else {
                <a class="action m-report" routerLink="/panel/raporlar"><span class="icon-tile"><svg lucideIcon="chart-column"></svg></span><span class="font-bold text-sm">Raporlar</span></a>
              }
            </div>
          } @else {
            <div class="card card-pad stack m-report">
              <span class="icon-tile"><svg lucideIcon="shield-check"></svg></span>
              <h3>Denetim</h3>
              <p class="muted text-sm">Gelir-gider, hesap hareketleri, mizan, bütçe ve belgesiz giderler; denetim raporunu PDF olarak indirebilirsiniz.</p>
              <a routerLink="/panel/raporlar" class="btn btn-primary self-start"><svg lucideIcon="chart-column"></svg>Raporlara git</a>
            </div>
          }
        </section>

        @if (session.isManager() && checklist().length > 0) {
          <section class="card card-pad stack m-structure">
            <div class="row"><span class="icon-tile"><svg lucideIcon="list-checks"></svg></span><div class="flex-1"><h3>Kurulumu tamamlayın</h3><p class="text-sm muted">{{ 4 - checklist().length }}/4 tamam</p></div></div>
            <div class="grid sm:grid-cols-2 gap-2">
              @for (c of checklist(); track c.text) {
                <a [routerLink]="c.link" [queryParams]="c.query" class="row p-3 rounded-[var(--r-md)] font-semibold" style="background:var(--c-surface-2);color:inherit;text-decoration:none">
                  <svg [lucideIcon]="c.icon" class="size-5" style="color:var(--accent)"></svg><span class="flex-1">{{ c.text }}</span><svg lucideIcon="chevron-right" class="size-4 muted"></svg></a>
              }
            </div>
          </section>
        }
      }

      @if (session.isStaff() && !session.isOversight() && !session.isResident()) {
        <section class="grid sm:grid-cols-2 gap-4">
          <a class="action m-ticket" routerLink="/panel/talepler"><span class="icon-tile"><svg lucideIcon="wrench"></svg></span><span class="font-bold">Arıza ve talepler</span></a>
          <a class="action m-structure" routerLink="/panel/yonetim/yapi"><span class="icon-tile"><svg lucideIcon="building-complex"></svg></span><span class="font-bold">Daireler ve sakinler</span></a>
        </section>
      }
    </div>
    <app-collect-dialog [target]="collectTarget()" (closed)="collectTarget.set(null)" (paid)="load()" />
  `
})
export class DashboardPage {
  readonly session = inject(SessionService);
  readonly live = inject(LiveService);
  /** The flat the payment form is open for. */
  readonly collectTarget = signal<CollectTarget | null>(null);
  private readonly api = inject(ApiService);
  readonly summary = signal<FinanceSummary | null>(null);
  readonly accounts = signal<UnitAccount[]>([]);
  readonly announcements = signal<Announcement[]>([]);
  readonly aging = signal<AgingRow[]>([]);
  readonly agingLoaded = signal(false);
  readonly payables = signal<PayablesSummary | null>(null);
  readonly plans = signal<RecurringPlan[] | null>(null);
  readonly finAccounts = signal<Account[] | null>(null);
  readonly cardEnabled = signal<boolean | null>(null);
  readonly memberCount = signal<number | null>(null);
  private loadedAt = 0;

  readonly myCharges = computed(() => this.accounts().flatMap(a => a.charges).filter(c => c.status === ChargeStatus.Open || c.status === ChargeStatus.PartiallyPaid)
    .sort((a, b) => a.dueDate.localeCompare(b.dueDate)));
  readonly myOpen = computed(() => this.accounts().reduce((s, a) => s + a.openMinorUnits, 0));
  readonly myOverdue = computed(() => this.accounts().reduce((s, a) => s + a.overdueMinorUnits, 0));
  readonly nextDue = computed(() => this.myCharges()[0] ?? null);
  readonly allDebtors = computed(() => this.aging().filter(a => a.balanceMinorUnits > 0).sort((a, b) => b.balanceMinorUnits - a.balanceMinorUnits));
  readonly topDebtors = computed(() => this.allDebtors().slice(0, 8));
  readonly totalOpen = computed(() => this.allDebtors().reduce((s, a) => s + a.balanceMinorUnits, 0));
  readonly overdueCount = computed(() => this.allDebtors().filter(a => a.maxOverdueDays > 0).length);
  readonly checklist = computed(() => {
    const items: { text: string; icon: string; link: string; query?: Record<string, string | number> }[] = [];
    if (this.plans() && this.plans()!.length === 0) items.push({ text: 'Aylık aidat planı oluşturun', icon: 'repeat', link: '/panel/yonetim/borclandirma', query: { sekme: 'planlar', yeni: 1 } });
    if (this.finAccounts() && !this.finAccounts()!.some(a => a.showToResidents && a.iban)) items.push({ text: 'Sakinlerin göreceği IBAN\'ı ekleyin', icon: 'landmark', link: '/panel/yonetim/ayarlar', query: { sekme: 'hesaplar' } });
    if (this.cardEnabled() === false) items.push({ text: 'Kartla ödemeyi açın (iyzico/PayTR)', icon: 'credit-card', link: '/panel/yonetim/ayarlar', query: { sekme: 'kart' } });
    if (this.memberCount() !== null && this.memberCount()! <= 1) items.push({ text: 'Sakinleri davet edin', icon: 'user-plus', link: '/panel/yonetim/uyeler' });
    return items;
  });

  constructor() {
    effect(() => { if (this.session.propertyId()) this.load(); });
    if (typeof window !== 'undefined') {
      const back = () => { if (document.visibilityState === 'visible' && Date.now() - this.loadedAt >= 60_000) this.refreshFigures(); };
      document.addEventListener('visibilitychange', back);
      window.addEventListener('focus', back);
      inject(DestroyRef).onDestroy(() => { document.removeEventListener('visibilitychange', back); window.removeEventListener('focus', back); });
    }
  }

  /** 23.12.2026: coming back to the tab or window loads only what a payment or an expense changes, at most once a minute.
      No timer. If a request fails, the old figures stay. */
  private refreshFigures(): void {
    if (!this.session.propertyId()) return;
    this.loadedAt = Date.now();
    if (this.session.isResident()) this.api.myCharges().pipe(orKeep()).subscribe(a => this.accounts.set(a));
    if (this.session.isOversight()) {
      this.api.financeSummary().pipe(orKeep()).subscribe(s => this.summary.set(s));
      this.api.aging().pipe(orKeep()).subscribe(a => this.aging.set(a));
      if (!this.session.isAuditorOnly()) this.api.payablesSummary().pipe(orKeep()).subscribe(p => this.payables.set(p));
    }
  }

  load(): void {
    this.loadedAt = Date.now();
    if (this.session.isResident()) {
      this.api.myCharges().pipe(orElse([] as UnitAccount[])).subscribe(a => this.accounts.set(a));
    }
    if (this.session.isResident() || this.session.has(1, 2, 6)) this.api.announcements().pipe(orElse([] as Announcement[])).subscribe(a => this.announcements.set(a));
    if (this.session.isOversight()) {
      this.api.financeSummary().pipe(orElse(null)).subscribe(s => this.summary.set(s));
      this.api.aging().pipe(orElse([] as AgingRow[])).subscribe(a => { this.aging.set(a); this.agingLoaded.set(true); });
      if (!this.session.isAuditorOnly()) this.api.payablesSummary().pipe(orElse(null)).subscribe(p => this.payables.set(p));
    }
    if (this.session.isManager()) {
      forkJoin({ plans: this.api.plans().pipe(orElse([] as RecurringPlan[])), acc: this.api.accounts().pipe(orElse([] as Account[])),
        card: this.api.cardSettings().pipe(orElse(null)), members: this.api.members().pipe(orElse(null)) })
        .subscribe(r => { this.plans.set(r.plans); this.finAccounts.set(r.acc); this.cardEnabled.set(!!r.card?.isEnabled); this.memberCount.set(r.members ? r.members.members.length : null); });
    }
  }

  fmt(v: number): string { return money(v); }
  overdue(c: Charge): boolean { return daysUntil(c.dueDate) < 0; }
  dueText(d: string): string { const n = daysUntil(d); return n === 0 ? 'bugün' : n > 0 ? `${n} gün kaldı` : `${-n} gün geçti`; }
  greeting(): string { const h = new Date().getHours(); return h < 6 ? 'İyi geceler' : h < 12 ? 'Günaydın' : h < 18 ? 'İyi günler' : 'İyi akşamlar'; }
}
