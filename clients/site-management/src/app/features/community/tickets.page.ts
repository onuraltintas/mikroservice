import { Component, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { PaymentInfo, Ticket, TicketStatus, TICKET_STATUS_LABEL } from '../../core/models';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { EmptyStateComponent } from '../../ui/empty-state.component';
import { ModalComponent } from '../../ui/modal.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { AgoPipe } from '../../ui/pipes';

const CATEGORIES = ['Arıza', 'Temizlik', 'Güvenlik', 'Asansör', 'Bahçe', 'Otopark', 'Gürültü', 'Öneri', 'Diğer'];

@Component({
  selector: 'app-tickets',
  imports: [FormsModule, LucideDynamicIcon, PageHeaderComponent, EmptyStateComponent, ModalComponent, AgoPipe],
  template: `
    <div class="page max-w-5xl">
      <app-page-header title="Talepler" [subtitle]="canManage() ? 'Sakinlerin arıza ve istekleri' : 'Arıza bildirin, isteklerinizi iletin'" icon="wrench" module="m-ticket">
        @if (session.isResident()) { <button class="btn btn-primary" (click)="open.set(true)"><svg lucideIcon="plus"></svg>Yeni talep</button> }
      </app-page-header>

      <div class="segmented self-start">
        @for (f of filters; track f.id) { <button [class.active]="filter() === f.id" (click)="filter.set(f.id)">{{ f.label }}</button> }
      </div>

      <div class="grid gap-3 stagger">
        @for (t of shown(); track t.id) {
          <div class="card card-pad m-ticket row items-start">
            <span class="icon-tile"><svg lucideIcon="wrench"></svg></span>
            <div class="flex-1 min-w-0">
              <div class="row gap-2"><h3>{{ t.title }}</h3><span class="chip">{{ t.category }}</span><span class="chip" [class]="chip(t.status)">{{ label(t.status) }}</span></div>
              <p class="text-2 mt-1 whitespace-pre-line">{{ t.description }}</p>
              @if (t.managerNote) { <p class="text-sm mt-2 p-2.5 rounded-[var(--r-sm)]" style="background:var(--c-surface-2)"><strong>Yönetim:</strong> {{ t.managerNote }}</p> }
              <p class="text-xs muted mt-2">{{ t.createdAtUtc | ago }}</p>
            </div>
            @if (canManage() && t.status !== 4) { <button class="btn btn-secondary btn-sm" (click)="edit(t)">Güncelle</button> }
          </div>
        } @empty {
          <div class="card"><app-empty title="Talep yok" [text]="session.isResident() ? 'Bir arıza ya da isteğiniz olduğunda buradan iletebilirsiniz.' : null" icon="wrench" module="m-ticket" /></div>
        }
      </div>
    </div>

    <app-modal [open]="open()" title="Yeni talep" (closed)="open.set(false)">
      <div class="stack">
        <div class="grid sm:grid-cols-2 gap-3">
          <div class="field"><label for="tc">Konu</label><select id="tc" class="select" [(ngModel)]="category">@for (c of categories; track c) { <option>{{ c }}</option> }</select></div>
          <div class="field"><label for="tu">Daire</label><select id="tu" class="select" [(ngModel)]="unitId"><option value="">Ortak alan</option>@for (u of info()?.units ?? []; track u.unitId) { <option [value]="u.unitId">{{ u.blockName }} / {{ u.unitNumber }}</option> }</select></div>
        </div>
        <div class="field"><label for="tt">Başlık</label><input id="tt" class="input" [(ngModel)]="title" maxlength="160" placeholder="Ör. 3. kat koridor lambası yanmıyor" /></div>
        <div class="field"><label for="td">Açıklama</label><textarea id="td" class="textarea" rows="4" [(ngModel)]="description" maxlength="2000"></textarea></div>
        <div class="row justify-end"><button class="btn btn-secondary" (click)="open.set(false)">Vazgeç</button>
          <button class="btn btn-primary" (click)="create()" [disabled]="busy() || !title.trim() || !description.trim()"><svg lucideIcon="send"></svg>Gönder</button></div>
      </div>
    </app-modal>

    <app-modal [open]="!!editing()" title="Talebi güncelle" [subtitle]="editing()?.title ?? null" (closed)="editing.set(null)">
      <div class="stack">
        <div class="segmented">@for (s of [2, 3, 4]; track s) { <button [class.active]="newStatus === s" (click)="newStatus = s">{{ label(s) }}</button> }</div>
        <div class="field"><label for="mn">Sakine not</label><textarea id="mn" class="textarea" rows="3" [(ngModel)]="note" maxlength="500"></textarea></div>
        <div class="row justify-end"><button class="btn btn-secondary" (click)="editing.set(null)">Vazgeç</button><button class="btn btn-primary" (click)="update()" [disabled]="busy()">Kaydet</button></div>
      </div>
    </app-modal>
  `
})
export class TicketsPage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  readonly categories = CATEGORIES;
  readonly filters = [{ id: 'open', label: 'Açık' }, { id: 'done', label: 'Kapanan' }, { id: 'all', label: 'Tümü' }];
  readonly filter = signal('open');
  readonly items = signal<Ticket[]>([]);
  readonly info = signal<PaymentInfo | null>(null);
  readonly open = signal(false);
  readonly editing = signal<Ticket | null>(null);
  readonly busy = signal(false);
  readonly canManage = computed(() => this.session.has(1, 2, 6));
  readonly shown = computed(() => this.items().filter(t => this.filter() === 'all' || (this.filter() === 'open') === (t.status <= TicketStatus.InProgress)));
  category = 'Arıza'; unitId = ''; title = ''; description = ''; newStatus = 2; note = '';

  constructor() { effect(() => { if (this.session.propertyId()) this.load(); }); }

  load(): void {
    this.api.tickets().subscribe(t => this.items.set([...t].sort((a, b) => b.createdAtUtc.localeCompare(a.createdAtUtc))));
    if (this.session.isResident()) this.api.paymentInfo().subscribe(i => { this.info.set(i); this.unitId = i.units[0]?.unitId ?? ''; });
  }
  label(s: number): string { return TICKET_STATUS_LABEL[s]; }
  chip(s: number): string { return s === 1 ? 'chip-warning' : s === 2 ? 'chip-info' : 'chip-success'; }
  edit(t: Ticket): void { this.editing.set(t); this.newStatus = Math.max(2, t.status); this.note = t.managerNote ?? ''; }

  create(): void {
    this.busy.set(true);
    this.api.createTicket({ unitId: this.unitId || null, category: this.category, title: this.title.trim(), description: this.description.trim(), hasPhotoAttachment: false }).subscribe({
      next: () => { this.busy.set(false); this.open.set(false); this.title = ''; this.description = ''; this.toast.success('Talebiniz yönetime iletildi.'); this.load(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  update(): void {
    this.busy.set(true);
    this.api.updateTicket(this.editing()!.id, this.newStatus, this.note.trim() || null).subscribe({
      next: () => { this.busy.set(false); this.editing.set(null); this.toast.success('Talep güncellendi.'); this.load(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
}
