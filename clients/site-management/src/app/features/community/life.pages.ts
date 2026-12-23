import { Component, computed, effect, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { Pager } from '../../core/pager';
import { Facility, MaintenanceItem, Parcel, Reservation, VisitorPass } from '../../core/models';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { EmptyStateComponent } from '../../ui/empty-state.component';
import { ModalComponent } from '../../ui/modal.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { TrDatePipe, TrDateTimePipe } from '../../ui/pipes';

/** 15.12.2026 (Faz 5): the gate (visitors, parcels), bookings and the maintenance plan; the same screens as the phone app. */

interface UnitOption { unitId: string; label: string; }

/** The flats a user can pick: a resident their own, the gate and management every flat. */
function loadUnits(api: ApiService, session: SessionService, set: (u: UnitOption[]) => void): void {
  if (session.has(1, 2, 6)) api.structure().subscribe(s => set(s.blocks.flatMap(b => b.units.map(u => ({ unitId: u.id, label: `${u.blockName} / ${u.unitNumber}` })))));
  else api.paymentInfo().subscribe(i => set(i.units.map(u => ({ unitId: u.unitId, label: `${u.blockName} / ${u.unitNumber}` }))));
}

function localInput(d: Date): string { const p = (n: number) => String(n).padStart(2, '0'); return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}`; }

const VISITOR_STATUS: Record<number, string> = { 1: 'Bekleniyor', 2: 'Geldi', 3: 'Süresi doldu', 4: 'İptal' };
const CARRIERS = ['Yurtiçi', 'Aras', 'MNG', 'PTT', 'Trendyol Express', 'HepsiJet', 'Sürat', 'UPS', 'DHL', 'Diğer'];

@Component({
  selector: 'app-visitors',
  imports: [FormsModule, LucideDynamicIcon, PageHeaderComponent, EmptyStateComponent, ModalComponent, TrDateTimePipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page max-w-4xl">
      <app-page-header title="Ziyaretçiler" [subtitle]="gate() ? 'Bugün ve yarın beklenen misafirler' : 'Misafirleriniz için giriş daveti'" icon="user-plus" module="m-member">
        @if (session.isResident()) { <button class="btn btn-primary" (click)="openNew()"><svg lucideIcon="plus"></svg>Ziyaretçi davet et</button> }
      </app-page-header>
      @if (gate()) {
        <div class="card card-pad row gap-2 flex-wrap">
          <div class="field flex-1 min-w-48"><label for="vc">Davet kodu</label><input id="vc" class="input uppercase" [(ngModel)]="code" placeholder="Ziyaretçinin söylediği kod" /></div>
          <button class="btn btn-primary self-end" (click)="checkInCode()" [disabled]="!code.trim()"><svg lucideIcon="door-open"></svg>İçeri al</button>
        </div>
      }
      <div class="card overflow-hidden"><div class="list">
        @for (p of items(); track p.id) {
          <div class="list-item">
            <span class="icon-tile m-member" style="width:2.25rem;height:2.25rem"><svg [lucideIcon]="p.status === 2 ? 'circle-check' : 'user'"></svg></span>
            <div class="flex-1 min-w-0"><p class="font-semibold">{{ p.visitorName }}@if (p.vehiclePlate) { · {{ p.vehiclePlate }} }</p>
              <p class="text-xs muted">{{ p.unit }} · {{ p.validFromUtc | trDateTime }} – {{ p.validUntilUtc | trDateTime }}@if (!gate() && p.status === 1) { · Kod <strong>{{ p.qrToken }}</strong> }</p></div>
            @if (p.status === 1 && gate()) { <button class="btn btn-secondary btn-sm" (click)="checkIn(p)">Geldi</button> }
            @else if (p.status === 1) { <button class="btn btn-ghost btn-sm" (click)="revoke(p)">İptal</button> }
            @else { <span class="chip">{{ status(p.status) }}</span> }
          </div>
        } @empty { <app-empty [title]="gate() ? 'Beklenen ziyaretçi yok' : 'Davetiniz yok'" icon="user-plus" module="m-member" /> }
      </div>@if (pager.more()) { <div class="p-3 border-t border-[var(--c-border)]"><button type="button" class="btn btn-ghost btn-sm w-full max-md:min-h-[44px]" (click)="pager.next()" [disabled]="pager.loading()">Daha fazla göster</button></div> }</div>
    </div>
    <app-modal [open]="open()" title="Ziyaretçi davet et" (closed)="open.set(false)">
      <div class="stack">
        @if (units().length > 1) { <div class="field"><label for="vu">Daire</label><select id="vu" class="select" [(ngModel)]="unitId">@for (u of units(); track u.unitId) { <option [value]="u.unitId">{{ u.label }}</option> }</select></div> }
        <div class="field"><label for="vn">Ziyaretçinin adı</label><input id="vn" class="input" [(ngModel)]="name" maxlength="120" /></div>
        <div class="field"><label for="vp">Araç plakası <span class="muted font-normal">(isteğe bağlı)</span></label><input id="vp" class="input uppercase" [(ngModel)]="plate" maxlength="16" /></div>
        <div class="grid sm:grid-cols-2 gap-3">
          <div class="field"><label for="vf">Geliş</label><input id="vf" type="datetime-local" class="input" [(ngModel)]="from" /></div>
          <div class="field"><label for="vh">Geçerlilik</label><select id="vh" class="select" [(ngModel)]="hours">@for (h of [2, 4, 8, 24]; track h) { <option [ngValue]="h">{{ h }} saat</option> }</select></div>
        </div>
        @if (created()) { <div class="card card-pad text-center"><p class="muted text-sm">Ziyaretçiniz girişte bu kodu söyler</p><p class="text-3xl font-black tracking-widest">{{ created() }}</p></div> }
        <div class="row justify-end"><button class="btn btn-secondary" (click)="open.set(false)">Kapat</button>
          @if (!created()) { <button class="btn btn-primary" (click)="create()" [disabled]="!name.trim() || !unitId"><svg lucideIcon="send"></svg>Davet oluştur</button> }</div>
      </div>
    </app-modal>
  `
})
export class VisitorsPage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  /** 18.12.2026: page by page (the list stopped at 200). */
  readonly pager = new Pager<VisitorPass>((skip, take) => this.api.visitorPasses(undefined, skip, take), 50);
  readonly items = this.pager.items;
  readonly units = signal<UnitOption[]>([]);
  readonly open = signal(false);
  readonly created = signal<string | null>(null);
  readonly gate = computed(() => this.session.has(1, 6));
  code = ''; name = ''; plate = ''; unitId = ''; from = localInput(new Date()); hours = 4;

  constructor() { effect(() => { if (this.session.propertyId()) this.load(); }); }
  load(): void { this.pager.reload(); }
  status(s: number): string { return VISITOR_STATUS[s] ?? ''; }
  openNew(): void { this.created.set(null); this.name = ''; this.plate = ''; this.from = localInput(new Date()); loadUnits(this.api, this.session, u => { this.units.set(u); this.unitId ||= u[0]?.unitId ?? ''; }); this.open.set(true); }
  create(): void {
    const start = new Date(this.from); const from = new Date(start.getTime() - 30 * 60000); const until = new Date(start.getTime() + this.hours * 3600000);
    this.api.createVisitorPass({ unitId: this.unitId, visitorName: this.name.trim(), vehiclePlate: this.plate.trim().toUpperCase() || null, validFromUtc: from.toISOString(), validUntilUtc: until.toISOString() })
      .subscribe({ next: p => { this.created.set(p.qrToken); this.load(); }, error: e => this.toast.error(errorText(e)) });
  }
  checkIn(p: VisitorPass): void { this.api.checkInPass(p.id).subscribe({ next: () => { this.toast.success(`${p.visitorName} içeri alındı.`); this.load(); }, error: e => this.toast.error(errorText(e)) }); }
  checkInCode(): void { this.api.checkInCode(this.code.trim().toUpperCase()).subscribe({ next: r => { this.toast.success(r.message); this.code = ''; this.load(); }, error: e => this.toast.error(errorText(e)) }); }
  revoke(p: VisitorPass): void { this.api.revokePass(p.id).subscribe({ next: () => this.load(), error: e => this.toast.error(errorText(e)) }); }
}

