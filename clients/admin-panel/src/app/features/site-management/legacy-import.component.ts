import { CommonModule } from '@angular/common';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { ToasterService } from '../../core/services/toaster.service';
import { AdminPropertyItem } from './site-management-admin.service';

interface Target {
  accounts: { id: string; name: string; accountType: number }[];
  blocks: { name: string; units: string[] }[];
  notEmpty: string[];
}
interface UnitBalance { unit: string; charges: number; chargedMinorUnits: number; paidMinorUnits: number; openMinorUnits: number; creditMinorUnits: number; }
export interface LegacyReport {
  dryRun: boolean; unitsMatched: number; unitsCreated: number; occupanciesCreated: number; chargeTypesCreated: number;
  charges: number; chargedMinorUnits: number; exemptCharges: number; exemptMinorUnits: number; payments: number; paidMinorUnits: number;
  allocatedMinorUnits: number; creditMinorUnits: number; openMinorUnits: number; expenses: number; expenseMinorUnits: number;
  units: UnitBalance[]; warnings: string[];
}
interface PackageFile { units: { id: number; block: string; number: number; floor: number }[]; people: unknown[]; incomes: unknown[]; expenses: unknown[]; source?: string; exportedAtUtc?: string; }

/**
 * 14.12.2026: the old desktop program's history moved into an empty site once. The package (aktarim-paketi.json) is made on the
 * computer that holds the old database; here the admin maps its blocks, runs a dry run that writes nothing and compares its report
 * with mutabakat.xlsx, then imports the same thing.
 */
