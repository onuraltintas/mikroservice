import { Component, computed, effect, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { Pager } from '../../core/pager';
import { Broadcast, BroadcastTarget, RecipientPreview, Structure, TARGET_LABEL } from '../../core/models';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { TrDateTimePipe } from '../../ui/pipes';

@Component({
  selector: 'app-broadcasts',
  imports: [FormsModule, RouterLink, LucideDynamicIcon, PageHeaderComponent, TrDateTimePipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page">
      <app-page-header title="Mesaj gönder" subtitle="Telefon bildirimi, e-posta ve SMS ile; isterseniz duyuru olarak da kalır" icon="send" module="m-announce">
        <a class="btn btn-ghost" routerLink="/panel/yonetim/ayarlar" [queryParams]="{ sekme: 'bildirim' }"><svg lucideIcon="calendar-clock"></svg>Hatırlatma ayarları</a>
      </app-page-header>

      <div class="grid gap-4 lg:grid-cols-[1.2fr_1fr]">
        <div class="card card-pad stack m-announce">
          <div class="field"><span class="label">Kime?</span>
            <div class="flex flex-wrap gap-2">
              @for (t of targets; track t) { <button type="button" class="chip cursor-pointer border-0 !py-1.5 !px-3" [class.chip-accent]="target() === t" (click)="setTarget(t)">{{ label(t) }}</button> }
            </div></div>
          @if (target() === 2) { <div class="row">@for (b of structure()?.blocks ?? []; track b.id) { <label class="check chip"><input type="checkbox" [checked]="ids().has(b.id)" (change)="flip(b.id)" />{{ b.name }}</label> }</div> }
          @if (target() === 3) {
            <div class="max-h-40 overflow-y-auto grid grid-cols-3 sm:grid-cols-5 gap-1.5 p-2 rounded-[var(--r-md)]" style="background:var(--c-surface-2)">
              @for (u of units(); track u.id) { <label class="check text-sm"><input type="checkbox" [checked]="ids().has(u.id)" (change)="flip(u.id)" />{{ u.unitNumber }}</label> }</div>
          }
          <!-- 15.12.2026: residents with no app account get it by e-mail (or SMS) at the contact on their record. -->
          <p class="text-sm"><svg lucideIcon="users" class="size-4 inline -mt-0.5"></svg> <strong>{{ count() === null ? '…' : count()! + (sms()?.contactCount ?? 0) }}</strong> kişiye gidecek
            @if ((sms()?.contactCount ?? 0) > 0) { <span class="muted">· {{ count() }} uygulamada, {{ sms()?.contactCount }} uygulaması olmayan sakine e-posta ya da SMS ile</span> }</p>
          <div class="field"><label for="bt">Başlık</label><input id="bt" class="input" [(ngModel)]="title" maxlength="160" placeholder="Ör. Yarın 10:00–14:00 su kesintisi" /></div>
          <div class="field"><label for="bb">Mesaj</label><textarea id="bb" class="textarea" rows="5" [(ngModel)]="body" maxlength="2000"></textarea><span class="hint text-right">{{ body.length }}/2000</span></div>
          <div class="row">
            <label class="switch"><input type="checkbox" [(ngModel)]="push" /><span>Telefon bildirimi</span></label>
            <label class="switch"><input type="checkbox" [(ngModel)]="email" /><span>E-posta</span></label>
            @if (sms(); as s) { @if (s.smsAllowed) { <label class="switch"><input type="checkbox" [(ngModel)]="smsOn" /><span>SMS</span></label> } }
            <label class="switch"><input type="checkbox" [(ngModel)]="announce" /><span>Duyurulara ekle</span></label>
          </div>
          @if (smsOn && sms(); as s) {
            <div class="alert" [class.alert-warning]="s.smsRecipientCount > s.smsRemaining" role="status">
              <svg lucideIcon="smartphone"></svg>
              <div class="text-sm">
                <strong>{{ s.smsRecipientCount }}</strong> kişiye SMS gider (telefonu olan ve SMS'i kapatmamış olanlar). Bu ay <strong>{{ s.smsRemaining }}</strong> SMS hakkınız var.
                SMS tek mesajdır: site adı, başlık ve metnin ilk kısmı ({{ smsLength() }}/155 karakter).
                @if (s.smsRecipientCount > s.smsRemaining) { <br />Hak yetmiyor: hedefi daraltın ya da SMS'siz gönderin. }
              </div>
            </div>
          }
          <div class="row items-end">
            <div class="segmented"><button [class.active]="!later" (click)="later = false">Hemen</button><button [class.active]="later" (click)="later = true">İleri tarihte</button></div>
            @if (later) { <input class="input !w-auto" type="datetime-local" [(ngModel)]="when" aria-label="Gönderim zamanı" /> }
            <span class="spacer"></span>
            <button class="btn btn-primary" (click)="send()" [disabled]="busy() || !title.trim() || !body.trim() || (!push && !email && !smsOn) || smsShort()"><svg lucideIcon="send"></svg>{{ later ? 'Zamanla' : 'Gönder' }}</button>
          </div>
          <p class="hint">Telefon bildirimleri 22:00–08:00 arasında, kişi sessiz saatleri açtıysa sabah gider.</p>
        </div>

        <div class="card overflow-hidden self-start">
          <div class="px-5 pt-4 pb-2"><h3>Gönderilenler</h3></div>
          <div class="list">
            @for (b of history(); track b.id) {
              <div class="list-item items-start">
                <span class="icon-tile m-announce" style="width:2.25rem;height:2.25rem"><svg [lucideIcon]="b.sentAtUtc ? 'send' : 'clock'"></svg></span>
                <div class="flex-1 min-w-0"><p class="font-semibold truncate">{{ b.title }}</p>
                  <p class="text-xs muted">{{ label(b.target) }} · {{ (b.sentAtUtc ?? b.scheduledAtUtc) | trDateTime }}@if (b.sms) { · SMS }</p>
                  @if (b.sentAtUtc) {
                    <div class="mt-1.5 h-1.5 rounded-full overflow-hidden" style="background:var(--c-surface-3)"><div class="h-full rounded-full" style="background:var(--c-m-announce)" [style.width.%]="b.recipientCount ? (b.readCount ?? 0) * 100 / b.recipientCount : 0"></div></div>
                    <p class="text-xs muted mt-1">{{ b.readCount ?? '—' }}/{{ b.recipientCount }} okundu</p>
                  } @else { <span class="chip chip-info mt-1">Zamanlandı</span> }
                </div>
              </div>
            } @empty { <p class="px-5 pb-5 muted text-sm">Henüz mesaj gönderilmedi.</p> }
          </div>
          @if (pager.more()) { <div class="p-3 border-t border-[var(--c-border)]"><button type="button" class="btn btn-ghost btn-sm w-full max-md:min-h-[44px]" (click)="pager.next()" [disabled]="pager.loading()">Daha fazla göster</button></div> }
        </div>
      </div>
    </div>
  `
})
export class BroadcastsPage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  readonly targets = [1, 6, 5, 4, 2, 3, 7];
  readonly target = signal<BroadcastTarget>(BroadcastTarget.Everyone);
  readonly ids = signal<Set<string>>(new Set());
  readonly count = signal<number | null>(null);
  readonly sms = signal<RecipientPreview | null>(null);
  /** 18.12.2026: page by page (the list stopped at 100). */
  readonly pager = new Pager<Broadcast>((skip, take) => this.api.broadcasts(skip, take), 30);
  readonly history = this.pager.items;
  readonly structure = signal<Structure | null>(null);
  readonly busy = signal(false);
  readonly units = computed(() => (this.structure()?.blocks ?? []).flatMap(b => b.units));
  title = ''; body = ''; push = true; email = false; announce = true; later = false; when = ''; smsOn = false;

  /** Length of the single SMS: "Site: Title. Body" cut to 155 characters (as the server builds it). */
  smsLength(): number { return Math.min(155, `${this.session.property()?.name ?? ''}: ${this.title.trim()}. ${this.body.trim()}`.replace(/\s+/g, ' ').length); }
  smsShort(): boolean { const s = this.sms(); return this.smsOn && !!s && s.smsRecipientCount > s.smsRemaining; }
  private timer: ReturnType<typeof setTimeout> | null = null;

  constructor() {
    effect(() => { if (this.session.propertyId()) { this.api.structure().subscribe(s => this.structure.set(s)); this.loadHistory(); this.preview(); } });
  }

  label(t: number): string { return TARGET_LABEL[t]; }
  loadHistory(): void { this.pager.reload(); }
  setTarget(t: BroadcastTarget): void { this.target.set(t); this.ids.set(new Set()); this.preview(); }
  flip(id: string): void { this.ids.update(s => { const n = new Set(s); n.has(id) ? n.delete(id) : n.add(id); return n; }); this.preview(); }

  preview(): void {
    if (this.timer) clearTimeout(this.timer);
    this.count.set(null);
    const t = this.target();
    if ((t === 2 || t === 3) && this.ids().size === 0) { this.count.set(0); return; }
    this.timer = setTimeout(() => this.api.previewBroadcast(t, t === 2 || t === 3 ? [...this.ids()] : null).subscribe({
      next: r => { this.count.set(r.recipientCount); this.sms.set(r); if (!r.smsAllowed) this.smsOn = false; },
      error: () => this.count.set(0) }), 300);
  }

  send(): void {
    if ((this.target() === 2 || this.target() === 3) && this.ids().size === 0) { this.toast.error('Blok ya da daire seçin.'); return; }
    const scheduled = this.later && this.when ? new Date(this.when).toISOString() : null;
    if (this.later && !scheduled) { this.toast.error('Gönderim zamanını seçin.'); return; }
    this.busy.set(true);
    this.api.sendBroadcast({ target: this.target(), targetIds: this.target() === 2 || this.target() === 3 ? [...this.ids()] : null, title: this.title.trim(), body: this.body.trim(),
      push: this.push, email: this.email, sms: this.smsOn, alsoAnnouncement: this.announce, scheduledAtUtc: scheduled }).subscribe({
      next: b => { this.busy.set(false); this.toast.success(b.sentAtUtc ? `${b.recipientCount} kişiye gönderildi.` : 'Mesaj zamanlandı.'); this.title = ''; this.body = ''; this.smsOn = false; this.loadHistory(); this.preview(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
}
