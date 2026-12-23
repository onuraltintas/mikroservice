import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { Pager } from '../../core/pager';
import {
  ASSIGNMENT_LABEL, Charge, ChargeBatch, ChargeBatchStatus, ChargePreview, ChargeRequest, ChargeStatus, ChargeType, CHARGE_STATUS_LABEL,
  DISTRIBUTION_LABEL, RecurringPlan, Structure, AmountFileResult
} from '../../core/models';
import { daysUntil, money, parseMoney, period, thisPeriod, todayIso } from '../../core/format';

/** 21.12.2026: what the advances covered when a batch was published. */
export function creditNote(b: { creditAppliedMinorUnits?: number; creditAppliedUnitCount?: number }): string {
  return b.creditAppliedMinorUnits ? ` ${b.creditAppliedUnitCount ?? 0} dairede toplam ${money(b.creditAppliedMinorUnits)} avans düşüldü.` : '';
}
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { ConfirmService } from '../../ui/confirm.service';
import { EmptyStateComponent } from '../../ui/empty-state.component';
import { ModalComponent } from '../../ui/modal.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { MoneyPipe, PeriodPipe, TrDatePipe } from '../../ui/pipes';

type Tab = 'borclar' | 'partiler' | 'planlar' | 'turler' | 'katsayilar';

