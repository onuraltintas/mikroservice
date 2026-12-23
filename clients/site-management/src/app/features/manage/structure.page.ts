import { Component, computed, effect, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { AgingRow, Block, Occupancy, Resident, Structure, Unit, UnitImportResult, UnitMessage } from '../../core/models';
import { saveBlob, todayIso } from '../../core/format';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { ConfirmService } from '../../ui/confirm.service';
import { ModalComponent } from '../../ui/modal.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { MoneyPipe, TrDatePipe, TrDateTimePipe } from '../../ui/pipes';

@Component({
  selector: 'app-structure',
  imports: [FormsModule, RouterLink, LucideDynamicIcon, PageHeaderComponent, ModalComponent, MoneyPipe, TrDatePipe, TrDateTimePipe],
  styles: [`
    .unit { border:1px solid var(--c-border); border-radius:var(--r-md); padding:.75rem; background:var(--c-surface); display:flex; flex-direction:column; gap:.35rem; text-align:left; cursor:pointer; transition: border-color var(--d-fast) ease, transform var(--d-base) var(--ease); font: inherit; color: inherit; }
    .unit:hover { border-color: var(--c-m-structure); transform: translateY(-1px); }
    .unit.debt { border-left: 4px solid var(--c-danger); }
  `],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page">
      <app-page-header title="Daireler ve sakinler" [subtitle]="summary()" icon="building-complex" module="m-structure">
        <button class="btn btn-secondary" (click)="exportUnits()" [disabled]="exportBusy()"><svg lucideIcon="file-spreadsheet"></svg>Excel'e aktar</button>
        @if (session.isManager()) {
          <button class="btn btn-secondary" (click)="openImport()"><svg lucideIcon="upload"></svg>Excel'den aktar</button>
          <button class="btn btn-secondary" (click)="blockOpen.set(true)"><svg lucideIcon="plus"></svg>Blok</button>
          <button class="btn btn-primary" (click)="newUnit()"><svg lucideIcon="plus"></svg>Daire</button>
        }
      </app-page-header>

      <div class="row"><input class="input max-w-sm" [ngModel]="q()" (ngModelChange)="q.set($event)" placeholder="Daire ya da kişi ara" aria-label="Ara" />
        <span class="chip"><span class="dot" style="color:var(--c-danger)"></span>borcu geciken</span><span class="chip">{{ vacant() }} boş daire</span></div>

      @for (b of blocks(); track b.id) {
        <section class="card card-pad stack">
          <div class="row"><span class="icon-tile m-structure"><svg lucideIcon="building"></svg></span><h2 class="flex-1">{{ b.name }}</h2><span class="chip">{{ b.units.length }} daire · {{ b.floorCount }} kat</span>
            @if (session.isManager() && b.units.length === 0 && blocks().length > 1) {
              <button type="button" class="btn btn-ghost btn-sm" (click)="removeBlock(b)" [disabled]="busy()"><svg lucideIcon="trash"></svg>Bloğu sil</button>
            }</div>
          @if (b.units.length === 0) { <p class="muted text-sm">Bu blokta daire yok.</p> }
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
          @if (session.isManager()) {
            @if (editing()) {
              <!-- 14.12.2026: a unit entered with a wrong number, floor, area or land share is corrected here. -->
              <div class="stack p-3 rounded-[var(--r-md)]" style="border:1px solid var(--c-border)">
                <h3>Daire bilgileri</h3>
                <div class="grid sm:grid-cols-2 gap-3">
                  <div class="field"><label for="eb">Blok</label><select id="eb" class="select" [(ngModel)]="eBlock">@for (b of blocks(); track b.id) { <option [value]="b.id">{{ b.name }}</option> }</select></div>
                  <div class="field"><label for="en">Daire no</label><input id="en" class="input" maxlength="32" [(ngModel)]="eNumber" /></div>
                  <div class="field"><label for="ef">Kat</label><input id="ef" class="input" type="number" [(ngModel)]="eFloor" /></div>
                  <div class="field"><label for="et">Tür</label><select id="et" class="select" [(ngModel)]="eType"><option [ngValue]="1">Konut</option><option [ngValue]="2">Dükkân</option><option [ngValue]="3">Ofis</option><option [ngValue]="4">Ortak alan</option></select></div>
                  <div class="field"><label for="ea">Brüt m²</label><input id="ea" class="input" type="number" min="0" [(ngModel)]="eArea" /></div>
                  <div class="field"><label for="el">Arsa payı</label><input id="el" class="input" type="number" min="0" step="0.0001" [(ngModel)]="eLand" /></div>
                </div>
                <p class="hint">Yazılmış borçlar değişmez; yeni m² ve arsa payı bundan sonraki borçlandırmalarda kullanılır.</p>
                <div class="row justify-end"><button type="button" class="btn btn-secondary" (click)="editing.set(false)">Vazgeç</button>
                  <button type="button" class="btn btn-primary" (click)="saveUnit(u)" [disabled]="busy() || !eNumber.trim()">Bilgileri kaydet</button></div>
              </div>
            } @else {
              <!-- 15.12.2026: deleting the flat sits apart from the save button, so it is not pressed by mistake. -->
              <div class="row">
                <button type="button" class="btn btn-secondary" (click)="startEdit(u)"><svg lucideIcon="pencil"></svg>Bilgileri düzenle</button>
                <span class="spacer"></span>
                <button type="button" class="btn btn-ghost btn-sm" style="color:var(--c-danger)" (click)="removeUnit(u)" [disabled]="busy()"><svg lucideIcon="trash"></svg>Daireyi sil</button>
              </div>
            }
          }
          @for (o of u.activeOccupancies; track o.id) {
            @if (endOcc() === o.id) {
              <!-- 18.12.2026: the tenant moves out and nobody moves in; from the next charge run on the owner pays. -->
              <div class="stack p-3 rounded-[var(--r-md)]" style="border:1px solid var(--c-border)">
                <h3>{{ o.fullName }} daireden çıktı</h3>
                <div class="field sm:max-w-xs"><label for="xd">Dairedeki son günü</label><input id="xd" class="input" type="date" [(ngModel)]="xDate" /></div>
                @if (openOf(o.id) > 0) {
                  <div class="alert alert-warning" role="status"><svg lucideIcon="triangle-exclamation-point"></svg>
                    <div class="stack gap-2"><span><strong>{{ o.fullName }}</strong> adına <strong class="num">{{ openOf(o.id) | money }}</strong> ödenmemiş borç var. Bu borç onda kalır, malike geçmez.</span>
                      <label class="check"><input type="checkbox" [(ngModel)]="xAck" />Biliyorum, borç kiracıda kalsın</label></div></div>
                }
                <p class="hint">Bu tarihten sonraki borçlandırmalar kat malikine yazılır. Daireye yeni kiracı girdiyse bunun yerine aşağıdaki "Sakin değişikliği"ni kullanın.</p>
                <div class="row justify-end"><button type="button" class="btn btn-secondary" (click)="endOcc.set(null)">Vazgeç</button>
                  <button type="button" class="btn btn-primary" (click)="endTenancy(o.id)" [disabled]="busy() || !xDate || (openOf(o.id) > 0 && !xAck)">Kaydet</button></div>
              </div>
            } @else if (editOcc() === o.id) {
              <!-- 14.12.2026: a wrong name, phone or e-mail is corrected here; dates and money stay as they are. -->
              <div class="stack p-3 rounded-[var(--r-md)]" style="border:1px solid var(--c-border)">
                <h3>{{ o.role === 1 ? 'Kat maliki' : 'Kiracı' }} bilgileri</h3>
                <div class="grid sm:grid-cols-3 gap-3">
                  <div class="field"><label for="on">Ad soyad</label><input id="on" class="input" maxlength="160" [(ngModel)]="oName" /></div>
                  <div class="field"><label for="op">Telefon</label><input id="op" class="input" type="tel" maxlength="32" [(ngModel)]="oPhone" /></div>
                  <div class="field"><label for="oe">E-posta</label><input id="oe" class="input" type="email" maxlength="160" [(ngModel)]="oEmail" /></div>
                </div>
                <label class="check"><input type="checkbox" [(ngModel)]="oNoContact" />Bu kişiye SMS ve e-posta gönderme</label>
                <p class="hint">Yalnız yazım düzeltmesi içindir. Kişi değiştiyse aşağıdaki "Sakin değişikliği"ni kullanın. Uygulama hesabı olmayan sakinlere
                  hatırlatmalar bu telefon ve e-postaya, kişiye özel ödeme bağlantısıyla gider.</p>
                <div class="row justify-end"><button type="button" class="btn btn-secondary" (click)="editOcc.set(null)">Vazgeç</button>
                  <button type="button" class="btn btn-primary" (click)="saveOccupancy(o)" [disabled]="busy() || !oName.trim()">Kaydet</button></div>
              </div>
            } @else {
              <div class="row p-3 rounded-[var(--r-md)]" style="background:var(--c-surface-2)">
                <span class="icon-tile m-member" style="width:2.25rem;height:2.25rem"><svg lucideIcon="user"></svg></span>
                <div class="flex-1"><p class="font-bold">{{ o.fullName }} <span class="chip ml-1">{{ o.role === 1 ? 'Kat maliki' : 'Kiracı' }}</span></p>
                  <p class="text-sm muted">{{ o.phoneNumber ?? '' }} {{ o.email ?? '' }} · {{ o.startDate | trDate }}'den beri
                    @if (resident(o.id); as r) { @if (r.hasAccount) { <span class="chip ml-1">Uygulamada</span> } @if (r.noContact) { <span class="chip chip-warning ml-1">SMS/e-posta kapalı</span> } }</p>
                  @if (openOf(o.id) > 0) { <p class="text-sm num font-bold" style="color:var(--c-danger)">Açık borç {{ openOf(o.id) | money }}</p> }</div>
                @if (session.isManager()) {
                  @if (o.role === 2) {
                    <button type="button" class="btn btn-ghost btn-sm max-md:min-h-[44px]" (click)="startEnd(o.id)" [disabled]="busy()" [attr.aria-label]="o.fullName + ' daireden çıktı'" title="Kiracı çıktı, yeni kiracı yok"><svg lucideIcon="door-open"></svg>Çıktı</button>
                  }
                  <button type="button" class="btn btn-ghost btn-icon btn-sm" (click)="startOccEdit(o)" [disabled]="busy()" [attr.aria-label]="o.fullName + ' bilgilerini düzenle'" title="Bilgileri düzenle"><svg lucideIcon="pencil"></svg></button>
                  <button type="button" class="btn btn-ghost btn-icon btn-sm" (click)="removeOccupancy(o.id, o.fullName)" [disabled]="busy()" [attr.aria-label]="o.fullName + ' kaydını sil'" title="Kaydı sil"><svg lucideIcon="trash"></svg></button>
                }
              </div>
            }
          } @empty { <p class="muted">Bu dairede kayıtlı kimse yok.</p> }
          @if (messages().length) {
            <!-- 14.12.2026: what the site sent to the people of this unit, by which channel (addresses masked). -->
            <details class="stack">
              <summary class="cursor-pointer font-semibold">Gönderilenler ({{ messages().length }}{{ messagesMore() ? '+' : '' }})</summary>
              <div class="list mt-2 max-h-64 overflow-y-auto">
                @for (m of messages(); track $index) {
                  <div class="list-item py-2 text-sm">
                    <span class="chip w-20 justify-center shrink-0">{{ channelText(m.channel) }}</span>
                    <div class="flex-1 min-w-0"><p class="truncate">{{ m.title }}</p><p class="text-xs muted truncate">{{ m.personName ?? '' }} {{ m.recipient }}</p></div>
                    <span class="text-xs muted shrink-0">{{ m.sentAtUtc | trDateTime }}</span></div>
                }
                @if (messagesMore()) { <button type="button" class="btn btn-ghost btn-sm w-full max-md:min-h-[44px]" (click)="moreMessages()">Daha eski mesajlar</button> }
              </div>
            </details>
          }
          @if (pastResidents().length) {
            <!-- 14.12.2026: people who lived in or owned the unit before, with what they still owe. -->
            <details class="stack" [open]="pastOpenDebt() > 0">
              <summary class="cursor-pointer font-semibold">Eski sakinler ({{ pastResidents().length }})@if (pastOpenDebt() > 0) { <span class="num" style="color:var(--c-danger)"> · açık borç {{ pastOpenDebt() | money }}</span> }</summary>
              <div class="stack gap-2 mt-2">
                @for (r of pastResidents(); track r.id) {
                  <div class="row p-3 rounded-[var(--r-md)]" style="border:1px solid var(--c-border)">
                    <div class="flex-1"><p class="font-semibold">{{ r.fullName }} <span class="chip ml-1">{{ r.role === 1 ? 'Kat maliki' : 'Kiracı' }}</span></p>
                      <p class="text-sm muted">{{ r.startDate | trDate }} – {{ r.endDate | trDate }}@if (r.phoneNumber) { · {{ r.phoneNumber }} }</p>
                      <p class="text-sm num">Borç {{ r.chargedMinorUnits | money }} · Ödenen {{ r.paidMinorUnits | money }} ·
                        <span [style.color]="r.openMinorUnits > 0 ? 'var(--c-danger)' : null" [class.font-bold]="r.openMinorUnits > 0">Açık {{ r.openMinorUnits | money }}</span></p></div>
                  </div>
                }
              </div>
            </details>
          }
          @if (session.isManager()) {
            <h3 class="mt-2">Sakin değişikliği</h3>
            <div class="segmented self-start"><button [class.active]="tRole === 1" (click)="tRole = 1">Kat maliki</button><button [class.active]="tRole === 2" (click)="tRole = 2">Kiracı</button></div>
            <div class="grid sm:grid-cols-2 gap-3">
              <div class="field"><label for="tn">Ad soyad</label><input id="tn" class="input" [(ngModel)]="tName" /></div>
              <div class="field"><label for="td">Başlangıç</label><input id="td" class="input" type="date" [(ngModel)]="tDate" /></div>
              <div class="field"><label for="tp">Telefon</label><input id="tp" class="input" type="tel" [(ngModel)]="tPhone" /></div>
              <div class="field"><label for="te">E-posta</label><input id="te" class="input" type="email" [(ngModel)]="tEmail" /></div>
            </div>
            <label class="check"><input type="checkbox" [(ngModel)]="tClose" />Önceki {{ tRole === 1 ? 'malikin' : 'kiracının' }} kaydını kapat (son günü başlangıçtan bir gün önce olur)</label>
            @if (leavingDebt(); as debt) {
              <!-- 14.12.2026: the person leaving still owes; that debt stays with them and does not pass to the new person. -->
              <div class="alert alert-warning" role="status"><svg lucideIcon="triangle-exclamation-point"></svg>
                <div class="stack gap-2"><span><strong>{{ leavingNames() }}</strong> adına <strong class="num">{{ debt | money }}</strong> ödenmemiş borç var. Bu borç onda kalır, yeni kişiye geçmez.</span>
                  <label class="check"><input type="checkbox" [(ngModel)]="ackDebt" />Biliyorum, borç eski kişide kalsın</label></div></div>
            }
            <p class="hint">Borçlar gün sayısına ya da dönem başına göre (Site ayarları → Finans) eski ve yeni kişiye bölünür. Uygulamaya girmesi için ayrıca davet gönderin.</p>
            <div class="row sticky bottom-0 -mx-5 -mb-5 px-5 py-3 border-t border-[var(--c-border)] bg-[var(--c-surface)]">
              <a class="btn btn-ghost" routerLink="/panel/yonetim/uyeler" [queryParams]="{ daire: u.id }"><svg lucideIcon="user-plus"></svg>Davet gönder</a>
              <a class="btn btn-secondary" routerLink="/panel/yonetim/tahsilat" [queryParams]="{ daire: u.id }"><svg lucideIcon="hand-coins"></svg>Hesabı</a>
              <span class="spacer"></span>
              <button class="btn btn-primary" (click)="transfer()" [disabled]="busy() || !tName.trim() || (leavingDebt() > 0 && !ackDebt)">Kaydet</button>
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

    <app-modal [open]="importOpen()" title="Daireleri ve sakinleri Excel'den aktarın" subtitle="Şablonu indirin, örnek satırları silip kendi dairelerinizi yazın, sonra dosyayı yükleyin." (closed)="importOpen.set(false)">
      <div class="stack">
        @if (importResult(); as r) {
          <div class="alert alert-success" role="status"><svg lucideIcon="circle-check"></svg>
            <span>{{ r.createdUnits }} daire ve {{ r.createdOccupancies }} sakin eklendi.@if (r.skippedDuplicates) { {{ r.skippedDuplicates }} satır sistemde zaten vardı, atlandı. }</span></div>
          @if (r.warnings.length) {
            <div class="alert alert-warning" role="status"><svg lucideIcon="triangle-exclamation-point"></svg>
              <div class="stack gap-1"><strong>Aktarılmayan satırlar ({{ r.warnings.length }})</strong>
                <ul class="text-sm list-disc pl-5">@for (w of r.warnings.slice(0, 20); track $index) { <li>{{ w }}</li> }</ul>
                @if (r.warnings.length > 20) { <span class="text-sm">… ve {{ r.warnings.length - 20 }} satır daha.</span> }</div></div>
          }
          <div class="row justify-end"><button class="btn btn-primary" (click)="importOpen.set(false)">Tamam</button></div>
        } @else {
          <ol class="stack gap-3 text-sm">
            <li class="row items-start flex-nowrap gap-3"><span class="chip chip-brand shrink-0">1</span>
              <div class="stack gap-2"><span>Excel şablonunu indirin. İçinde üç örnek satır ve her sütunun açıklaması var.</span>
                <button type="button" class="btn btn-secondary self-start" (click)="downloadTemplate()" [disabled]="templateBusy()"><svg lucideIcon="file-down"></svg>Şablonu indir (Excel)</button></div></li>
            <li class="row items-start flex-nowrap gap-3"><span class="chip chip-brand shrink-0">2</span>
              <span>Örnek satırları silin; her daireyi bir satıra yazın. Zorunlu olan yalnız <strong>Daire No</strong>; malik ve kiracı bilgileri isteğe bağlı.</span></li>
            <li class="row items-start flex-nowrap gap-3"><span class="chip chip-brand shrink-0">3</span>
              <div class="stack gap-2 flex-1"><label for="imp-file">Doldurduğunuz dosyayı seçin</label>
                <input id="imp-file" type="file" class="input" accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" (change)="pickFile($any($event.target))" />
                @if (importFile(); as f) { <span class="hint">{{ f.name }}</span> }</div></li>
          </ol>
          <details class="text-sm"><summary class="cursor-pointer font-semibold">Ya da Excel'den kopyalayıp buraya yapıştırın</summary>
            <textarea class="textarea font-mono text-xs mt-2" rows="6" [(ngModel)]="csv" placeholder="Başlık satırıyla birlikte (Blok, Daire No, Kat…) Excel'deki hücreleri seçip yapıştırın."></textarea>
          </details>
          @if (importError()) { <div class="alert alert-danger" role="alert"><svg lucideIcon="circle-x"></svg><span>{{ importError() }}</span></div> }
          <div class="row justify-end"><button class="btn btn-secondary" (click)="importOpen.set(false)">Vazgeç</button>
            <button class="btn btn-primary" (click)="runImport()" [disabled]="busy() || (!importFile() && !csv.trim())"><svg lucideIcon="upload"></svg>Aktar</button></div>
        }
      </div>
    </app-modal>
  `
})
export class StructurePage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  readonly structure = signal<Structure | null>(null);
  readonly aging = signal<AgingRow[]>([]);
  readonly unit = signal<Unit | null>(null);
  readonly editing = signal(false);
  eBlock = ''; eNumber = ''; eFloor = 1; eType = 1; eArea = 0; eLand = 0;
  readonly q = signal('');
  readonly busy = signal(false);
  readonly blockOpen = signal(false);
  readonly unitOpen = signal(false);
  readonly importOpen = signal(false);
  tRole = 2; tName = ''; tPhone = ''; tEmail = ''; tDate = todayIso(); tClose = true; ackDebt = false;
  readonly residents = signal<Resident[]>([]);
  readonly editOcc = signal<string | null>(null);
  /** 18.12.2026: the tenant whose move-out is being entered. */
  readonly endOcc = signal<string | null>(null);
  xDate = todayIso(); xAck = false;
  oName = ''; oPhone = ''; oEmail = ''; oNoContact = false;
  readonly messages = signal<UnitMessage[]>([]);
  /** 18.12.2026: a full page came back, so older messages may be waiting (the list stopped at 100). */
  readonly messagesMore = signal(false);
  bName = ''; bFloors = 5;
  uBlock = ''; uNumber = ''; uFloor = 1; uType = 1; uArea = 0; uLand = 0;
  csv = '';
  readonly importFile = signal<File | null>(null);
  readonly importError = signal<string | null>(null);
  readonly importResult = signal<UnitImportResult | null>(null);
  readonly templateBusy = signal(false);
  readonly exportBusy = signal(false);

  readonly blocks = computed(() => this.structure()?.blocks ?? []);
  readonly allUnits = computed(() => this.blocks().flatMap(b => b.units));
  readonly vacant = computed(() => this.allUnits().filter(u => u.activeOccupancies.length === 0).length);
  readonly summary = computed(() => `${this.blocks().length} blok · ${this.allUnits().length} daire`);
  readonly pastResidents = computed(() => this.residents().filter(r => !r.isActive));
  readonly pastOpenDebt = computed(() => this.pastResidents().reduce((t, r) => t + r.openMinorUnits, 0));

  constructor() {
    effect(() => { if (this.session.propertyId()) this.load(); });
  }

  load(): void {
    this.api.structure().subscribe(s => { this.structure.set(s); if (this.unit()) this.unit.set(this.allUnits().find(u => u.id === this.unit()!.id) ?? null); this.loadResidents(); });
    if (this.session.has(1, 2)) this.api.aging().subscribe({ next: a => this.aging.set(a), error: () => {} });
  }

  filter(b: Block): Unit[] {
    const q = this.q().toLocaleLowerCase('tr');
    return b.units.filter(u => !q || `${u.unitNumber} ${u.activeOccupancies.map(o => o.fullName).join(' ')}`.toLocaleLowerCase('tr').includes(q));
  }
  balance(id: string): number { return this.aging().find(a => a.unitId === id)?.balanceMinorUnits ?? 0; }
  late(id: string): boolean { return (this.aging().find(a => a.unitId === id)?.maxOverdueDays ?? 0) > 0; }

  select(u: Unit): void {
    this.unit.set(u); this.editing.set(false); this.editOcc.set(null); this.endOcc.set(null); this.ackDebt = false;
    this.tName = ''; this.tPhone = ''; this.tEmail = ''; this.tDate = todayIso(); this.tRole = u.activeOccupancies.some(o => o.role === 1) ? 2 : 1;
    this.residents.set([]); this.messages.set([]);
    this.loadResidents();
  }

  /** 14.12.2026: everyone who lived in or owned the selected unit, with their own balance (books readers only). */
  loadResidents(): void {
    const u = this.unit();
    if (!u || !this.session.isOversight()) { this.residents.set([]); this.messages.set([]); return; }
    this.api.residents(u.id).subscribe({ next: r => { if (this.unit()?.id === u.id) this.residents.set(r); }, error: () => this.residents.set([]) });
    this.api.unitMessages(u.id, 0, 50).subscribe({ next: m => { if (this.unit()?.id === u.id) { this.messages.set(m); this.messagesMore.set(m.length === 50); } }, error: () => this.messages.set([]) });
  }

  moreMessages(): void {
    const u = this.unit(); if (!u) return;
    this.api.unitMessages(u.id, this.messages().length, 50).subscribe(m => {
      if (this.unit()?.id !== u.id) return;
      this.messages.set([...this.messages(), ...m]); this.messagesMore.set(m.length === 50);
    });
  }

  resident(occupancyId: string): Resident | undefined { return this.residents().find(r => r.id === occupancyId); }
  channelText(c: string): string { return c === 'sms' ? 'SMS' : c === 'email' ? 'E-posta' : 'Bildirim'; }

  openOf(occupancyId: string): number { return this.residents().find(r => r.id === occupancyId)?.openMinorUnits ?? 0; }

  /** What the people a resident change would close still owe (0 when nothing is closed). */
  leavingDebt(): number {
    if (!this.tClose) return 0;
    return this.residents().filter(r => r.isActive && r.role === this.tRole).reduce((t, r) => t + r.openMinorUnits, 0);
  }
  leavingNames(): string { return this.residents().filter(r => r.isActive && r.role === this.tRole && r.openMinorUnits > 0).map(r => r.fullName).join(', '); }

  startOccEdit(o: Occupancy): void {
    this.endOcc.set(null); this.oName = o.fullName; this.oPhone = o.phoneNumber ?? ''; this.oEmail = o.email ?? ''; this.oNoContact = this.resident(o.id)?.noContact ?? false;
    this.editOcc.set(o.id);
  }

  saveOccupancy(o: Occupancy): void {
    this.busy.set(true);
    this.api.updateOccupancy(o.id, { fullName: this.oName.trim(), phoneNumber: this.oPhone.trim() || null, email: this.oEmail.trim() || null,
      noContact: this.session.isOversight() ? this.oNoContact : null }).subscribe({
      next: () => { this.busy.set(false); this.editOcc.set(null); this.toast.success('Sakin bilgileri kaydedildi.'); this.load(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e, 'Kaydedilemedi.')); }
    });
  }

  startEnd(occupancyId: string): void {
    this.editOcc.set(null); this.xDate = todayIso(); this.xAck = false; this.endOcc.set(occupancyId);
  }

  endTenancy(occupancyId: string): void {
    this.busy.set(true);
    this.api.endOccupancy(occupancyId, { lastDay: this.xDate, acknowledgeOpenDebt: this.xAck }).subscribe({
      next: () => { this.busy.set(false); this.endOcc.set(null); this.toast.success('Kiracının çıkışı kaydedildi. Sonraki borçlar malike yazılır.'); this.load(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e, 'Kaydedilemedi.')); }
    });
  }

  transfer(): void {
    this.busy.set(true);
    this.api.transferOccupancy(this.unit()!.id, { role: this.tRole, newFullName: this.tName.trim(), phoneNumber: this.tPhone.trim() || null, email: this.tEmail.trim() || null,
      effectiveDate: this.tDate, closePreviousActiveOfSameRole: this.tClose, acknowledgeOpenDebt: this.ackDebt }).subscribe({
      next: () => { this.busy.set(false); this.ackDebt = false; this.tName = ''; this.tPhone = ''; this.tEmail = ''; this.toast.success('Sakin kaydedildi.'); this.load(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  addBlock(): void {
    this.busy.set(true);
    this.api.addBlock({ name: this.bName.trim(), floorCount: +this.bFloors }).subscribe({ next: () => { this.busy.set(false); this.blockOpen.set(false); this.bName = ''; this.load(); }, error: e => { this.busy.set(false); this.toast.error(errorText(e)); } });
  }

  startEdit(u: Unit): void {
    this.eBlock = u.blockId; this.eNumber = u.unitNumber; this.eFloor = u.floorNumber; this.eType = u.unitType;
    this.eArea = u.areaSquareMeters; this.eLand = u.landShareRatio;
    this.editing.set(true);
  }

  saveUnit(u: Unit): void {
    this.busy.set(true);
    this.api.updateUnit(u.id, { blockId: this.eBlock, unitNumber: this.eNumber.trim(), floorNumber: +this.eFloor, unitType: +this.eType,
      areaSquareMeters: +this.eArea || 0, landShareRatio: +this.eLand || 0 }).subscribe({
      next: () => { this.busy.set(false); this.editing.set(false); this.toast.success('Daire bilgileri kaydedildi.'); this.load(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e, 'Kaydedilemedi.')); }
    });
  }

  /**
   * 07.12.2026: a unit, resident record or empty block entered by mistake. The service refuses (409, with the reason) anything
   * that already has charges, payments, an account or a membership.
   */
  async removeUnit(u: Unit): Promise<void> {
    const people = u.activeOccupancies.length ? ` Dairedeki ${u.activeOccupancies.length} sakin kaydı da silinir.` : '';
    const r = await this.confirm.ask({ title: `${u.blockName} / ${u.unitNumber} silinsin mi?`, danger: true, confirmText: 'Daireyi sil',
      text: `Yalnız yeni eklenmiş, borcu, ödemesi ya da başka işlemi olmayan daireler silinebilir.${people} Bu işlem geri alınamaz.` });
    if (!r.ok) return;
    this.run(this.api.deleteUnit(u.id), 'Daire silindi.', () => this.unit.set(null));
  }

  async removeOccupancy(id: string, name: string): Promise<void> {
    const r = await this.confirm.ask({ title: `${name} kaydı silinsin mi?`, danger: true, confirmText: 'Kaydı sil',
      text: 'Yanlış girilmiş bir sakin kaydı içindir; borcu ya da ödemesi olan kayıtlar silinemez. Sakin taşındıysa "Sakin değişikliği"ni kullanın.' });
    if (!r.ok) return;
    this.run(this.api.deleteOccupancy(id), 'Sakin kaydı silindi.');
  }

  async removeBlock(b: Block): Promise<void> {
    const r = await this.confirm.ask({ title: `${b.name} silinsin mi?`, danger: true, confirmText: 'Bloğu sil', text: 'Blokta daire yok; blok listeden kalkar.' });
    if (!r.ok) return;
    this.run(this.api.deleteBlock(b.id), 'Blok silindi.');
  }

  private run(call: ReturnType<ApiService['deleteUnit']>, done: string, after?: () => void): void {
    this.busy.set(true);
    call.subscribe({
      next: () => { this.busy.set(false); this.toast.success(done); after?.(); this.load(); this.session.loadPlan(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e, 'Silinemedi.')); }
    });
  }

  newUnit(): void { this.uBlock = this.blocks()[0]?.id ?? ''; this.uNumber = ''; this.unitOpen.set(true); }
  addUnit(): void {
    this.busy.set(true);
    this.api.addUnit({ blockId: this.uBlock, unitNumber: this.uNumber.trim(), floorNumber: +this.uFloor, unitType: this.uType, areaSquareMeters: +this.uArea, landShareRatio: +this.uLand }).subscribe({
      next: () => { this.busy.set(false); this.unitOpen.set(false); this.toast.success('Daire eklendi.'); this.load(); this.session.loadPlan(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  openImport(): void {
    this.importFile.set(null); this.importError.set(null); this.importResult.set(null); this.csv = '';
    this.importOpen.set(true);
  }

  pickFile(input: HTMLInputElement): void {
    this.importFile.set(input.files?.[0] ?? null);
    this.importError.set(null);
  }

  /** The list in the template's columns: edit it in Excel and load it back from "Excel'den aktar". */
  exportUnits(): void {
    this.exportBusy.set(true);
    this.api.download(this.api.unitsXlsxUrl()).subscribe({
      next: b => { this.exportBusy.set(false); saveBlob(b, `daireler-ve-sakinler-${todayIso()}.xlsx`); },
      error: e => { this.exportBusy.set(false); this.toast.error(errorText(e, 'Liste indirilemedi.')); }
    });
  }

  downloadTemplate(): void {
    this.templateBusy.set(true);
    this.api.download(this.api.importTemplateUrl()).subscribe({
      next: b => { this.templateBusy.set(false); saveBlob(b, 'site-takip-daire-sakin-sablonu.xlsx'); },
      error: e => { this.templateBusy.set(false); this.importError.set(errorText(e, 'Şablon indirilemedi.')); }
    });
  }

  /** 07.12.2026: the Excel file (or a pasted table); the result and any error stay in the dialog. */
  runImport(): void {
    const file = this.importFile();
    this.busy.set(true); this.importError.set(null);
    const call = file ? this.api.importUnitsFile(file) : this.api.importUnitsCsv(this.csv);
    call.subscribe({
      next: r => { this.busy.set(false); this.importResult.set(r); this.csv = ''; this.load(); this.session.loadPlan(); },
      error: e => {
        this.busy.set(false);
        const body = (e as { error?: { errors?: string[] } })?.error;
        const extra = Array.isArray(body?.errors) && body!.errors!.length > 1 ? ` (${body!.errors!.slice(1, 4).join(' ')})` : '';
        this.importError.set(errorText(e, 'Dosya aktarılamadı.') + extra);
      }
    });
  }
}
