import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { Pager } from '../../core/pager';
import { PaymentInfo, Ticket, TicketStatus, TicketThread, TICKET_STATUS_LABEL } from '../../core/models';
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
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page max-w-5xl">
      <app-page-header title="Talepler" [subtitle]="canManage() ? 'Sakinlerin arıza ve istekleri' : 'Arıza bildirin, isteklerinizi iletin'" icon="wrench" module="m-ticket">
        @if (session.isResident()) { <button class="btn btn-primary" (click)="open.set(true)"><svg lucideIcon="plus"></svg>Yeni talep</button> }
      </app-page-header>

      <div class="segmented self-start">
        @for (f of filters; track f.id) { <button [class.active]="filter() === f.id" (click)="filter.set(f.id); load()">{{ f.label }}</button> }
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
            <div class="stack gap-2 items-end">
              <button class="btn btn-ghost btn-sm" (click)="openThread(t.id)"><svg lucideIcon="messages-square"></svg>Mesajlar@if (t.hasPhotoAttachment) { <svg lucideIcon="image" aria-label="fotoğraflı"></svg> }</button>
              @if (canManage() && t.status !== 4) { <button class="btn btn-secondary btn-sm" (click)="edit(t)">Güncelle</button> }
            </div>
          </div>
        } @empty {
          <div class="card"><app-empty title="Talep yok" [text]="session.isResident() ? 'Bir arıza ya da isteğiniz olduğunda buradan iletebilirsiniz.' : null" icon="wrench" module="m-ticket" /></div>
        }
        @if (pager.more()) { <button type="button" class="btn btn-ghost w-full max-md:min-h-[44px]" (click)="pager.next()" [disabled]="pager.loading()">Daha fazla göster</button> }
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

    <app-modal [open]="!!thread()" [title]="thread()?.ticket?.title ?? 'Talep'" [subtitle]="threadInfo()" (closed)="closeThread()">
      @if (thread(); as th) {
        <div class="stack">
          <p class="whitespace-pre-line text-2">{{ th.ticket.description }}</p>
          @if (photoUrls().length || th.ticket.status !== 4) {
            <div class="row gap-2 flex-wrap">
              @for (u of photoUrls(); track u) { <a [href]="u" target="_blank" rel="noopener"><img [src]="u" alt="Talep fotoğrafı" class="size-24 object-cover rounded-[var(--r-sm)] border" /></a> }
              @if (th.ticket.status !== 4 && th.photos.length < 4) {
                <label class="btn btn-secondary btn-sm"><svg lucideIcon="image-plus"></svg>Fotoğraf ekle<input type="file" accept="image/jpeg,image/png" class="sr-only" (change)="addPhoto($event)" /></label>
              }
            </div>
          }
          <div class="stack gap-2">
            @for (c of th.comments; track c.id) {
              <div class="p-3 rounded-[var(--r-md)] max-w-[85%]" [class.self-end]="c.mine" [style.background]="c.mine ? 'var(--c-brand-tint)' : 'var(--c-surface-2)'">
                <p class="text-xs font-semibold text-2">{{ c.authorName }}@if (c.fromManagement) { · Yönetim }</p>
                <p class="whitespace-pre-line">{{ c.body }}</p>
                <p class="text-xs muted">{{ c.createdAtUtc | ago }}</p>
              </div>
            } @empty { <p class="muted text-sm">Henüz mesaj yok.</p> }
          </div>
          @if (th.ticket.status !== 4) {
            <div class="field"><label for="tm">Mesaj</label><textarea id="tm" class="textarea" rows="2" [(ngModel)]="reply" maxlength="2000"></textarea></div>
            <div class="row justify-end"><button class="btn btn-primary" (click)="send()" [disabled]="busy() || !reply.trim()"><svg lucideIcon="send"></svg>Gönder</button></div>
          }
        </div>
      }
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
  /** 18.12.2026: the tab's requests, filtered on the server and read page by page (the list stopped at 100). */
  readonly pager = new Pager<Ticket>((skip, take) => this.api.tickets(this.filter() === 'all' ? null : this.filter(), skip, take), 30);
  readonly items = this.pager.items;
  readonly info = signal<PaymentInfo | null>(null);
  readonly open = signal(false);
  readonly editing = signal<Ticket | null>(null);
  readonly busy = signal(false);
  readonly canManage = computed(() => this.session.has(1, 2, 6));
  readonly shown = this.items;
  category = 'Arıza'; unitId = ''; title = ''; description = ''; newStatus = 2; note = ''; reply = '';
  /** 15.12.2026: ?talep=<id> (a notification's link) opens that request's messages. */
  readonly talep = input<string>();
  readonly thread = signal<TicketThread | null>(null);
  readonly photoUrls = signal<string[]>([]);
  readonly threadInfo = computed(() => { const t = this.thread(); return t ? [t.ticket.category, t.unit, t.openedBy, this.label(t.ticket.status)].filter(x => !!x).join(' · ') : null; });

  constructor() {
    effect(() => { if (this.session.propertyId()) this.load(); });
    effect(() => { const id = this.talep(); if (id && this.session.propertyId()) this.openThread(id); });
  }

  openThread(id: string): void {
    this.api.ticketThread(id).subscribe({
      next: t => {
        this.thread.set(t);
        this.photoUrls().forEach(u => URL.revokeObjectURL(u));
        this.photoUrls.set([]);
        t.photos.forEach(p => this.api.download(this.api.ticketPhotoUrl(id, p)).subscribe(b => this.photoUrls.update(l => [...l, URL.createObjectURL(b)])));
      },
      error: e => this.toast.error(errorText(e, 'Talep açılamadı.'))
    });
  }
  closeThread(): void { this.photoUrls().forEach(u => URL.revokeObjectURL(u)); this.photoUrls.set([]); this.thread.set(null); this.load(); }
  send(): void {
    const t = this.thread(); if (!t) return;
    this.busy.set(true);
    this.api.ticketComment(t.ticket.id, this.reply.trim()).subscribe({
      next: () => { this.busy.set(false); this.reply = ''; this.openThread(t.ticket.id); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
  addPhoto(ev: Event): void {
    const t = this.thread(); const file = (ev.target as HTMLInputElement).files?.[0]; if (!t || !file) return;
    this.api.uploadTicketPhoto(t.ticket.id, file).subscribe({ next: () => this.openThread(t.ticket.id), error: e => this.toast.error(errorText(e, 'Fotoğraf eklenemedi.')) });
  }

  load(): void {
    this.pager.reload();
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