@Component({
  selector: 'app-parcels',
  imports: [FormsModule, LucideDynamicIcon, PageHeaderComponent, EmptyStateComponent, ModalComponent, TrDateTimePipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page max-w-4xl">
      <app-page-header title="Kargolar" [subtitle]="gate() ? 'Güvenlikte bekleyen kargolar' : 'Size gelen kargolar'" icon="package" module="m-notice">
        @if (gate()) { <button class="btn btn-primary" (click)="openNew()"><svg lucideIcon="plus"></svg>Kargo kaydet</button> }
      </app-page-header>
      <div class="segmented self-start"><button [class.active]="waiting()" (click)="waiting.set(true); load()">Bekleyen</button><button [class.active]="!waiting()" (click)="waiting.set(false); load()">Tümü</button></div>
      <div class="card overflow-hidden"><div class="list">
        @for (p of items(); track p.id) {
          <div class="list-item">
            <span class="icon-tile m-notice" style="width:2.25rem;height:2.25rem"><svg [lucideIcon]="p.status === 1 ? 'package' : 'circle-check'"></svg></span>
            <div class="flex-1 min-w-0"><p class="font-semibold">{{ p.unit }} · {{ p.carrierName }}</p>
              <p class="text-xs muted">@if (p.trackingCode) { {{ p.trackingCode }} · }geldi {{ p.receivedAtUtc | trDateTime }}@if (p.deliveredAtUtc) { · teslim {{ p.deliveredAtUtc | trDateTime }} }</p></div>
            @if (p.status === 1 && gate()) { <button class="btn btn-secondary btn-sm" (click)="deliver(p)">Teslim et</button> }
            @else { <span class="chip" [class.chip-warning]="p.status === 1">{{ p.status === 1 ? 'Güvenlikte' : 'Teslim edildi' }}</span> }
          </div>
        } @empty { <app-empty [title]="waiting() ? 'Bekleyen kargo yok' : 'Kargo kaydı yok'" icon="package" module="m-notice" /> }
      </div>@if (pager.more()) { <div class="p-3 border-t border-[var(--c-border)]"><button type="button" class="btn btn-ghost btn-sm w-full max-md:min-h-[44px]" (click)="pager.next()" [disabled]="pager.loading()">Daha fazla göster</button></div> }</div>
    </div>
    <app-modal [open]="open()" title="Kargo kaydet" (closed)="open.set(false)">
      <div class="stack">
        <div class="field"><label for="pu">Daire</label><select id="pu" class="select" [(ngModel)]="unitId">@for (u of units(); track u.unitId) { <option [value]="u.unitId">{{ u.label }}</option> }</select></div>
        <div class="field"><label for="pc">Kargo firması</label><select id="pc" class="select" [(ngModel)]="carrier">@for (c of carriers; track c) { <option>{{ c }}</option> }</select></div>
        <div class="field"><label for="pt">Takip no <span class="muted font-normal">(isteğe bağlı)</span></label><input id="pt" class="input" [(ngModel)]="tracking" maxlength="64" /></div>
        <div class="row justify-end"><button class="btn btn-secondary" (click)="open.set(false)">Vazgeç</button><button class="btn btn-primary" (click)="create()" [disabled]="!unitId">Kaydet ve haber ver</button></div>
      </div>
    </app-modal>
  `
})
export class ParcelsPage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  readonly carriers = CARRIERS;
  readonly pager = new Pager<Parcel>((skip, take) => this.api.parcels(this.waiting() ? 1 : undefined, skip, take), 50);
  readonly items = this.pager.items;
  readonly units = signal<UnitOption[]>([]);
  readonly open = signal(false);
  readonly waiting = signal(true);
  readonly gate = computed(() => this.session.has(1, 6));
  unitId = ''; carrier = CARRIERS[0]; tracking = '';

  constructor() { effect(() => { if (this.session.propertyId()) this.load(); }); }
  load(): void { this.pager.reload(); }
  openNew(): void { this.tracking = ''; loadUnits(this.api, this.session, u => { this.units.set(u); this.unitId ||= u[0]?.unitId ?? ''; }); this.open.set(true); }
  create(): void {
    this.api.createParcel({ unitId: this.unitId, carrierName: this.carrier, trackingCode: this.tracking.trim() || null })
      .subscribe({ next: () => { this.open.set(false); this.toast.success('Kaydedildi; daireye bildirim gitti.'); this.load(); }, error: e => this.toast.error(errorText(e)) });
  }
  deliver(p: Parcel): void { this.api.deliverParcel(p.id).subscribe({ next: () => this.load(), error: e => this.toast.error(errorText(e)) }); }
}

@Component({
  selector: 'app-reservations',
  imports: [FormsModule, LucideDynamicIcon, PageHeaderComponent, EmptyStateComponent, ModalComponent, TrDateTimePipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page max-w-4xl">
      <app-page-header title="Rezervasyonlar" subtitle="Ortak alanların önümüzdeki iki haftası" icon="calendar" module="m-structure">
        @if (session.isManager()) { <button class="btn btn-secondary" (click)="addFacility()"><svg lucideIcon="plus"></svg>Tesis ekle</button> }
        @if (session.isResident() && facilities().length) { <button class="btn btn-primary" (click)="openNew()"><svg lucideIcon="calendar"></svg>Rezervasyon yap</button> }
      </app-page-header>
      @if (facilities().length) {
        <div class="segmented self-start flex-wrap">
          <button [class.active]="!facility()" (click)="facility.set(null); load()">Hepsi</button>
          @for (f of facilities(); track f.id) { <button [class.active]="facility() === f.id" (click)="facility.set(f.id); load()">{{ f.name }}</button> }
        </div>
      }
      <div class="card overflow-hidden"><div class="list">
        @for (r of items(); track r.id) {
          <div class="list-item">
            <span class="icon-tile m-structure" style="width:2.25rem;height:2.25rem"><svg lucideIcon="calendar-clock"></svg></span>
            <div class="flex-1 min-w-0"><p class="font-semibold">{{ name(r.facilityId) }} · {{ r.startsAtUtc | trDateTime }}</p>
              <p class="text-xs muted">bitiş {{ r.endsAtUtc | trDateTime }} · {{ r.mine ? 'Sizin' : (r.unit ?? 'Dolu') }}</p></div>
            @if (r.mine || session.has(1, 6)) { <button class="btn btn-ghost btn-sm" (click)="cancel(r)">İptal</button> }
          </div>
        } @empty { <app-empty [title]="facilities().length ? 'Rezervasyon yok' : 'Tesis eklenmemiş'" icon="calendar" module="m-structure" /> }
      </div></div>
    </div>
    <app-modal [open]="open()" title="Rezervasyon yap" (closed)="open.set(false)">
      <div class="stack">
        <div class="grid sm:grid-cols-2 gap-3">
          <div class="field"><label for="rf">Tesis</label><select id="rf" class="select" [(ngModel)]="facilityId">@for (f of facilities(); track f.id) { <option [value]="f.id">{{ f.name }}</option> }</select></div>
          @if (units().length > 1) { <div class="field"><label for="ru">Daire</label><select id="ru" class="select" [(ngModel)]="unitId">@for (u of units(); track u.unitId) { <option [value]="u.unitId">{{ u.label }}</option> }</select></div> }
        </div>
        <div class="grid sm:grid-cols-2 gap-3">
          <div class="field"><label for="rs">Başlangıç</label><input id="rs" type="datetime-local" class="input" [(ngModel)]="start" /></div>
          <div class="field"><label for="rh">Süre</label><select id="rh" class="select" [(ngModel)]="hours">@for (h of [1, 2, 3, 4]; track h) { <option [ngValue]="h">{{ h }} saat</option> }</select></div>
        </div>
        <div class="row justify-end"><button class="btn btn-secondary" (click)="open.set(false)">Vazgeç</button><button class="btn btn-primary" (click)="reserve()" [disabled]="!facilityId || !unitId">Rezerve et</button></div>
      </div>
    </app-modal>
  `
})
export class ReservationsPage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  readonly items = signal<Reservation[]>([]);
  readonly facilities = signal<Facility[]>([]);
  readonly units = signal<UnitOption[]>([]);
  readonly facility = signal<string | null>(null);
  readonly open = signal(false);
  facilityId = ''; unitId = ''; start = localInput(new Date(Date.now() + 3600000)); hours = 2;

  constructor() { effect(() => { if (this.session.propertyId()) { this.api.facilities().subscribe(f => this.facilities.set(f)); this.load(); } }); }
  load(): void { this.api.reservations(this.facility() ?? undefined).subscribe(r => this.items.set(r)); }
  name(id: string): string { return this.facilities().find(f => f.id === id)?.name ?? 'Tesis'; }
  openNew(): void { this.facilityId = this.facility() ?? this.facilities()[0]?.id ?? ''; loadUnits(this.api, this.session, u => { this.units.set(u); this.unitId ||= u[0]?.unitId ?? ''; }); this.open.set(true); }
  reserve(): void {
    const s = new Date(this.start); const e = new Date(s.getTime() + this.hours * 3600000);
    this.api.reserve({ facilityId: this.facilityId, unitId: this.unitId, startsAtUtc: s.toISOString(), endsAtUtc: e.toISOString() })
      .subscribe({ next: () => { this.open.set(false); this.toast.success('Rezervasyonunuz alındı.'); this.load(); }, error: x => this.toast.error(errorText(x)) });
  }
  cancel(r: Reservation): void { this.api.cancelReservation(r.id).subscribe({ next: () => this.load(), error: e => this.toast.error(errorText(e)) }); }
  addFacility(): void {
    const name = prompt('Tesisin adı (ör. Toplantı salonu)')?.trim();
    if (name) this.api.createFacility(name).subscribe({ next: () => this.api.facilities().subscribe(f => this.facilities.set(f)), error: e => this.toast.error(errorText(e)) });
  }
}

