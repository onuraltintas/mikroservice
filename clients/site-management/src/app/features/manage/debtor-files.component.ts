import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { Debtor } from '../../core/models';
import { money, saveBlob, todayIso } from '../../core/format';
import { errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { ModalComponent } from '../../ui/modal.component';
import { MoneyPipe } from '../../ui/pipes';

/**
 * 16.12.2026: debt files. One Excel per person with their open charges, total and advance; or everybody's files in one zip.
 * A flat with one debtor downloads at once; with more (an owner and a tenant) the person is chosen here.
 */
@Component({
  selector: 'app-debtor-files',
  imports: [FormsModule, LucideDynamicIcon, ModalComponent, MoneyPipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <app-modal [open]="open()" title="Borç dosyaları (Excel)" [subtitle]="unitId() ? 'Bu dairede birden fazla borçlu var' : 'Her kişi için ayrı dosya: açık borçları, toplamı ve varsa avansı'" (closed)="open.set(false)">
      @if (loading()) {
        <div class="skeleton h-32"></div>
      } @else if (items().length === 0) {
        <p class="muted">Açık borcu olan kişi yok.</p>
      } @else {
        <div class="stack">
          @if (!unitId()) {
            <button type="button" class="btn btn-primary w-full" (click)="all()" [disabled]="busy() !== null">
              <svg lucideIcon="file-down"></svg>{{ busy() === 'all' ? 'Hazırlanıyor…' : 'Tüm borçluları indir (' + items().length + ' dosya, ZIP)' }}
            </button>
            <div class="field"><label for="dfq">Kişi ara</label>
              <input id="dfq" class="input" type="search" [ngModel]="q()" (ngModelChange)="q.set($event)" placeholder="Ad ya da daire" /></div>
          }
          <div class="list rounded-[var(--r-md)] border border-[var(--c-border)]">
            @for (d of shown(); track d.key) {
              <div class="list-item py-2.5 gap-3">
                <div class="flex-1 min-w-0">
                  <p class="font-semibold truncate" [title]="d.name">{{ d.name }}</p>
                  <p class="text-xs muted">{{ d.units.join(', ') }} · {{ d.chargeCount }} borç@if (d.creditMinorUnits > 0) { · avans {{ d.creditMinorUnits | money }} }</p>
                </div>
                <span class="num font-bold whitespace-nowrap">{{ d.openMinorUnits | money }}</span>
                <button type="button" class="btn btn-secondary btn-sm shrink-0 max-md:min-h-[44px]" (click)="one(d)" [disabled]="busy() !== null" [attr.aria-label]="d.name + ' borç dosyasını indir'">
                  <svg lucideIcon="file-spreadsheet"></svg><span class="max-sm:hidden">İndir</span>
                </button>
              </div>
            } @empty { <p class="px-4 py-6 text-center text-sm muted">Eşleşen kişi yok.</p> }
          </div>
        </div>
      }
    </app-modal>
  `
})
export class DebtorFilesComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  readonly open = signal(false);
  readonly loading = signal(false);
  readonly busy = signal<string | null>(null);
  readonly unitId = signal<string | null>(null);
  readonly items = signal<Debtor[]>([]);
  readonly q = signal('');
  readonly shown = computed(() => {
    const q = this.q().trim().toLocaleLowerCase('tr');
    return this.items().filter(d => !q || `${d.name} ${d.units.join(' ')}`.toLocaleLowerCase('tr').includes(q));
  });

  /** Everybody's files. */
  openAll(): void {
    this.unitId.set(null); this.q.set(''); this.items.set([]); this.loading.set(true); this.open.set(true);
    this.api.debtors().subscribe({
      next: list => { this.items.set(list); this.loading.set(false); },
      error: e => { this.loading.set(false); this.open.set(false); this.toast.error(errorText(e)); }
    });
  }

  /** The file of a flat's debtor. */
  forUnit(unitId: string): void {
    if (this.busy()) return;
    this.busy.set(unitId);
    this.api.debtors().subscribe({
      next: list => {
        this.busy.set(null);
        const mine = list.filter(d => d.unitIds.includes(unitId));
        if (mine.length === 0) this.toast.error('Bu dairenin açık borcu yok.');
        else if (mine.length === 1) this.one(mine[0]);
        else { this.unitId.set(unitId); this.q.set(''); this.items.set(mine); this.loading.set(false); this.open.set(true); }
      },
      error: e => { this.busy.set(null); this.toast.error(errorText(e)); }
    });
  }

  one(d: Debtor): void { this.save(d.key, this.api.debtorXlsxUrl(d.key), d.fileName, `${d.name}: ${money(d.openMinorUnits)} borç dosyası indirildi.`); }
  all(): void { this.save('all', this.api.debtorsZipUrl(), `borclular-${todayIso()}.zip`, `${this.items().length} kişinin borç dosyası indirildi.`); }

  private save(key: string, url: string, name: string, done: string): void {
    this.busy.set(key);
    this.api.download(url).subscribe({
      next: b => { this.busy.set(null); saveBlob(b, name); this.toast.success(done); },
      error: () => { this.busy.set(null); this.toast.error('Dosya indirilemedi. Sayfayı yenileyip tekrar deneyin.'); }
    });
  }
}