@Component({
  selector: 'app-site-legacy-import',
  imports: [CommonModule, FormsModule],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="ui-card p-5 space-y-4">
      <h2 class="ui-card-title">Eski programdan aktar</h2>
      <p class="text-sm muted">Eski site programının daire, sakin, borç, ödeme ve gider kayıtları boş bir siteye bir kez aktarılır.
        Önce "Deneme"yi çalıştırın: hiçbir şey yazmaz, raporu mutabakat dosyasıyla karşılaştırın. Bildirim, SMS ya da makbuz numarası üretilmez.</p>

      <div class="grid grid-cols-1 sm:grid-cols-2 gap-4">
        <label class="block space-y-1"><span class="text-xs font-bold muted">Site</span>
          <select class="w-full p-2 rounded-lg border" [ngModel]="propertyId()" (ngModelChange)="pickProperty($event)" name="lp">
            <option value="">Seçin</option>
            @for (p of properties(); track p.id) { <option [value]="p.id">{{ p.name }}</option> }
          </select></label>
        <label class="block space-y-1"><span class="text-xs font-bold muted">Aktarım dosyası (aktarim-paketi.json)</span>
          <input type="file" accept=".json,application/json" class="w-full p-2 rounded-lg border" (change)="pickFile($any($event.target))" /></label>
      </div>

      @if (pkg(); as p) {
        <p class="text-sm">{{ p.units.length }} daire, {{ p.people.length }} kişi, {{ p.incomes.length }} gelir, {{ p.expenses.length }} gider kaydı{{ p.exportedAtUtc ? ' · ' + (p.exportedAtUtc | date: 'dd.MM.yyyy HH:mm') : '' }}</p>
      }

      @if (target(); as t) {
        @if (t.notEmpty.length) {
          <p class="ui-status ui-status--warning">Bu site boş değil ({{ t.notEmpty.join(', ') }}); aktarım yapılamaz.</p>
        }
        <div class="grid grid-cols-1 sm:grid-cols-2 gap-4">
          <label class="block space-y-1"><span class="text-xs font-bold muted">Ödemeler ve giderler hangi hesaba</span>
            <select class="w-full p-2 rounded-lg border" [(ngModel)]="accountId" name="la">
              @for (a of t.accounts; track a.id) { <option [value]="a.id">{{ a.name }} ({{ a.accountType === 2 ? 'Banka' : 'Kasa' }})</option> }
            </select></label>
          <label class="block space-y-1"><span class="text-xs font-bold muted">Eski ödemelerin yöntemi</span>
            <select class="w-full p-2 rounded-lg border" [(ngModel)]="method" name="lm"><option [ngValue]="2">Havale</option><option [ngValue]="1">Elden (nakit)</option></select></label>
        </div>

        @if (pkg()) {
          <div class="space-y-2">
            <h3 class="font-bold text-sm">Bloklar</h3>
            @for (b of oldBlocks(); track b) {
              <label class="flex items-center gap-3 text-sm"><span class="w-32">Eski "{{ b }}" bloğu →</span>
                <select class="p-2 rounded-lg border" [ngModel]="blockMap()[b]" (ngModelChange)="setBlock(b, $event)" [name]="'lb' + b">
                  @for (s of t.blocks; track s.name) { <option [value]="s.name">{{ s.name }}</option> }
                </select></label>
            }
            @if (missing().length) {
              <h3 class="font-bold text-sm">Sitede olmayan daireler (aktarımda açılır)</h3>
              @for (m of missing(); track m.key) {
                <label class="flex items-center gap-3 text-sm"><span class="w-32">{{ m.key }} (kat {{ m.floor }})</span>
                  <select class="p-2 rounded-lg border" [ngModel]="newUnitTypes()[m.key] ?? 4" (ngModelChange)="setType(m.key, $event)" [name]="'lt' + m.key">
                    <option [ngValue]="1">Konut</option><option [ngValue]="2">Dükkân</option><option [ngValue]="3">Ofis</option><option [ngValue]="4">Ortak alan</option>
                  </select></label>
              }
            }
          </div>
        }

        <div class="ui-actions">
          <button type="button" class="secondary" (click)="run(true)" [disabled]="!ready() || busy()">{{ busy() ? 'Çalışıyor…' : 'Deneme (hiçbir şey yazmaz)' }}</button>
          <button type="button" class="primary" (click)="run(false)" [disabled]="!ready() || busy() || !dryOk()">Aktar</button>
        </div>
      }

      @if (error(); as e) {
        <div class="ui-status ui-status--danger block p-3 space-y-1" role="alert"><p>{{ e.message }}</p>
          @for (x of e.errors; track $index) { <p class="text-xs">{{ x }}</p> }</div>
      }

      @if (report(); as r) {
        <div class="space-y-3">
          <h3 class="font-bold">{{ r.dryRun ? 'Deneme raporu (yazılmadı)' : 'Aktarıldı' }}</h3>
          <div class="ui-table-wrap"><table><tbody>
            <tr><td>Daire</td><td>{{ r.unitsMatched }} eşleşti, {{ r.unitsCreated }} açıldı</td></tr>
            <tr><td>Sakin kaydı</td><td>{{ r.occupanciesCreated }}</td></tr>
            <tr><td>Borç (muaf hariç)</td><td>{{ r.charges - r.exemptCharges }} kayıt · {{ tl(r.chargedMinorUnits) }}</td></tr>
            <tr><td>Muaf (iptal edilmiş borç)</td><td>{{ r.exemptCharges }} kayıt · {{ tl(r.exemptMinorUnits) }}</td></tr>
            <tr><td>Ödeme</td><td>{{ r.payments }} kayıt · {{ tl(r.paidMinorUnits) }}</td></tr>
            <tr><td>Açık borç</td><td>{{ tl(r.openMinorUnits) }}</td></tr>
            <tr><td>Avans</td><td>{{ tl(r.creditMinorUnits) }}</td></tr>
            <tr><td>Gider</td><td>{{ r.expenses }} kayıt · {{ tl(r.expenseMinorUnits) }}</td></tr>
          </tbody></table></div>
          @for (w of r.warnings; track $index) { <p class="text-sm ui-status ui-status--warning">{{ w }}</p> }
          <details><summary class="cursor-pointer text-sm font-bold">Daire daire ({{ r.units.length }})</summary>
            <div class="ui-table-wrap"><table>
              <thead><tr><th>Daire</th><th>Borç</th><th>Ödenmiş</th><th>Açık</th><th>Avans</th></tr></thead>
              <tbody>@for (u of r.units; track u.unit) {
                <tr><td>{{ u.unit }}</td><td>{{ tl(u.chargedMinorUnits) }}</td><td>{{ tl(u.paidMinorUnits) }}</td><td>{{ tl(u.openMinorUnits) }}</td><td>{{ tl(u.creditMinorUnits) }}</td></tr>
              }</tbody></table></div></details>
        </div>
      }
    </div>
  `
})
export class SiteLegacyImportComponent {
  private readonly http = inject(HttpClient);
  private readonly toaster = inject(ToasterService);
  readonly properties = input<AdminPropertyItem[]>([]);
  readonly propertyId = signal('');
  readonly target = signal<Target | null>(null);
  readonly pkg = signal<PackageFile | null>(null);
  readonly blockMap = signal<Record<string, string>>({});
  readonly newUnitTypes = signal<Partial<Record<string, number>>>({});
  readonly report = signal<LegacyReport | null>(null);
  readonly error = signal<{ message: string; errors: string[] } | null>(null);
  readonly busy = signal(false);
  /** The dry run that the real run repeats; any change of input asks for a new one. */
  readonly dryOk = signal(false);
  accountId = '';
  method = 2;

  readonly oldBlocks = computed(() => [...new Set((this.pkg()?.units ?? []).map(u => u.block))].sort());
  readonly missing = computed(() => {
    const t = this.target(); const p = this.pkg(); const map = this.blockMap();
    if (!t || !p) return [];
    return p.units
      .filter(u => !(t.blocks.find(b => b.name === map[u.block])?.units ?? []).some(n => n.toLocaleLowerCase('tr') === `${u.block}-${u.number}`.toLocaleLowerCase('tr')))
      .map(u => ({ key: `${u.block}-${u.number}`, block: u.block, number: u.number, floor: u.floor }));
  });
  readonly ready = computed(() => !!this.propertyId() && !!this.pkg() && !!this.target() && !this.target()!.notEmpty.length);

  tl(minor: number): string { return (minor / 100).toLocaleString('tr-TR', { style: 'currency', currency: 'TRY' }); }

  async pickProperty(id: string): Promise<void> {
    this.propertyId.set(id); this.target.set(null); this.reset();
    if (!id) return;
    const t = await firstValueFrom(this.http.get<Target>(`/api/site-management/v1/admin/properties/${id}/legacy-import`));
    this.target.set(t);
    this.accountId = t.accounts.find(a => a.accountType === 2)?.id ?? t.accounts[0]?.id ?? '';
    this.guessBlocks();
  }

  pickFile(input: HTMLInputElement): void {
    const file = input.files?.[0];
    this.reset(); this.pkg.set(null);
    if (!file) return;
    const reader = new FileReader();
    reader.onload = () => {
      try {
        const p = JSON.parse(String(reader.result)) as PackageFile;
        if (!Array.isArray(p.units) || !Array.isArray(p.incomes)) throw new Error('shape');
        this.pkg.set(p); this.guessBlocks();
      } catch { this.error.set({ message: 'Dosya bir aktarım paketi değil (aktarim-paketi.json seçin).', errors: [] }); }
    };
    reader.readAsText(file, 'utf-8');
  }

  private guessBlocks(): void {
    const t = this.target(); if (!t) return;
    const map: Record<string, string> = {};
    for (const b of this.oldBlocks()) {
      const hit = t.blocks.find(x => x.name.toLocaleLowerCase('tr') === `${b} blok`.toLocaleLowerCase('tr'))
        ?? t.blocks.find(x => x.name.toLocaleLowerCase('tr') === b.toLocaleLowerCase('tr')) ?? t.blocks[0];
      if (hit) map[b] = hit.name;
    }
    this.blockMap.set(map);
  }

  setBlock(old: string, name: string): void { this.blockMap.update(m => ({ ...m, [old]: name })); this.reset(); }
  setType(key: string, type: number): void { this.newUnitTypes.update(m => ({ ...m, [key]: +type })); this.reset(); }
  private reset(): void { this.report.set(null); this.error.set(null); this.dryOk.set(false); }

  async run(dryRun: boolean): Promise<void> {
    if (!dryRun && !await this.toaster.confirm('Eski programın kayıtları bu siteye yazılacak. Bu işlem bir kez yapılır ve geri alınmaz. Devam edilsin mi?', { title: 'Aktarım' })) return;
    this.busy.set(true); this.error.set(null);
    const body = {
      package: this.pkg(),
      options: {
        financialAccountId: this.accountId, paymentMethod: +this.method, blockNames: this.blockMap(), dryRun,
        newUnits: this.missing().map(m => ({ block: m.block, number: m.number, unitType: this.newUnitTypes()[m.key] ?? 4 }))
      }
    };
    try {
      const r = await firstValueFrom(this.http.post<LegacyReport>(`/api/site-management/v1/admin/properties/${this.propertyId()}/legacy-import`, body));
      this.report.set(r); this.dryOk.set(dryRun);
      if (!dryRun) { this.toaster.success('Aktarım tamamlandı.'); await this.pickProperty(this.propertyId()); this.report.set(r); }
    } catch (e) {
      const err = (e as HttpErrorResponse).error as { message?: string; errors?: string[] } | null;
      this.error.set({ message: err?.message ?? 'Aktarım çalıştırılamadı.', errors: err?.errors ?? [] });
      this.dryOk.set(false);
    } finally { this.busy.set(false); }
  }
}