@Component({
  selector: 'app-charges',
  imports: [FormsModule, LucideDynamicIcon, PageHeaderComponent, EmptyStateComponent, ModalComponent, MoneyPipe, TrDatePipe, PeriodPipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page">
      <app-page-header title="Borçlandırma" subtitle="Aidat ve diğer borçlar; kiracı varsa kiracıya, yoksa malike" icon="receipt-text" module="m-finance">
        @if (session.isManager()) {
          <button class="btn btn-secondary" (click)="newPlan()"><svg lucideIcon="repeat"></svg>Aidat planı</button>
          <button class="btn btn-primary" (click)="openWizard()"><svg lucideIcon="plus"></svg>Borçlandır</button>
        }
      </app-page-header>

      <div class="segmented self-start">
        @for (t of tabs; track t.id) { <button [class.active]="tab() === t.id" (click)="tab.set(t.id)">{{ t.label }}</button> }
      </div>

      <!-- Charges -->
      @if (tab() === 'borclar') {
        <div class="card card-pad row">
          <div class="field min-w-40"><label for="fs">Durum</label><select id="fs" class="select" [(ngModel)]="fStatus" (ngModelChange)="loadCharges()"><option [ngValue]="null">Açık olanlar</option><option [ngValue]="3">Ödenenler</option><option [ngValue]="4">İptaller</option><option [ngValue]="0">Tümü</option></select></div>
          <div class="field min-w-40"><label for="fp">Dönem</label><input id="fp" class="input" type="month" [(ngModel)]="fPeriod" (ngModelChange)="loadCharges()" /></div>
          <div class="field min-w-44"><label for="fu">Daire</label><select id="fu" class="select" [(ngModel)]="fUnit" (ngModelChange)="loadCharges()"><option [ngValue]="null">Tüm daireler</option>@for (u of units(); track u.id) { <option [ngValue]="u.id">{{ u.blockName }} / {{ u.unitNumber }}</option> }</select></div>
          <div class="field min-w-48 flex-1"><label for="fq">Ara</label><input id="fq" class="input" type="search" [ngModel]="textFilter()" (ngModelChange)="search($event)" placeholder="Daire, kişi ya da açıklama" /></div>
          <div class="text-right"><p class="text-sm muted">{{ chargeCount() }} borç · kalan</p><p class="font-display num text-xl font-extrabold">{{ chargeRemaining() | money }}</p></div>
        </div>
        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>Daire</th><th>Borçlu</th><th>Açıklama</th><th>Son ödeme</th><th class="right">Tutar</th><th class="right">Kalan</th><th>Durum</th><th></th></tr></thead>
            <tbody>
              @for (c of charges(); track c.id) {
                <tr>
                  <td class="font-semibold whitespace-nowrap">{{ c.blockName }} / {{ c.unitNumber }}</td>
                  <td>{{ c.debtorName }} @if (c.debtorRole) { <span class="chip ml-1">{{ c.debtorRole === 1 ? 'Malik' : 'Kiracı' }}</span> }</td>
                  <td><span class="row gap-2"><span class="size-2.5 rounded-full shrink-0" [style.background]="c.chargeTypeColor"></span>{{ c.description }}</span></td>
                  <td class="whitespace-nowrap" [style.color]="isLate(c) ? 'var(--c-danger)' : null">{{ c.dueDate | trDate }}</td>
                  <td class="right num">{{ c.amountMinorUnits | money }}</td>
                  <td class="right num font-bold">{{ c.remainingMinorUnits | money }}</td>
                  <td><span class="chip" [class]="statusChip(c)">{{ statusText(c) }}</span></td>
                  <td class="right">@if (session.isManager() && c.status !== 4 && c.paidMinorUnits === 0) { <button class="btn btn-ghost btn-sm" (click)="cancelCharge(c)" aria-label="Borcu iptal et"><svg lucideIcon="ban"></svg></button> }</td>
                </tr>
              } @empty { <tr><td colspan="8"><app-empty title="Borç yok" text="Seçtiğiniz ölçütlere uyan borç bulunmadı." icon="receipt-text" /></td></tr> }
            </tbody>
          </table>
        </div>
        @if (charges().length < chargeCount()) {
          <button type="button" class="btn btn-ghost w-full max-md:min-h-[44px]" (click)="moreCharges()" [disabled]="chargeLoading()">Daha fazla göster ({{ chargeCount() - charges().length }} kaldı)</button>
        }
      }

      <!-- Batches -->
      @if (tab() === 'partiler') {
        <div class="grid gap-3 stagger">
          @for (b of batches(); track b.id) {
            <div class="card card-pad row">
              <span class="icon-tile" [class]="b.status === 1 ? 'm-announce' : b.status === 3 ? 'm-ticket' : 'm-finance'"><svg [lucideIcon]="b.status === 1 ? 'pencil' : b.status === 3 ? 'ban' : 'circle-check'"></svg></span>
              <div class="flex-1 min-w-0">
                <p class="font-bold">{{ b.description }}</p>
                <p class="text-sm muted">{{ typeName(b.chargeTypeId) }} · {{ b.period | period }} · {{ b.lineCount }} daire · son ödeme {{ b.dueDate | trDate }} · {{ kindText(b.kind) }}</p>
              </div>
              <span class="num font-bold">{{ b.totalMinorUnits | money }}</span>
              <span class="chip" [class.chip-warning]="b.status === 1" [class.chip-success]="b.status === 2" [class.chip-danger]="b.status === 3">{{ b.status === 1 ? 'Taslak' : b.status === 2 ? 'Yayında' : 'İptal' }}</span>
              @if (session.isManager() && b.status === 1) {
                <button class="btn btn-sm btn-primary" (click)="publish(b)"><svg lucideIcon="send"></svg>Yayınla</button>
                <button class="btn btn-sm btn-ghost" (click)="cancelBatch(b)" aria-label="Taslağı iptal et"><svg lucideIcon="trash"></svg></button>
              }
              @if (session.isManager() && b.status === 2) { <button class="btn btn-sm btn-ghost" (click)="cancelBatch(b)">İptal et</button> }
            </div>
          } @empty { <div class="card"><app-empty title="Henüz borçlandırma yok" text="Borçlandır düğmesiyle ilk aidatı yazın ya da aidat planı kurun." icon="receipt-text" /></div> }
          @if (batchPager.more()) { <button type="button" class="btn btn-ghost w-full max-md:min-h-[44px]" (click)="batchPager.next()" [disabled]="batchPager.loading()">Daha fazla göster</button> }
        </div>
      }

      <!-- Recurring plans -->
      @if (tab() === 'planlar') {
        <div class="alert"><svg lucideIcon="info"></svg><span>Planlar her gün kontrol edilir; zamanı gelen dönemin borçları kendiliğinden oluşur (aynı dönem iki kez yazılmaz). Otomatik yayın kapalıysa taslak olarak bekler.</span></div>
        <div class="grid gap-3 md:grid-cols-2 stagger">
          @for (p of plans(); track p.id) {
            <div class="card card-pad stack card-accent m-finance">
              <div class="row"><h3 class="flex-1">{{ p.name }}</h3><span class="chip" [class.chip-success]="p.isActive">{{ p.isActive ? 'Etkin' : 'Durduruldu' }}</span></div>
              <p class="font-display num text-2xl font-extrabold">{{ p.amountMinorUnits | money }} <span class="text-sm muted font-semibold">{{ methodShort(p.method) }}</span></p>
              <p class="text-sm text-2">{{ typeName(p.chargeTypeId) }} · {{ p.frequencyMonths === 1 ? 'her ay' : p.frequencyMonths + ' ayda bir' }} ayın {{ p.createDayOfMonth }}'inde yazılır, son ödeme ayın {{ p.dueDayOfMonth }}'i</p>
              <p class="text-sm muted">Sıradaki: {{ nextText(p) }} · {{ p.autoPublish ? 'otomatik yayın' : 'taslak bırakır' }}</p>
              @if (session.isManager()) { <div class="row"><button class="btn btn-sm btn-secondary" (click)="editPlan(p)"><svg lucideIcon="pencil"></svg>Düzenle</button></div> }
            </div>
          } @empty { <div class="card md:col-span-2"><app-empty title="Aidat planı yok" text="Aylık aidatı bir kez tanımlayın; her ay kendiliğinden borçlandırılsın." icon="repeat">
            @if (session.isManager()) { <button class="btn btn-primary" (click)="newPlan()"><svg lucideIcon="plus"></svg>Plan oluştur</button> } </app-empty></div> }
        </div>
        @if (session.isManager() && plans().length > 0) { <button class="btn btn-secondary self-start" (click)="runPlans()"><svg lucideIcon="refresh-cw"></svg>Planları şimdi çalıştır</button> }
      }

      <!-- Charge types -->
      @if (tab() === 'turler') {
        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>Borç türü</th><th>Kim öder</th><th>Gecikme</th><th>Kartla</th><th>Durum</th><th></th></tr></thead>
            <tbody>
              @for (t of types(); track t.id) {
                <tr>
                  <td><span class="row gap-2"><span class="size-3 rounded-full" [style.background]="t.color"></span><span class="font-semibold">{{ t.name }}</span><span class="chip">{{ t.code }}</span></span></td>
                  <td>{{ assignmentText(t) }}</td>
                  <td>{{ t.lateFeeApplies ? 'İşler' : 'İşlemez' }}</td>
                  <td>{{ t.cardPayable ? 'Evet' : 'Hayır' }}</td>
                  <td><span class="chip" [class.chip-success]="t.isActive">{{ t.isActive ? 'Etkin' : 'Kapalı' }}</span></td>
                  <td class="right whitespace-nowrap">@if (session.isManager() && t.code !== 'GECIKME') {
                    <button class="btn btn-ghost btn-sm" (click)="editType(t)" [attr.aria-label]="t.name + ' türünü düzenle'"><svg lucideIcon="pencil"></svg></button>
                    @if (!t.isSystem && t.code !== 'AIDAT' && t.code !== 'ISINMA') { <button class="btn btn-ghost btn-sm" (click)="deleteType(t)" [attr.aria-label]="t.name + ' türünü sil'" title="Sil (yalnız hiç kullanılmamışsa)"><svg lucideIcon="trash"></svg></button> }
                  }</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        @if (session.isManager()) { <button class="btn btn-secondary self-start" (click)="editType(null)"><svg lucideIcon="plus"></svg>Yeni borç türü</button> }
      }

      <!-- Coefficients -->
      @if (tab() === 'katsayilar') {
        <div class="alert"><svg lucideIcon="info"></svg><span>"Daire katsayısına göre" dağıtımda kullanılır (ör. dubleks 1,5; dükkân 2). Boş bırakılan daire 1 sayılır; 0 o daireyi dağıtımdan çıkarır.</span></div>
        <div class="table-wrap">
          <table class="table">
            <thead><tr><th>Daire</th><th>m²</th><th>Arsa payı</th><th class="right">Katsayı</th></tr></thead>
            <tbody>
              @for (u of units(); track u.id) {
                <tr><td class="font-semibold">{{ u.blockName }} / {{ u.unitNumber }}</td><td class="num">{{ u.areaSquareMeters }}</td><td class="num">{{ u.landShareRatio }}</td>
                  <td class="right"><input class="input num w-28 text-right ml-auto" type="number" step="0.1" min="0" [ngModel]="coef()[u.id] ?? 1" (ngModelChange)="setCoef(u.id, $event)" [disabled]="!session.isManager()" [attr.aria-label]="u.unitNumber + ' katsayısı'" /></td></tr>
              }
            </tbody>
          </table>
        </div>
        @if (session.isManager()) { <button class="btn btn-primary self-start" (click)="saveCoefficients()" [disabled]="busy()"><svg lucideIcon="check"></svg>Katsayıları kaydet</button> }
      }
    </div>

    <!-- Charge wizard -->
    <app-modal [open]="wizard()" title="Borçlandır" subtitle="Önce önizleyin; yayınladığınızda borçlular bildirim alır." (closed)="wizard.set(false)">
      <div class="stack">
        <!-- 14.12.2026: every unit its own amount, from an Excel list (the heat cost company's, say). -->
        <div class="segmented self-start"><button [class.active]="!fileMode()" (click)="setFileMode(false)">Tutar ve dağıtım</button>
          <button [class.active]="fileMode()" (click)="setFileMode(true)"><svg lucideIcon="file-spreadsheet"></svg>Excel'den, daire başına tutar</button></div>
        @if (fileMode()) {
          <div class="stack gap-2 p-3 rounded-[var(--r-md)]" style="border:1px solid var(--c-border)">
            <p class="text-sm muted">Sayaç firmasının askı listesini ya da "Daire" ve "Tutar" sütunu olan herhangi bir Excel'i yükleyin. Daireler kendiliğinden eşleşir;
              tüketim ve %70/%30 payları borç açıklamasına eklenir, sakin kendi tutarının nasıl çıktığını görür.</p>
            <div class="row"><input type="file" class="input flex-1" accept=".xlsx,.csv" (change)="pickAmountFile($any($event.target))" aria-label="Tutar listesi" />
              <button class="btn btn-secondary" (click)="readAmountFile()" [disabled]="busy() || !amountFileInput"><svg lucideIcon="upload"></svg>Oku</button></div>
            @if (amountFile(); as f) {
              <div class="row text-sm"><strong class="flex-1">{{ f.title || 'Tutar listesi' }}</strong>
                <span class="chip">{{ matchedRows() }} / {{ f.rows.length }} daire eşleşti</span><span class="num font-bold">{{ fileTotal() | money }}</span></div>
              @if (f.fileTotalMinorUnits && f.fileTotalMinorUnits !== f.totalMinorUnits) { <p class="hint" style="color:var(--c-danger)">Dosyadaki toplam {{ f.fileTotalMinorUnits | money }}</p> }
              <div class="max-h-64 overflow-y-auto list">
                @for (r of f.rows; track r.line) {
                  <div class="list-item py-2 text-sm">
                    <span class="w-28 shrink-0 truncate" [title]="r.label">{{ r.label }}</span>
                    <select class="select flex-1 min-w-0" [ngModel]="r.unitId ?? ''" (ngModelChange)="mapRow(r.line, $event)" [attr.aria-label]="r.label + ' dairesi'">
                      <option value="">— atla —</option>
                      @for (u of units(); track u.id) { <option [value]="u.id">{{ u.blockName }} / {{ u.unitNumber }}</option> }
                    </select>
                    <span class="num font-bold w-24 text-right">{{ r.amountMinorUnits | money }}</span></div>
                }
              </div>
              @if (f.warnings.length) {
                <div class="alert alert-warning"><svg lucideIcon="triangle-exclamation-point"></svg><div class="text-sm">@for (w of f.warnings; track w) { <p>{{ w }}</p> }</div></div>
              }
            }
          </div>
        }
        <div class="grid sm:grid-cols-2 gap-3">
          <div class="field"><label for="wt">Borç türü</label><select id="wt" class="select" [(ngModel)]="req.chargeTypeId" (ngModelChange)="preview.set(null)">@for (t of activeTypes(); track t.id) { <option [value]="t.id">{{ t.name }}</option> }</select></div>
          @if (!fileMode()) {
          <div class="field"><label for="wm">Dağıtım</label><select id="wm" class="select" [(ngModel)]="req.method" (ngModelChange)="preview.set(null)">@for (m of methods; track m.id) { <option [ngValue]="m.id">{{ m.label }}</option> }</select></div>
          <div class="field"><label for="wa">{{ req.method === 1 ? 'Daire başı tutar (₺)' : 'Toplam tutar (₺)' }}</label><input id="wa" class="input num" inputmode="decimal" [(ngModel)]="amount" (ngModelChange)="preview.set(null)" placeholder="0,00" /></div>
          }
          <div class="field"><label for="wp">Dönem</label><input id="wp" class="input" type="month" [(ngModel)]="req.period" (ngModelChange)="preview.set(null)" /></div>
          <div class="field"><label for="wd">Son ödeme tarihi</label><input id="wd" class="input" type="date" [(ngModel)]="req.dueDate" (ngModelChange)="preview.set(null)" /></div>
          <div class="field"><label for="wx">Açıklama</label><input id="wx" class="input" [(ngModel)]="req.description" (ngModelChange)="preview.set(null)" [placeholder]="defaultDescription()" maxlength="200" /></div>
        </div>
        @if (!fileMode()) {
        <div class="field"><span class="label">Kimlere</span>
          <div class="segmented self-start"><button [class.active]="scope === 'all'" (click)="scope = 'all'; preview.set(null)">Tüm daireler</button>
            <button [class.active]="scope === 'blocks'" (click)="scope = 'blocks'; preview.set(null)">Bloklar</button><button [class.active]="scope === 'units'" (click)="scope = 'units'; preview.set(null)">Daireler</button></div></div>
        @if (scope === 'blocks') {
          <div class="row">@for (b of structure()?.blocks ?? []; track b.id) { <label class="check chip"><input type="checkbox" [checked]="pickBlocks.has(b.id)" (change)="flip(pickBlocks, b.id)" />{{ b.name }}</label> }</div>
        }
        @if (scope === 'units') {
          <div class="max-h-48 overflow-y-auto grid grid-cols-3 sm:grid-cols-5 gap-1.5 p-2 rounded-[var(--r-md)]" style="background:var(--c-surface-2)">
            @for (u of units(); track u.id) { <label class="check text-sm"><input type="checkbox" [checked]="pickUnits.has(u.id)" (change)="flip(pickUnits, u.id)" />{{ u.unitNumber }}</label> }
          </div>
        }
        <label class="check"><input type="checkbox" [(ngModel)]="includeVacant" (ngModelChange)="preview.set(null)" />Boş daireler de borçlansın (malike yazılır)</label>
        }

        @if (preview(); as p) {
          <div class="card overflow-hidden" style="box-shadow:none">
            <div class="row px-4 py-3" style="background:var(--c-surface-2)"><strong class="flex-1">{{ p.lines.length }} daire</strong><span class="font-display num text-lg font-extrabold">{{ p.totalMinorUnits | money }}</span></div>
            <div class="max-h-64 overflow-y-auto list">
              @for (l of p.lines; track l.unitId) {
                <div class="list-item py-2 text-sm"><span class="font-semibold w-32 shrink-0 truncate">{{ l.blockName }} / {{ l.unitNumber }}</span><span class="flex-1 truncate">{{ l.debtorName }}</span>
                  @if (l.debtorRole) { <span class="chip">{{ l.debtorRole === 1 ? 'Malik' : 'Kiracı' }}</span> }<span class="num font-bold w-28 text-right">{{ l.amountMinorUnits | money }}</span></div>
                @if (l.note) { <p class="text-xs muted px-4 -mt-1 pb-2">{{ l.note }}</p> }
              }
            </div>
          </div>
          @if (p.warnings.length > 0) {
            <div class="alert alert-warning"><svg lucideIcon="triangle-exclamation-point"></svg>
              <div class="text-sm">@for (w of p.warnings.slice(0, 3); track w) { <p>{{ w }}</p> }
                @if (p.warnings.length > 3) { <p class="font-semibold mt-1">ve {{ p.warnings.length - 3 }} uyarı daha</p> }</div></div>
          }
        }
        <div class="row justify-end">
          <button class="btn btn-secondary" (click)="wizard.set(false)">Vazgeç</button>
          @if (!preview()) { <button class="btn btn-primary" (click)="doPreview()" [disabled]="busy()"><svg lucideIcon="eye"></svg>Önizle</button> }
          @else {
            <button class="btn btn-secondary" (click)="create(false)" [disabled]="busy()">Taslak kaydet</button>
            <button class="btn btn-primary" (click)="create(true)" [disabled]="busy() || preview()!.lines.length === 0"><svg lucideIcon="send"></svg>Yayınla</button>
          }
        </div>
      </div>
    </app-modal>

    <!-- Plan editor -->
    <app-modal [open]="!!plan()" [title]="plan()?.id ? 'Aidat planını düzenle' : 'Yeni aidat planı'" (closed)="plan.set(null)">
      @if (plan(); as p) {
        <div class="stack">
          <div class="grid sm:grid-cols-2 gap-3">
            <div class="field sm:col-span-2"><label for="pn">Plan adı</label><input id="pn" class="input" [(ngModel)]="p.name" placeholder="Aylık aidat" /></div>
            <div class="field"><label for="pt">Borç türü</label><select id="pt" class="select" [(ngModel)]="p.chargeTypeId">@for (t of activeTypes(); track t.id) { <option [value]="t.id">{{ t.name }}</option> }</select></div>
            <div class="field"><label for="pm">Dağıtım</label><select id="pm" class="select" [(ngModel)]="p.method">@for (m of methods; track m.id) { <option [ngValue]="m.id">{{ m.label }}</option> }</select></div>
            <div class="field"><label for="pa">{{ p.method === 1 ? 'Daire başı tutar (₺)' : 'Toplam tutar (₺)' }}</label><input id="pa" class="input num" inputmode="decimal" [(ngModel)]="planAmount" /></div>
            <div class="field"><label for="pf">Sıklık</label><select id="pf" class="select" [(ngModel)]="p.frequencyMonths"><option [ngValue]="1">Her ay</option><option [ngValue]="2">İki ayda bir</option><option [ngValue]="3">Üç ayda bir</option><option [ngValue]="6">Altı ayda bir</option><option [ngValue]="12">Yılda bir</option></select></div>
            <div class="field"><label for="pc">Borç yazılacak gün</label><input id="pc" class="input" type="number" min="1" max="28" [(ngModel)]="p.createDayOfMonth" /></div>
            <div class="field"><label for="pd">Son ödeme günü</label><input id="pd" class="input" type="number" min="1" max="28" [(ngModel)]="p.dueDayOfMonth" /></div>
            <div class="field"><label for="ps">Başlangıç dönemi</label><input id="ps" class="input" type="month" [(ngModel)]="p.startPeriod" /></div>
            <div class="field"><label for="pe">Bitiş dönemi <span class="muted font-normal">(boş = süresiz)</span></label><input id="pe" class="input" type="month" [(ngModel)]="p.endPeriod" /></div>
          </div>
          <label class="check"><input type="checkbox" [(ngModel)]="p.includeVacantUnits" />Boş daireler de borçlansın</label>
          <label class="switch"><input type="checkbox" [(ngModel)]="p.autoPublish" /><span>Otomatik yayınla (kapalıysa taslak olarak bekler)</span></label>
          <label class="switch"><input type="checkbox" [(ngModel)]="p.isActive" /><span>Plan etkin</span></label>
          <div class="row justify-end"><button class="btn btn-secondary" (click)="plan.set(null)">Vazgeç</button><button class="btn btn-primary" (click)="savePlan()" [disabled]="busy()">Kaydet</button></div>
        </div>
      }
    </app-modal>

    <!-- Type editor -->
    <app-modal [open]="!!type()" [title]="type()?.id ? 'Borç türünü düzenle' : 'Yeni borç türü'" (closed)="type.set(null)">
      @if (type(); as t) {
        <div class="stack">
          <div class="grid sm:grid-cols-[1fr_auto] gap-3">
            <div class="field"><label for="tn">Ad</label><input id="tn" class="input" [(ngModel)]="t.name" placeholder="Ör. Asansör yenileme" /></div>
            <div class="field"><label for="tc">Renk</label><input id="tc" class="input w-20 p-1" type="color" [(ngModel)]="t.color" /></div>
          </div>
          <div class="field"><span class="label">Kim öder?</span>
            <div class="segmented self-start">@for (a of [1,2,3]; track a) { <button [class.active]="t.assignment === a" (click)="t.assignment = a">{{ assignmentLabel(a) }}</button> }</div>
            <span class="hint">Aidat ve yakıt gibi kullanım giderleri kiracıya, demirbaş ve yapısal giderler malike yazılır (KMK m.22).</span></div>
          @if (t.assignment === 3) { <div class="field"><label for="ts">Kiracı payı (%)</label><input id="ts" class="input w-32" type="number" min="0" max="100" [(ngModel)]="t.tenantSharePercent" /></div> }
          <label class="switch"><input type="checkbox" [(ngModel)]="t.lateFeeApplies" /><span>Gecikme tazminatı işlesin</span></label>
          <label class="switch"><input type="checkbox" [(ngModel)]="t.cardPayable" /><span>Kartla ödenebilsin</span></label>
          <label class="switch"><input type="checkbox" [(ngModel)]="t.isActive" /><span>Etkin</span></label>
          <div class="row justify-end"><button class="btn btn-secondary" (click)="type.set(null)">Vazgeç</button><button class="btn btn-primary" (click)="saveType()" [disabled]="busy() || !t.name.trim()">Kaydet</button></div>
        </div>
      }
    </app-modal>
  `
})
export class ChargesPage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  readonly sekme = input<string>();
  readonly yeni = input<string>();
  readonly tabs: { id: Tab; label: string }[] = [
    { id: 'borclar', label: 'Borçlar' }, { id: 'partiler', label: 'Borçlandırmalar' }, { id: 'planlar', label: 'Aidat planları' },
    { id: 'turler', label: 'Borç türleri' }, { id: 'katsayilar', label: 'Katsayılar' }
  ];
  readonly methods = [1, 2, 3, 4, 5].map(id => ({ id, label: DISTRIBUTION_LABEL[id] }));
  readonly tab = signal<Tab>('borclar');
  readonly charges = signal<Charge[]>([]);
  /** 18.12.2026: batches page by page (the list stopped at 200). */
  readonly batchPager = new Pager<ChargeBatch>((skip, take) => this.api.batches(skip, take), 30);
  readonly batches = this.batchPager.items;
  readonly chargeCount = signal(0);
  readonly chargeRemaining = signal(0);
  readonly chargeLoading = signal(false);
  private chargeRun = 0;
  private searchTimer: ReturnType<typeof setTimeout> | undefined;
  readonly plans = signal<RecurringPlan[]>([]);
  readonly types = signal<ChargeType[]>([]);
  readonly structure = signal<Structure | null>(null);
  readonly coef = signal<Record<string, number | undefined>>({});
  readonly busy = signal(false);
  readonly wizard = signal(false);
  readonly preview = signal<ChargePreview | null>(null);
  readonly fileMode = signal(false);
  readonly amountFile = signal<AmountFileResult | null>(null);
  amountFileInput: File | null = null;
  readonly matchedRows = computed(() => this.amountFile()?.rows.filter(r => r.unitId).length ?? 0);
  readonly fileTotal = computed(() => this.amountFile()?.rows.filter(r => r.unitId).reduce((t, r) => t + r.amountMinorUnits, 0) ?? 0);
  readonly plan = signal<(Omit<RecurringPlan, 'id' | 'nextPeriods' | 'lastGeneratedPeriod'> & { id: string | null }) | null>(null);
  readonly type = signal<(Omit<ChargeType, 'id' | 'code' | 'isSystem'> & { id: string | null }) | null>(null);

  fStatus: number | null = null; fPeriod = ''; fUnit: string | null = null;
  amount = ''; planAmount = ''; scope: 'all' | 'blocks' | 'units' = 'all'; includeVacant = true;
  pickBlocks = new Set<string>(); pickUnits = new Set<string>();
  req: ChargeRequest = this.blankRequest();

  readonly units = computed(() => (this.structure()?.blocks ?? []).flatMap(b => b.units));
  readonly activeTypes = computed(() => this.types().filter(t => t.isActive && t.code !== 'GECIKME'));
  readonly textFilter = signal('');
  private handledNew = false;

  constructor() {
    effect(() => { const s = this.sekme() as Tab; if (s && this.tabs.some(t => t.id === s)) this.tab.set(s); });
    effect(() => {
      if (!this.session.propertyId()) return;
      this.loadAll();
    });
    effect(() => {
      if (!this.yeni() || this.handledNew || this.types().length === 0 || !this.session.isManager()) return;
      this.handledNew = true;
      if (this.sekme() === 'planlar') this.newPlan(); else this.openWizard();
    });
  }

  loadAll(): void {
    this.api.chargeTypes().subscribe(t => this.types.set(t));
    this.api.structure().subscribe(s => this.structure.set(s));
    this.batchPager.reload();
    this.api.plans().subscribe(p => this.plans.set(p));
    this.api.coefficients().subscribe(c => this.coef.set(Object.fromEntries(c.filter(x => !x.chargeTypeId).map(x => [x.unitId, x.coefficient]))));
    this.loadCharges();
  }

  /** 18.12.2026: filtered, searched, counted and totalled on the server over every debt; the list loads 100 at a time. */
  loadCharges(): void { this.readCharges(0); }
  moreCharges(): void { if (!this.chargeLoading()) this.readCharges(this.charges().length); }
  search(text: string): void {
    this.textFilter.set(text);
    clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => this.loadCharges(), 300);
  }
  private readCharges(skip: number): void {
    const run = ++this.chargeRun;
    const status = this.fStatus && this.fStatus > 0 ? this.fStatus : undefined;
    this.chargeLoading.set(true);
    this.api.chargePage({ status, period: this.fPeriod || undefined, open: this.fStatus === null || undefined, unitId: this.fUnit ?? undefined,
      q: this.textFilter().trim() || undefined, skip, take: 100 }).subscribe({
      next: page => {
        if (run !== this.chargeRun) return;
        this.charges.set(skip ? [...this.charges(), ...page.items] : page.items);
        this.chargeCount.set(page.totalCount); this.chargeRemaining.set(page.remainingMinorUnits);
        this.chargeLoading.set(false);
      },
      error: e => { if (run === this.chargeRun) { this.chargeLoading.set(false); this.toast.error(errorText(e)); } }
    });
  }


  // ---- helpers ----
  isLate(c: Charge): boolean { return (c.status === 1 || c.status === 2) && daysUntil(c.dueDate) < 0; }
  statusText(c: Charge): string { return this.isLate(c) ? 'Gecikmiş' : CHARGE_STATUS_LABEL[c.status]; }
  statusChip(c: Charge): string { return this.isLate(c) ? 'chip-danger' : c.status === 3 ? 'chip-success' : c.status === 2 ? 'chip-info' : c.status === 4 ? '' : 'chip-warning'; }
  typeName(id: string): string { return this.types().find(t => t.id === id)?.name ?? ''; }
  kindText(k: number): string { return ['', 'Tek', 'Toplu', 'Plan', 'Gecikme'][k] ?? ''; }
  methodShort(m: number): string { return m === 1 ? 'daire başı' : 'toplam, ' + DISTRIBUTION_LABEL[m].toLocaleLowerCase('tr'); }
  assignmentLabel(a: number): string { return ASSIGNMENT_LABEL[a]; }
  assignmentText(t: ChargeType): string { return t.assignment === 3 ? `Kiracı %${t.tenantSharePercent}, malik %${100 - t.tenantSharePercent}` : ASSIGNMENT_LABEL[t.assignment]; }
  nextText(p: RecurringPlan): string { return p.nextPeriods.length ? p.nextPeriods.slice(0, 2).map(x => period(x)).join(', ') : 'yok'; }
  flip(set: Set<string>, id: string): void { set.has(id) ? set.delete(id) : set.add(id); this.preview.set(null); }
  setCoef(unitId: string, v: number): void { this.coef.update(c => ({ ...c, [unitId]: +v })); }
  defaultDescription(): string { return `${period(this.req.period)} ${this.typeName(this.req.chargeTypeId)}`.trim(); }

  private blankRequest(): ChargeRequest {
    const p = thisPeriod();
    // 15.12.2026: the due date is never in the past (a debt written today would be late at once): the 10th, or two weeks from today.
    const tenth = `${p}-10`;
    const later = new Date(Date.now() + 14 * 864e5);
    const soon = `${later.getFullYear()}-${String(later.getMonth() + 1).padStart(2, '0')}-${String(later.getDate()).padStart(2, '0')}`;
    return { chargeTypeId: '', method: 1, amountMinorUnits: 0, period: p, dueDate: tenth < todayIso() ? soon : tenth, description: '', scope: null, customAmounts: null, publish: false };
  }

  // ---- wizard ----
  openWizard(): void {
    this.req = { ...this.blankRequest(), chargeTypeId: this.activeTypes().find(t => t.code === 'AIDAT')?.id ?? this.activeTypes()[0]?.id ?? '' };
    // The amount of the active plan for this charge type, if there is one (the monthly aidat, say).
    const plan = this.plans().find(x => x.isActive && x.chargeTypeId === this.req.chargeTypeId);
    this.amount = plan ? money(plan.amountMinorUnits, false) : ''; this.scope = 'all'; this.pickBlocks.clear(); this.pickUnits.clear(); this.includeVacant = true; this.preview.set(null);
    this.fileMode.set(false); this.amountFile.set(null); this.amountFileInput = null;
    this.wizard.set(true);
  }

  setFileMode(on: boolean): void { this.fileMode.set(on); this.preview.set(null); }
  pickAmountFile(input: HTMLInputElement): void { this.amountFileInput = input.files?.[0] ?? null; this.amountFile.set(null); this.preview.set(null); }

  /** Reads the list; the period, the due date and (for a heat cost list) the heating type come from the file when it says them. */
  readAmountFile(): void {
    if (!this.amountFileInput) return;
    this.busy.set(true);
    this.api.amountFile(this.amountFileInput).subscribe({
      next: f => {
        this.busy.set(false); this.amountFile.set(f); this.preview.set(null);
        if (f.period) this.req.period = f.period;
        if (f.dueDate) this.req.dueDate = f.dueDate;
        const heating = this.activeTypes().find(t => t.code === 'ISINMA');
        if (heating && f.rows.some(r => (r.note ?? '').includes('kWh'))) this.req.chargeTypeId = heating.id;
      },
      error: e => { this.busy.set(false); this.toast.error(errorText(e, 'Dosya okunamadı.')); }
    });
  }

  mapRow(line: number, unitId: string): void {
    this.amountFile.update(f => f && { ...f, rows: f.rows.map(r => r.line === line ? { ...r, unitId: unitId || null } : r) });
    this.preview.set(null);
  }

  private build(publish: boolean): ChargeRequest | null {
    if (this.fileMode()) {
      const rows = this.amountFile()?.rows.filter(r => r.unitId) ?? [];
      if (rows.length === 0) { this.toast.error('Önce dosyayı okuyun; en az bir daire eşleşmeli.'); return null; }
      if (new Set(rows.map(r => r.unitId)).size !== rows.length) { this.toast.error('Aynı daire iki satıra seçilmiş.'); return null; }
      if (!this.req.chargeTypeId) { this.toast.error('Borç türünü seçin.'); return null; }
      return { ...this.req, method: 1, amountMinorUnits: 0, description: this.req.description.trim() || this.defaultDescription(), publish,
        scope: { includeVacant: true }, customAmounts: rows.map(r => ({ unitId: r.unitId!, amountMinorUnits: r.amountMinorUnits, note: r.note ?? null })) };
    }
    const amount = parseMoney(this.amount);
    if (!amount) { this.toast.error('Tutarı yazın.'); return null; }
    if (!this.req.chargeTypeId) { this.toast.error('Borç türünü seçin.'); return null; }
    if (this.scope === 'blocks' && this.pickBlocks.size === 0) { this.toast.error('En az bir blok seçin.'); return null; }
    if (this.scope === 'units' && this.pickUnits.size === 0) { this.toast.error('En az bir daire seçin.'); return null; }
    return { ...this.req, amountMinorUnits: amount, description: this.req.description.trim() || this.defaultDescription(), publish,
      scope: { includeVacant: this.includeVacant, blockIds: this.scope === 'blocks' ? [...this.pickBlocks] : null, unitIds: this.scope === 'units' ? [...this.pickUnits] : null } };
  }

  doPreview(): void {
    const r = this.build(false); if (!r) return;
    this.busy.set(true);
    this.api.previewCharges(r).subscribe({ next: p => { this.busy.set(false); this.preview.set(p); }, error: e => { this.busy.set(false); this.toast.error(errorText(e)); } });
  }

  create(publish: boolean): void {
    const r = this.build(publish); if (!r) return;
    this.busy.set(true);
    this.api.createCharges(r).subscribe({
      next: b => { this.busy.set(false); this.wizard.set(false); this.toast.success(publish ? `${b.lineCount} daire borçlandırıldı; borçlulara bildirim gidiyor.${creditNote(b)}` : 'Taslak kaydedildi.'); this.tab.set(publish ? 'borclar' : 'partiler'); this.loadAll(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  // ---- batches & charges ----
  async publish(b: ChargeBatch): Promise<void> {
    const ok = await this.confirm.ask({ title: 'Borçlandırma yayınlansın mı?', text: `${b.lineCount} daireye toplam ${money(b.totalMinorUnits)} borç yazılacak ve bildirim gidecek.`, confirmText: 'Yayınla' });
    if (!ok.ok) return;
    this.api.publishBatch(b.id).subscribe({ next: x => { this.toast.success(`Yayınlandı.${creditNote(x)}`); this.loadAll(); }, error: e => this.toast.error(errorText(e)) });
  }

  async cancelBatch(b: ChargeBatch): Promise<void> {
    const r = await this.confirm.ask({ title: b.status === ChargeBatchStatus.Draft ? 'Taslak silinsin mi?' : 'Borçlandırma iptal edilsin mi?',
      text: b.status === ChargeBatchStatus.Published ? 'Ödenmemiş borçlar iptal edilir; ödenmiş olanlar iptal edilemez. Defterde iptal kaydı oluşur.' : undefined,
      reasonLabel: 'Gerekçe', danger: true, confirmText: 'İptal et' });
    if (!r.ok) return;
    this.api.cancelBatch(b.id, r.reason).subscribe({ next: () => { this.toast.success('İptal edildi.'); this.loadAll(); }, error: e => this.toast.error(errorText(e)) });
  }

  async cancelCharge(c: Charge): Promise<void> {
    const r = await this.confirm.ask({ title: 'Borç iptal edilsin mi?', text: `${c.blockName} / ${c.unitNumber} · ${c.description} · ${money(c.amountMinorUnits)}`, reasonLabel: 'Gerekçe', danger: true, confirmText: 'İptal et' });
    if (!r.ok) return;
    this.api.cancelCharge(c.id, r.reason).subscribe({ next: () => { this.toast.success('Borç iptal edildi.'); this.loadCharges(); }, error: e => this.toast.error(errorText(e)) });
  }

  // ---- plans ----
  newPlan(): void {
    this.tab.set('planlar');
    this.planAmount = '';
    this.plan.set({ id: null, chargeTypeId: this.activeTypes().find(t => t.code === 'AIDAT')?.id ?? this.activeTypes()[0]?.id ?? '', name: 'Aylık aidat', method: 1, amountMinorUnits: 0,
      frequencyMonths: 1, createDayOfMonth: 1, dueDayOfMonth: 10, startPeriod: thisPeriod(1), endPeriod: null, includeVacantUnits: true, excludedUnitIds: [], autoPublish: true, isActive: true });
  }
  editPlan(p: RecurringPlan): void { this.planAmount = money(p.amountMinorUnits, false); this.plan.set({ ...p, endPeriod: p.endPeriod ?? null }); }

  savePlan(): void {
    const p = this.plan()!;
    const amount = parseMoney(this.planAmount);
    if (!amount || !p.name.trim() || !p.chargeTypeId) { this.toast.error('Ad, borç türü ve tutar zorunludur.'); return; }
    this.busy.set(true);
    const { id, ...body } = p;
    this.api.savePlan(id, { ...body, amountMinorUnits: amount, endPeriod: p.endPeriod || null, excludedUnitIds: p.excludedUnitIds ?? [] }).subscribe({
      next: () => { this.busy.set(false); this.plan.set(null); this.toast.success('Plan kaydedildi.'); this.api.plans().subscribe(x => this.plans.set(x)); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  runPlans(): void {
    this.api.runPlans().subscribe({ next: r => { this.toast.success(r.batchesCreated ? `${r.batchesCreated} dönem borçlandırıldı (${r.chargesCreated} borç).` : 'Zamanı gelen dönem yok.'); this.loadAll(); }, error: e => this.toast.error(errorText(e)) });
  }

  // ---- types ----
  /** 16.12.2026: a type never charged with is deleted; one in use is refused with a hint to close it instead. */
  async deleteType(t: ChargeType): Promise<void> {
    const r = await this.confirm.ask({ title: `"${t.name}" silinsin mi?`, text: 'Yalnız hiç borçlandırma ya da plan yapılmamış türler silinir. Kullanılmış bir türü yeni borçlandırmalarda görmemek için "Etkin" anahtarını kapatın.', danger: true, confirmText: 'Sil' });
    if (!r.ok) return;
    this.api.deleteChargeType(t.id).subscribe({ next: () => { this.toast.success(`"${t.name}" silindi.`); this.api.chargeTypes().subscribe(x => this.types.set(x)); }, error: e => this.toast.error(errorText(e)) });
  }

  editType(t: ChargeType | null): void {
    this.type.set(t ? { ...t } : { id: null, name: '', color: '#7C3AED', assignment: 1, tenantSharePercent: 50, lateFeeApplies: true, cardPayable: true, isActive: true, sortOrder: 50 });
  }
  saveType(): void {
    const { id, ...body } = this.type()!;
    this.busy.set(true);
    this.api.saveChargeType(id, body).subscribe({
      next: () => { this.busy.set(false); this.type.set(null); this.toast.success('Borç türü kaydedildi.'); this.api.chargeTypes().subscribe(t => this.types.set(t)); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  saveCoefficients(): void {
    this.busy.set(true);
    this.api.saveCoefficients({ chargeTypeId: null, units: this.units().map(u => ({ unitId: u.id, coefficient: this.coef()[u.id] ?? 1 })) }).subscribe({
      next: () => { this.busy.set(false); this.toast.success('Katsayılar kaydedildi.'); }, error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
}
