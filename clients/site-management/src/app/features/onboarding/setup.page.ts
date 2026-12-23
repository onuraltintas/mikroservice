import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { parseMoney } from '../../core/format';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { validIban } from '../../ui/iban';

interface BlockRow { name: string; floorCount: number; unitsPerFloor: number; unitPrefix: string; }

@Component({
  selector: 'app-setup',
  imports: [FormsModule, LucideDynamicIcon],
  styles: [`
    .steps { display:flex; gap:.5rem; }
    .steps span { flex:1; height:6px; border-radius:999px; background:var(--c-surface-3); transition: background var(--d-slow) var(--ease); }
    .steps span.on { background: var(--c-brand); }
    .type { border:2px solid var(--c-border); border-radius:var(--r-lg); padding:1rem; cursor:pointer; text-align:left; background:var(--c-surface); display:flex; gap:.75rem; align-items:center; transition: border-color var(--d-fast) ease; font: inherit; color: inherit; }
    .type.sel { border-color: var(--c-brand); background: var(--c-brand-tint); }
  `],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="max-w-3xl mx-auto page">
      <div>
        <p class="text-sm font-bold" style="color:var(--c-brand)">Adım {{ step() }} / 4</p>
        <h1 class="mt-1">{{ titles[step() - 1] }}</h1>
        <div class="steps mt-4" aria-hidden="true">@for (s of [1,2,3,4]; track s) { <span [class.on]="s <= step()"></span> }</div>
      </div>

      <div class="card card-pad stack">
        @switch (step()) {
          @case (1) {
            <div class="grid sm:grid-cols-2 gap-3">
              @for (t of types; track t.id) {
                <button type="button" class="type" [class.sel]="type === t.id" (click)="type = t.id">
                  <span class="icon-tile m-structure"><svg [lucideIcon]="t.icon"></svg></span>
                  <span><span class="block font-bold">{{ t.label }}</span><span class="block text-sm muted">{{ t.hint }}</span></span>
                </button>
              }
            </div>
            <div class="field"><label for="nm">Apartman / site adı</label><input id="nm" class="input" [(ngModel)]="name" placeholder="Ör. Çınar Park Sitesi" /></div>
            <div class="grid sm:grid-cols-2 gap-3">
              <div class="field"><label for="ct">İl</label><input id="ct" class="input" [(ngModel)]="city" /></div>
              <div class="field"><label for="ds">İlçe</label><input id="ds" class="input" [(ngModel)]="district" /></div>
            </div>
            <div class="field"><label for="ad">Adres</label><input id="ad" class="input" [(ngModel)]="address" /></div>
          }
          @case (2) {
            <p class="muted">Her blok için kat sayısını ve kattaki daire sayısını girin. Daire numaralarını, alanları ve sakinleri sonra düzenleyebilir ya da Excel'den aktarabilirsiniz.</p>
            @for (b of blocks(); track $index; let i = $index) {
              <div class="grid grid-cols-2 sm:grid-cols-[1.5fr_1fr_1fr_1fr_auto] gap-3 items-end p-3 rounded-[var(--r-md)]" style="background:var(--c-surface-2)">
                <div class="field col-span-2 sm:col-span-1"><label [for]="'bn' + i">Blok adı</label><input [id]="'bn' + i" class="input" [(ngModel)]="b.name" /></div>
                <div class="field"><label [for]="'bf' + i">Kat sayısı</label><input [id]="'bf' + i" class="input" type="number" min="1" max="80" [(ngModel)]="b.floorCount" (ngModelChange)="touch()" /></div>
                <div class="field"><label [for]="'bu' + i">Kattaki daire</label><input [id]="'bu' + i" class="input" type="number" min="1" max="40" [(ngModel)]="b.unitsPerFloor" (ngModelChange)="touch()" /></div>
                <div class="field"><label [for]="'bp' + i">Numara öneki</label><input [id]="'bp' + i" class="input" [(ngModel)]="b.unitPrefix" placeholder="A" maxlength="6" /></div>
                <button type="button" class="btn btn-ghost btn-icon" (click)="removeBlock(i)" [disabled]="blocks().length === 1" aria-label="Bloğu sil"><svg lucideIcon="trash"></svg></button>
              </div>
            }
            <div class="row">
              <button type="button" class="btn btn-secondary" (click)="addBlock()"><svg lucideIcon="plus"></svg>Blok ekle</button>
              <span class="spacer"></span>
              <span class="chip chip-brand text-sm">Toplam {{ unitCount() }} daire</span>
            </div>
            @if (unitCount() > 300) { <div class="alert alert-warning"><svg lucideIcon="info"></svg><span>Deneme sürümünde en çok 300 daire açılır. Daha büyük siteler için bizimle iletişime geçin.</span></div> }
          }
          @case (3) {
            <p class="muted">Sitenin parasının durduğu ilk hesap. Banka hesabı seçerseniz sakinler havale yaparken bu IBAN'ı görür. Başka hesapları sonra ekleyebilirsiniz.</p>
            <div class="segmented"><button type="button" [class.active]="accType === 2" (click)="accType = 2">Banka hesabı</button><button type="button" [class.active]="accType === 1" (click)="accType = 1">Kasa (nakit)</button></div>
            <div class="grid sm:grid-cols-2 gap-3">
              <div class="field"><label for="an">Hesap adı</label><input id="an" class="input" [(ngModel)]="accName" /></div>
              <div class="field"><label for="ob">Açılış bakiyesi (₺)</label><input id="ob" class="input num" inputmode="decimal" [(ngModel)]="opening" placeholder="0,00" /></div>
            </div>
            @if (accType === 2) {
              <div class="field"><label for="ib">IBAN</label><input id="ib" class="input num" [class.invalid]="iban && !ibanOk()" [(ngModel)]="iban" placeholder="TR00 0000 0000 0000 0000 0000 00" />
                @if (iban && !ibanOk()) { <span class="error-text">IBAN geçerli değil.</span> } @else { <span class="hint">Banka adı IBAN'dan bulunur.</span> }</div>
            }
          }
          @case (4) {
            <div class="grid sm:grid-cols-3 gap-3">
              <div class="p-4 rounded-[var(--r-md)]" style="background:var(--c-surface-2)"><p class="text-sm muted">Site</p><p class="font-bold">{{ name }}</p><p class="text-sm muted">{{ city }} {{ district }}</p></div>
              <div class="p-4 rounded-[var(--r-md)]" style="background:var(--c-surface-2)"><p class="text-sm muted">Yapı</p><p class="font-bold">{{ blocks().length }} blok · {{ unitCount() }} daire</p></div>
              <div class="p-4 rounded-[var(--r-md)]" style="background:var(--c-surface-2)"><p class="text-sm muted">İlk hesap</p><p class="font-bold">{{ accName }}</p><p class="text-sm muted num break-all">{{ accType === 2 ? iban : 'Kasa' }}</p></div>
            </div>
            <div class="alert alert-success"><svg lucideIcon="sparkles"></svg><span>Kurulumdan sonra 30 günlük deneme başlar. Sonraki adım: aidat planını oluşturmak — her ay kendiliğinden borçlandırılır.</span></div>
          }
        }
        @if (error()) { <div class="alert alert-danger"><svg lucideIcon="circle-x"></svg><span>{{ error() }}</span></div> }
        <div class="row">
          @if (step() > 1) { <button class="btn btn-secondary" (click)="step.set(step() - 1)"><svg lucideIcon="arrow-left"></svg>Geri</button> }
          <span class="spacer"></span>
          @if (step() < 4) { <button class="btn btn-primary" (click)="next()">Devam<svg lucideIcon="arrow-right"></svg></button> }
          @else { <button class="btn btn-primary" (click)="create()" [disabled]="busy()"><svg lucideIcon="check"></svg>Siteyi oluştur</button> }
        </div>
      </div>
    </div>
  `
})
export class SetupPage {
  private readonly api = inject(ApiService);
  private readonly session = inject(SessionService);
  private readonly router = inject(Router);
  private readonly toast = inject(ToastService);
  readonly titles = ['Siteniz hakkında', 'Bloklar ve daireler', 'Kasa ve banka hesabı', 'Kontrol edip oluşturun'];
  readonly types = [
    { id: 1, label: 'Apartman', hint: 'Tek bina', icon: 'building' },
    { id: 2, label: 'Site', hint: 'Birden çok blok', icon: 'building-complex' },
    { id: 3, label: 'Rezidans', hint: 'Hizmetli konut', icon: 'house' },
    { id: 4, label: 'İş merkezi', hint: 'Ofis ve dükkânlar', icon: 'briefcase' }
  ];
  readonly step = signal(1);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  readonly version = signal(0);
  type = 1; name = ''; city = ''; district = ''; address = '';
  readonly blocks = signal<BlockRow[]>([{ name: 'A Blok', floorCount: 5, unitsPerFloor: 2, unitPrefix: 'A' }]);
  accType = 2; accName = 'Site banka hesabı'; opening = ''; iban = '';
  readonly unitCount = computed(() => { this.version(); return this.blocks().reduce((s, b) => s + Math.max(1, +b.floorCount || 1) * Math.max(1, +b.unitsPerFloor || 1), 0); });

  touch(): void { this.version.update(v => v + 1); }
  ibanOk(): boolean { return validIban(this.iban); }
  addBlock(): void { const n = String.fromCharCode(65 + this.blocks().length); this.blocks.update(b => [...b, { name: `${n} Blok`, floorCount: 5, unitsPerFloor: 2, unitPrefix: n }]); }
  removeBlock(i: number): void { this.blocks.update(b => b.filter((_, j) => j !== i)); }

  next(): void {
    this.error.set(null);
    if (this.step() === 1 && !this.name.trim()) { this.error.set('Site adını yazın.'); return; }
    if (this.step() === 2 && (this.blocks().some(b => !b.name.trim()) || this.unitCount() > 300)) { this.error.set('Blok adlarını yazın; deneme sürümünde en çok 300 daire açılır.'); return; }
    if (this.step() === 3) {
      if (!this.accName.trim()) { this.error.set('Hesaba bir ad verin.'); return; }
      if (this.accType === 2 && !this.ibanOk()) { this.error.set('Geçerli bir IBAN yazın.'); return; }
      if (this.opening && parseMoney(this.opening) === null) { this.error.set('Açılış bakiyesi geçerli değil.'); return; }
    }
    this.step.update(s => s + 1);
  }

  create(): void {
    this.busy.set(true); this.error.set(null);
    this.api.setup({
      name: this.name.trim(), propertyType: this.type, city: this.city.trim() || null, district: this.district.trim() || null, address: this.address.trim() || null,
      monthlyLateFeePercent: 5, openingAccountName: this.accName.trim(), openingAccountType: this.accType, bankName: null,
      iban: this.accType === 2 ? this.iban.replace(/\s/g, '').toUpperCase() : null, openingBalanceMinorUnits: parseMoney(this.opening) ?? 0,
      blocks: this.blocks().map(b => ({ name: b.name.trim(), floorCount: +b.floorCount, unitsPerFloor: +b.unitsPerFloor, unitPrefix: b.unitPrefix.trim() || null }))
    }).subscribe({
      next: s => this.session.loadProperties().subscribe(() => {
        this.session.select(s.propertyId);
        this.toast.success('Siteniz hazır. Şimdi aidat planını oluşturalım.');
        this.router.navigate(['/panel/yonetim/borclandirma'], { queryParams: { sekme: 'planlar', yeni: 1 } });
      }),
      error: e => { this.busy.set(false); this.error.set(errorText(e)); }
    });
  }
}