@Component({
  selector: 'app-maintenance',
  imports: [FormsModule, LucideDynamicIcon, PageHeaderComponent, EmptyStateComponent, ModalComponent, TrDatePipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page max-w-4xl">
      <app-page-header title="Bakım planı" subtitle="Asansör, jeneratör, hidrofor gibi düzenli bakımlar" icon="wrench" module="m-structure">
        @if (session.has(1, 6)) { <button class="btn btn-primary" (click)="open.set(true)"><svg lucideIcon="plus"></svg>Bakım ekle</button> }
      </app-page-header>
      <div class="card overflow-hidden"><div class="list">
        @for (m of items(); track m.id) {
          <div class="list-item">
            <span class="icon-tile" [class.m-ticket]="m.isOverdue" [class.m-structure]="!m.isOverdue" style="width:2.25rem;height:2.25rem"><svg lucideIcon="wrench"></svg></span>
            <div class="flex-1 min-w-0"><p class="font-semibold">{{ m.assetName }}@if (m.vendorName) { · {{ m.vendorName }} }</p>
              <p class="text-xs" [class.muted]="!m.isOverdue" [style.color]="m.isOverdue ? 'var(--c-danger)' : null">her {{ m.intervalDays }} gün · sıradaki {{ m.nextDueDate | trDate }}@if (m.lastCompletedDate) { · son {{ m.lastCompletedDate | trDate }} }</p></div>
            @if (session.has(1, 6)) { <button class="btn btn-secondary btn-sm" (click)="done(m)">Yapıldı</button> }
          </div>
        } @empty { <app-empty title="Bakım planı yok" icon="wrench" module="m-structure" /> }
      </div></div>
    </div>
    <app-modal [open]="open()" title="Bakım ekle" (closed)="open.set(false)">
      <div class="stack">
        <div class="field"><label for="ma">Ne</label><input id="ma" class="input" [(ngModel)]="asset" placeholder="Ör. Asansör aylık bakım" maxlength="120" /></div>
        <div class="field"><label for="mv">Firma <span class="muted font-normal">(isteğe bağlı)</span></label><input id="mv" class="input" [(ngModel)]="vendor" maxlength="120" /></div>
        <div class="grid sm:grid-cols-2 gap-3">
          <div class="field"><label for="mi">Sıklık</label><select id="mi" class="select" [(ngModel)]="interval"><option [ngValue]="30">Ayda bir</option><option [ngValue]="90">3 ayda bir</option><option [ngValue]="180">6 ayda bir</option><option [ngValue]="365">Yılda bir</option></select></div>
          <div class="field"><label for="mn">Sıradaki tarih</label><input id="mn" type="date" class="input" [(ngModel)]="next" /></div>
        </div>
        <div class="row justify-end"><button class="btn btn-secondary" (click)="open.set(false)">Vazgeç</button><button class="btn btn-primary" (click)="create()" [disabled]="!asset.trim() || !next">Kaydet</button></div>
      </div>
    </app-modal>
  `
})
export class MaintenancePage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  readonly items = signal<MaintenanceItem[]>([]);
  readonly open = signal(false);
  asset = ''; vendor = ''; interval = 30; next = '';

  constructor() { effect(() => { if (this.session.propertyId()) this.load(); }); }
  load(): void { this.api.maintenance().subscribe(m => this.items.set([...m].sort((a, b) => a.nextDueDate.localeCompare(b.nextDueDate)))); }
  create(): void {
    this.api.createMaintenance({ assetName: this.asset.trim(), vendorName: this.vendor.trim() || null, intervalDays: this.interval, nextDueDate: this.next })
      .subscribe({ next: () => { this.open.set(false); this.asset = ''; this.vendor = ''; this.load(); }, error: e => this.toast.error(errorText(e)) });
  }
  done(m: MaintenanceItem): void { this.api.completeMaintenance(m.id).subscribe({ next: () => { this.toast.success(`${m.assetName}: yapıldı.`); this.load(); }, error: e => this.toast.error(errorText(e)) }); }
}
