import { Component, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { AgingRow, Block, Structure, Unit } from '../../core/models';
import { todayIso } from '../../core/format';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { ModalComponent } from '../../ui/modal.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { MoneyPipe } from '../../ui/pipes';

@Component({
  selector: 'app-structure',
  imports: [FormsModule, RouterLink, LucideDynamicIcon, PageHeaderComponent, ModalComponent, MoneyPipe],
  styles: [`
    .unit { border:1px solid var(--c-border); border-radius:var(--r-md); padding:.75rem; background:var(--c-surface); display:flex; flex-direction:column; gap:.35rem; text-align:left; cursor:pointer; transition: border-color var(--d-fast) ease, transform var(--d-base) var(--ease); font: inherit; color: inherit; }
    .unit:hover { border-color: var(--c-m-structure); transform: translateY(-1px); }
    .unit.debt { border-left: 4px solid var(--c-danger); }
  `],
  template: `
    <div class="page">
      <app-page-header title="Bloklar ve daireler" [subtitle]="summary()" icon="building-complex" module="m-structure">
        @if (session.isManager()) {
          <button class="btn btn-secondary" (click)="importOpen.set(true)"><svg lucideIcon="file-spreadsheet"></svg>Excel/CSV'den aktar</button>
          <button class="btn btn-secondary" (click)="blockOpen.set(true)"><svg lucideIcon="plus"></svg>Blok</button>
          <button class="btn btn-primary" (click)="newUnit()"><svg lucideIcon="plus"></svg>Daire</button>
        }
      </app-page-header>

      <div class="row"><input class="input max-w-sm" [ngModel]="q()" (ngModelChange)="q.set($event)" placeholder="Daire ya da kişi ara" aria-label="Ara" />
        <span class="chip"><span class="dot" style="color:var(--c-danger)"></span>borcu geciken</span><span class="chip">{{ vacant() }} boş daire</span></div>

      @for (b of blocks(); track b.id) {
        <section class="card card-pad stack">
          <div class="row"><span class="icon-tile m-structure"><svg lucideIcon="building"></svg></span><h2 class="flex-1">{{ b.name }}</h2><span class="chip">{{ b.units.length }} daire · {{ b.floorCount }} kat</span></div>
          <div class="grid gap-2 grid-cols-2 sm:grid-cols-3 lg:grid-cols-5 stagger">
            @for (u of filter(b); track u.id) {
              <button type="button" class="unit" [class.debt]="late(u.id)" (click)="select(u)">
                <span class="row gap-2"><span class="font-display font-extrabold">{{ u.unitNumber }}</span><span class="text-xs muted">{{ u.floorNumber }}. kat</span></span>
                @for (o of u.activeOccupancies; track o.id) { <span class="text-sm truncate"><span class="chip !py-0 mr-1">{{ o.role === 1 ? 'M' : 'K' }}</span>{{ o.fullName }}</span> }
                @if (u.activeOccupancies.length === 0) { <span class="text-sm muted">Boş</span> }
                @if (balance(u.id) > 0) { <span class="text-xs num font-bold" [style.color]="late(u.id) ? 'var(--c-danger)' : 'var(--c-text-2)'">{{ balance(u.id) | money }}</span> }
              </button>
            }
          </div>
        </section>
      }
    </div>

    <!-- Unit detail -->
    <app-modal [open]="!!unit()" [title]="unit() ? unit()!.blockName + ' / ' + unit()!.unitNumber : ''" [subtitle]="unit() ? unit()!.areaSquareMeters + ' m² · arsa payı ' + unit()!.landShareRatio : null" (closed)="unit.set(null)">
      @if (unit(); as u) {
        <div class="stack">
          @for (o of u.activeOccupancies; track o.id) {
            <div class="row p-3 rounded-[var(--r-md)]" style="background:var(--c-surface-2)">
              <span class="icon-tile m-member" style="width:2.25rem;height:2.25rem"><svg lucideIcon="user"></svg></span>
              <div class="flex-1"><p class="font-bold">{{ o.fullName }} <span class="chip ml-1">{{ o.role === 1 ? 'Kat maliki' : 'Kiracı' }}</span></p><p class="text-sm muted">{{ o.phoneNumber ?? '' }} {{ o.email ?? '' }} · {{ o.startDate }}'den beri</p></div>
            </div>
          } @empty { <p class="muted">Bu dairede kayıtlı kimse yok.</p> }
          @if (session.isManager()) {
            <h3 class="mt-2">Sakin değişikliği</h3>
            <div class="segmented self-start"><button [class.active]="tRole === 1" (click)="tRole = 1">Kat maliki</button><button [class.active]="tRole === 2" (click)="tRole = 2">Kiracı</button></div>
            <div class="grid sm:grid-cols-2 gap-3">
              <div class="field"><label for="tn">Ad soyad</label><input id="tn" class="input" [(ngModel)]="tName" /></div>
              <div class="field"><label for="td">Başlangıç</label><input id="td" class="input" type="date" [(ngModel)]="tDate" /></div>
              <div class="field"><label for="tp">Telefon</label><input id="tp" class="input" type="tel" [(ngModel)]="tPhone" /></div>
              <div class="field"><label for="te">E-posta</label><input id="te" class="input" type="email" [(ngModel)]="tEmail" /></div>
            </div>
            <label class="check"><input type="checkbox" [(ngModel)]="tClose" />Önceki {{ tRole === 1 ? 'malikin' : 'kiracının' }} kaydını bu tarihte kapat</label>
            <p class="hint">Borçlar gün sayısına ya da dönem başına göre (Site ayarları → Finans) eski ve yeni kişiye bölünür. Uygulamaya girmesi için ayrıca davet gönderin.</p>
            <div class="row justify-end">
              <a class="btn btn-ghost" routerLink="/panel/yonetim/uyeler" [queryParams]="{ daire: u.id }"><svg lucideIcon="user-plus"></svg>Davet gönder</a>
              <a class="btn btn-secondary" routerLink="/panel/yonetim/tahsilat"><svg lucideIcon="hand-coins"></svg>Hesabı</a>
              <button class="btn btn-primary" (click)="transfer()" [disabled]="busy() || !tName.trim()">Kaydet</button>
            </div>
          }
        </div>
      }
    </app-modal>

    <app-modal [open]="blockOpen()" title="Blok ekle" (closed)="blockOpen.set(false)">
      <div class="stack">
        <div class="grid grid-cols-2 gap-3"><div class="field"><label for="bn">Blok adı</label><input id="bn" class="input" [(ngModel)]="bName" /></div>
          <div class="field"><label for="bf">Kat sayısı</label><input id="bf" class="input" type="number" min="1" [(ngModel)]="bFloors" /></div></div>
        <div class="row justify-end"><button class="btn btn-secondary" (click)="blockOpen.set(false)">Vazgeç</button><button class="btn btn-primary" (click)="addBlock()" [disabled]="busy() || !bName.trim()">Ekle</button></div>
      </div>
    </app-modal>

    <app-modal [open]="unitOpen()" title="Daire ekle" (closed)="unitOpen.set(false)">
      <div class="stack">
        <div class="grid sm:grid-cols-2 gap-3">
          <div class="field"><label for="ub">Blok</label><select id="ub" class="select" [(ngModel)]="uBlock">@for (b of structure()?.blocks ?? []; track b.id) { <option [value]="b.id">{{ b.name }}</option> }</select></div>
          <div class="field"><label for="un">Daire no</label><input id="un" class="input" [(ngModel)]="uNumber" /></div>
          <div class="field"><label for="uf">Kat</label><input id="uf" class="input" type="number" [(ngModel)]="uFloor" /></div>
          <div class="field"><label for="ut">Tür</label><select id="ut" class="select" [(ngModel)]="uType"><option [ngValue]="1">Konut</option><option [ngValue]="2">Dükkân</option><option [ngValue]="3">Ofis</option><option [ngValue]="4">Ortak alan</option></select></div>
          <div class="field"><label for="ua">Brüt m²</label><input id="ua" class="input" type="number" min="0" [(ngModel)]="uArea" /></div>
          <div class="field"><label for="ul">Arsa payı</label><input id="ul" class="input" type="number" min="0" step="0.0001" [(ngModel)]="uLand" /></div>
        </div>
        <div class="row justify-end"><button class="btn btn-secondary" (click)="unitOpen.set(false)">Vazgeç</button><button class="btn btn-primary" (click)="addUnit()" [disabled]="busy() || !uNumber.trim()">Ekle</button></div>
      </div>
    </app-modal>

    <app-modal [open]="importOpen()" title="Daireleri ve sakinleri aktar" subtitle="Excel'de farklı kaydet → CSV (noktalı virgül) seçin ya da tabloyu buraya yapıştırın." (closed)="importOpen.set(false)">
      <div class="stack">
        <p class="text-sm">Sütunlar: <code class="text-xs">Blok;Daire No;Kat;m²;Arsa Payı;Malik Adı;Malik Tel;Kiracı Adı;Kiracı Tel</code></p>
        <input type="file" class="input" accept=".csv,.txt" (change)="readFile($any($event.target))" />
        <textarea class="textarea font-mono text-xs" rows="8" [(ngModel)]="csv" placeholder="A Blok;1;1;120;0,05;Ahmet Yılmaz;05321112233;;"></textarea>
        <div class="row justify-end"><button class="btn btn-secondary" (click)="importOpen.set(false)">Vazgeç</button><button class="btn btn-primary" (click)="importCsv()" [disabled]="busy() || !csv.trim()"><svg lucideIcon="upload"></svg>Aktar</button></div>
      </div>
    </app-modal>
  `
})
export class StructurePage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  readonly structure = signal<Structure | null>(null);
  readonly aging = signal<AgingRow[]>([]);
  readonly unit = signal<Unit | null>(null);
  readonly q = signal('');
  readonly busy = signal(false);
  readonly blockOpen = signal(false);
  readonly unitOpen = signal(false);
  readonly importOpen = signal(false);
  tRole = 2; tName = ''; tPhone = ''; tEmail = ''; tDate = todayIso(); tClose = true;
  bName = ''; bFloors = 5;
  uBlock = ''; uNumber = ''; uFloor = 1; uType = 1; uArea = 0; uLand = 0;
  csv = '';

  readonly blocks = computed(() => this.structure()?.blocks ?? []);
  readonly allUnits = computed(() => this.blocks().flatMap(b => b.units));
  readonly vacant = computed(() => this.allUnits().filter(u => u.activeOccupancies.length === 0).length);
  readonly summary = computed(() => `${this.blocks().length} blok · ${this.allUnits().length} daire`);

  constructor() {
    effect(() => { if (this.session.propertyId()) this.load(); });
  }

  load(): void {
    this.api.structure().subscribe(s => { this.structure.set(s); if (this.unit()) this.unit.set(this.allUnits().find(u => u.id === this.unit()!.id) ?? null); });
    if (this.session.has(1, 2)) this.api.aging().subscribe({ next: a => this.aging.set(a), error: () => {} });
  }

  filter(b: Block): Unit[] {
    const q = this.q().toLocaleLowerCase('tr');
    return b.units.filter(u => !q || `${u.unitNumber} ${u.activeOccupancies.map(o => o.fullName).join(' ')}`.toLocaleLowerCase('tr').includes(q));
  }
  balance(id: string): number { return this.aging().find(a => a.unitId === id)?.balanceMinorUnits ?? 0; }
  late(id: string): boolean { return (this.aging().find(a => a.unitId === id)?.maxOverdueDays ?? 0) > 0; }

  select(u: Unit): void { this.unit.set(u); this.tName = ''; this.tPhone = ''; this.tEmail = ''; this.tDate = todayIso(); this.tRole = u.activeOccupancies.some(o => o.role === 1) ? 2 : 1; }

  transfer(): void {
    this.busy.set(true);
    this.api.transferOccupancy(this.unit()!.id, { role: this.tRole, newFullName: this.tName.trim(), phoneNumber: this.tPhone.trim() || null, email: this.tEmail.trim() || null,
      effectiveDate: this.tDate, closePreviousActiveOfSameRole: this.tClose }).subscribe({
      next: () => { this.busy.set(false); this.toast.success('Sakin kaydedildi.'); this.load(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  addBlock(): void {
    this.busy.set(true);
    this.api.addBlock({ name: this.bName.trim(), floorCount: +this.bFloors }).subscribe({ next: () => { this.busy.set(false); this.blockOpen.set(false); this.bName = ''; this.load(); }, error: e => { this.busy.set(false); this.toast.error(errorText(e)); } });
  }

  newUnit(): void { this.uBlock = this.blocks()[0]?.id ?? ''; this.uNumber = ''; this.unitOpen.set(true); }
  addUnit(): void {
    this.busy.set(true);
    this.api.addUnit({ blockId: this.uBlock, unitNumber: this.uNumber.trim(), floorNumber: +this.uFloor, unitType: this.uType, areaSquareMeters: +this.uArea, landShareRatio: +this.uLand }).subscribe({
      next: () => { this.busy.set(false); this.unitOpen.set(false); this.toast.success('Daire eklendi.'); this.load(); this.session.loadPlan(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  readFile(input: HTMLInputElement): void {
    const f = input.files?.[0]; if (!f) return;
    const r = new FileReader();
    r.onload = () => { this.csv = String(r.result ?? ''); };
    r.readAsText(f, 'utf-8');
  }

  importCsv(): void {
    this.busy.set(true);
    this.api.importUnitsCsv(this.csv).subscribe({
      next: r => { this.busy.set(false); this.importOpen.set(false); this.csv = ''; this.toast.success(`${r.createdUnits} daire, ${r.createdOccupancies} sakin eklendi; ${r.skippedDuplicates} satır zaten vardı.`);
        r.warnings.slice(0, 3).forEach(w => this.toast.info(w)); this.load(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
}
