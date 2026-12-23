import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { ChargeType, Exemption, ExemptionReason, Unit } from '../../core/models';
import { todayIso } from '../../core/format';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { ModalComponent } from '../../ui/modal.component';
import { TrDatePipe } from '../../ui/pipes';

type Mode = 'new' | 'edit' | 'move' | 'end';

/**
 * 14.12.2026: Site ayarları → Muafiyetler. The manager's or the caretaker's flat pays none of the chosen charge types;
 * the manager's flat moves to another unit when the manager changes, and there may be none at all.
 */
@Component({
  selector: 'app-exemptions',
  imports: [FormsModule, LucideDynamicIcon, ModalComponent, TrDatePipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="stack">
      <div class="alert"><svg lucideIcon="info"></svg>
        <span>Muaf daire seçilen borç türlerinde borçlandırılmaz; payı diğer dairelere dağılır. Yazılmış borçlar değişmez.
          Yönetici değişince "Başka daireye taşı" ile yeni yöneticinin dairesine geçirin; yönetici dairesi hiç olmayabilir.</span></div>
      @if (session.isManager()) { <button type="button" class="btn btn-primary self-start" (click)="open('new')"><svg lucideIcon="plus"></svg>Muafiyet ekle</button> }

      @for (e of items(); track e.id) {
        <div class="card card-pad stack" [style.opacity]="e.isActive ? 1 : .6">
          <div class="row">
            <span class="icon-tile m-structure"><svg [lucideIcon]="e.reason === 1 ? 'shield-check' : e.reason === 2 ? 'door-open' : 'badge-percent'"></svg></span>
            <div class="flex-1 min-w-0">
              <p class="font-bold">{{ e.blockName }} / {{ e.unitNumber }} <span class="chip ml-1">{{ reasonLabel(e.reason) }}</span>
                @if (!e.isActive) { <span class="chip ml-1">Bitti</span> }</p>
              <p class="text-sm muted">{{ e.startDate | trDate }}'den {{ e.endDate ? (e.endDate | trDate) + "'e kadar" : 'itibaren' }}@if (e.note) { · {{ e.note }} }</p>
            </div>
          </div>
          <div class="row gap-1">@for (t of e.chargeTypeIds; track t) { <span class="chip">{{ typeName(t) }}</span> }</div>
          @if (session.isManager() && e.isActive) {
            <div class="row justify-end">
              <button type="button" class="btn btn-ghost btn-sm" (click)="open('end', e)">Bitir</button>
              @if (e.reason === 1) { <button type="button" class="btn btn-secondary btn-sm" (click)="open('move', e)"><svg lucideIcon="repeat"></svg>Başka daireye taşı</button> }
              <button type="button" class="btn btn-secondary btn-sm" (click)="open('edit', e)"><svg lucideIcon="pencil"></svg>Düzenle</button>
            </div>
          }
        </div>
      } @empty { <p class="muted">Muaf daire yok. Bütün daireler borçlandırmaya girer.</p> }
    </div>

    <app-modal [open]="!!mode()" [title]="title()" (closed)="mode.set(null)">
      <div class="stack">
        @if (mode() === 'new' || mode() === 'edit') {
          <div class="grid sm:grid-cols-2 gap-3">
            <div class="field"><label for="xu">Daire</label>
              <select id="xu" class="select" [(ngModel)]="unitId" [disabled]="mode() === 'edit'">@for (u of units(); track u.id) { <option [value]="u.id">{{ u.blockName }} / {{ u.unitNumber }}</option> }</select></div>
            <div class="field"><label for="xr">Neden</label>
              <select id="xr" class="select" [(ngModel)]="reason"><option [ngValue]="1">Yönetici</option><option [ngValue]="2">Kapıcı</option><option [ngValue]="3">Diğer</option></select></div>
            <div class="field"><label for="xs">Başlangıç</label><input id="xs" class="input" type="date" [(ngModel)]="startDate" /></div>
            <div class="field"><label for="xn">Not</label><input id="xn" class="input" maxlength="200" [(ngModel)]="note" placeholder="İsteğe bağlı" /></div>
          </div>
          <fieldset class="stack gap-1"><legend class="text-sm font-semibold">Muaf olduğu borç türleri</legend>
            @for (t of types(); track t.id) {
              <label class="check"><input type="checkbox" [checked]="picked().includes(t.id)" (change)="toggle(t.id)" />{{ t.name }}</label>
            }</fieldset>
        }
        @if (mode() === 'move') {
          <p class="text-sm">{{ current()?.blockName }} / {{ current()?.unitNumber }} muafiyeti seçilen tarihten bir gün önce biter; aynı borç türleriyle yeni dairede başlar.</p>
          <div class="grid sm:grid-cols-2 gap-3">
            <div class="field"><label for="mu">Yeni daire</label>
              <select id="mu" class="select" [(ngModel)]="unitId">@for (u of units(); track u.id) { @if (u.id !== current()?.unitId) { <option [value]="u.id">{{ u.blockName }} / {{ u.unitNumber }}</option> } }</select></div>
            <div class="field"><label for="md">Geçiş tarihi</label><input id="md" class="input" type="date" [(ngModel)]="startDate" /></div>
          </div>
        }
        @if (mode() === 'end') {
          <p class="text-sm">{{ current()?.blockName }} / {{ current()?.unitNumber }} bu tarihten sonraki borçlandırmalara girer.</p>
          <div class="field"><label for="me">Son muaf gün</label><input id="me" class="input" type="date" [(ngModel)]="endDate" /></div>
        }
        <div class="row justify-end"><button type="button" class="btn btn-secondary" (click)="mode.set(null)">Vazgeç</button>
          <button type="button" class="btn btn-primary" (click)="save()" [disabled]="busy()">Kaydet</button></div>
      </div>
    </app-modal>
  `
})
export class ExemptionsPanel {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  readonly items = signal<Exemption[]>([]);
  readonly types = signal<ChargeType[]>([]);
  readonly units = signal<Unit[]>([]);
  readonly mode = signal<Mode | null>(null);
  readonly current = signal<Exemption | null>(null);
  readonly picked = signal<string[]>([]);
  readonly busy = signal(false);
  unitId = ''; reason: ExemptionReason = ExemptionReason.Manager; note = ''; startDate = todayIso(); endDate = todayIso();

  readonly title = computed(() => ({ new: 'Muafiyet ekle', edit: 'Muafiyeti düzenle', move: 'Yönetici dairesini taşı', end: 'Muafiyeti bitir' })[this.mode() ?? 'new']);

  constructor() { this.load(); }

  load(): void {
    this.api.exemptions().subscribe({ next: x => this.items.set(x), error: e => this.toast.error(errorText(e)) });
    this.api.chargeTypes().subscribe(t => this.types.set(t.filter(x => x.isActive && x.code !== 'GECIKME')));
    this.api.structure().subscribe(s => this.units.set(s.blocks.flatMap(b => b.units)));
  }

  reasonLabel(r: ExemptionReason): string { return r === ExemptionReason.Manager ? 'Yönetici' : r === ExemptionReason.Caretaker ? 'Kapıcı' : 'Diğer'; }
  typeName(id: string): string { return this.types().find(t => t.id === id)?.name ?? 'Borç türü'; }
  toggle(id: string): void { this.picked.update(p => p.includes(id) ? p.filter(x => x !== id) : [...p, id]); }

  open(mode: Mode, e?: Exemption): void {
    this.current.set(e ?? null);
    this.unitId = mode === 'move' ? '' : e?.unitId ?? this.units()[0]?.id ?? '';
    this.reason = e?.reason ?? ExemptionReason.Manager;
    this.note = e?.note ?? '';
    this.startDate = mode === 'edit' ? e!.startDate : todayIso();
    this.endDate = todayIso();
    this.picked.set(e?.chargeTypeIds ?? this.types().filter(t => t.code === 'AIDAT').map(t => t.id));
    this.mode.set(mode);
  }

  save(): void {
    const e = this.current();
    const body = { unitId: this.unitId, reason: +this.reason as ExemptionReason, note: this.note.trim() || null, chargeTypeIds: this.picked(), startDate: this.startDate };
    const call = this.mode() === 'new' ? this.api.createExemption(body)
      : this.mode() === 'edit' ? this.api.updateExemption(e!.id, body)
      : this.mode() === 'move' ? this.api.moveExemption(e!.id, this.unitId, this.startDate)
      : this.api.endExemption(e!.id, this.endDate);
    this.busy.set(true);
    call.subscribe({
      next: () => { this.busy.set(false); this.mode.set(null); this.toast.success('Muafiyet kaydedildi.'); this.load(); },
      error: err => { this.busy.set(false); this.toast.error(errorText(err, 'Kaydedilemedi.')); }
    });
  }
}
