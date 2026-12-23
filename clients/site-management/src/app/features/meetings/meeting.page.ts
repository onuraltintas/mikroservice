import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import {
  Meeting, MeetingAttendance, MeetingAttendee, MeetingDecision, MeetingDeliveryRow, MeetingKind, MeetingPdf, MeetingRecipient, MeetingSession,
  MeetingStatus, Presence, VoteChoice, VoteMode
} from '../../core/models';
import { saveBlob, todayIso } from '../../core/format';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { ConfirmService } from '../../ui/confirm.service';
import { ModalComponent } from '../../ui/modal.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { fromLocalInput, kindText, meetingWhen, statusChip, statusText, toLocalInput } from './meeting-format';

type Tab = 'info' | 'call' | 'meeting' | 'decisions' | 'minutes';

interface ItemForm { text: string; voted: boolean; yes: number; no: number; abstain: number; votes: Record<string, VoteChoice>; }

/** 19.12.2026: one general assembly, from its call to its published decisions. Every step is optional. */
@Component({
  selector: 'app-meeting',
  imports: [FormsModule, RouterLink, LucideDynamicIcon, PageHeaderComponent, ModalComponent],
  styles: [`
    .vote { min-width: 4.5rem; }
    .vote.on-yes { background: var(--c-success); color: #fff; border-color: var(--c-success); }
    .vote.on-no { background: var(--c-danger); color: #fff; border-color: var(--c-danger); }
    .vote.on-abs { background: var(--c-warning); color: #111; border-color: var(--c-warning); }
    .presence button.active { font-weight: 700; }
  `],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page">
      <a routerLink="/panel/yonetim/genel-kurul" class="text-sm muted row gap-1 items-center w-fit"><svg lucideIcon="arrow-left" class="size-4"></svg>Genel kurullar</a>
      @if (m(); as mt) {
        <app-page-header [title]="mt.title" [subtitle]="kind(mt.kind) + ' genel kurul · ' + when(mt.firstAt) + ' · ' + mt.firstPlace" icon="gavel" module="m-announce">
          <span class="chip" [class]="chip(mt.status)">{{ status(mt.status) }}</span>
        </app-page-header>

        <div class="card card-pad row flex-wrap gap-2 items-center">
          <span class="text-sm font-semibold mr-1">Belgeler (PDF):</span>
          @for (d of docs; track d.kind) {
            <button class="btn btn-secondary btn-sm" (click)="pdf(d.kind)" [disabled]="busy() === d.kind"><svg lucideIcon="file-down"></svg>{{ d.label }}</button>
          }
        </div>

        <div class="segmented overflow-x-auto" role="group" aria-label="Bölüm">
          @for (t of tabs; track t.key) {
            <button [class.active]="tab() === t.key" (click)="go(t.key)" [attr.aria-pressed]="tab() === t.key">{{ t.label }}</button>
          }
        </div>

        @switch (tab()) {
          @case ('info') {
            <div class="card card-pad stack">
              @if (mt.daysUntilFirst >= 0 && mt.daysUntilFirst < 15 && mt.status !== S.Closed) {
                <div class="card p-3 row gap-2 items-start" style="border-color: var(--c-warning)">
                  <svg lucideIcon="triangle-exclamation-point" class="size-5 shrink-0" style="color: var(--c-warning)"></svg>
                  <p class="text-sm"><b>Toplantıya 15 günden az kaldı.</b> Çağrının toplantıdan en az 15 gün önce ulaşmış olması gerekir; gerekirse tarihi ileri alın.</p>
                </div>
              }
              <div class="grid sm:grid-cols-2 gap-3">
                <div class="field"><label for="ik">Toplantı türü</label>
                  <select id="ik" class="input" [(ngModel)]="info.kind" [disabled]="!manager()">
                    <option [ngValue]="K.Ordinary">Olağan</option><option [ngValue]="K.Extraordinary">Olağanüstü</option>
                  </select></div>
                <div class="field"><label for="it">Başlık</label><input id="it" class="input" [(ngModel)]="info.title" maxlength="200" [disabled]="!manager()" /></div>
                <div class="field"><label for="i1">1. toplantı</label><input id="i1" class="input" type="datetime-local" [(ngModel)]="info.firstAt" [disabled]="!manager()" /></div>
                <div class="field"><label for="i1p">Yeri</label><input id="i1p" class="input" [(ngModel)]="info.firstPlace" maxlength="300" [disabled]="!manager()" /></div>
                <div class="field"><label for="i2">2. toplantı (çoğunluk sağlanamazsa)</label><input id="i2" class="input" type="datetime-local" [(ngModel)]="info.secondAt" [disabled]="!manager()" /></div>
                <div class="field"><label for="i2p">2. toplantı yeri</label><input id="i2p" class="input" [(ngModel)]="info.secondPlace" maxlength="300" placeholder="Boşsa aynı yer" [disabled]="!manager()" /></div>
              </div>
              <div class="field"><label for="ia">Gündem (her satır bir madde)</label>
                <textarea id="ia" class="input" rows="11" [(ngModel)]="info.agenda" [disabled]="!manager()"></textarea>
                @if (mt.status !== S.Draft) { <p class="text-xs muted mt-1">Çağrı gönderildikten sonra gündemi değiştirirseniz çağrıyı yeniden göndermeyi unutmayın.</p> }</div>
              <div class="field"><label for="ic">Çağrı yazısına ek metin (isteğe bağlı)</label><textarea id="ic" class="input" rows="3" [(ngModel)]="info.callText" maxlength="2000" [disabled]="!manager()"></textarea></div>
              @if (manager()) {
                <div class="row gap-2 justify-end">
                  @if (mt.status === S.Draft) { <button class="btn btn-ghost" (click)="remove()"><svg lucideIcon="trash"></svg>Sil</button> }
                  <button class="btn btn-primary" (click)="saveInfo()" [disabled]="saving()">{{ saving() ? 'Kaydediliyor…' : 'Kaydet' }}</button>
                </div>
              }
            </div>
          }

          @case ('call') {
            <div class="card card-pad stack">
              <div class="row flex-wrap gap-2 items-center">
                <div class="flex-1 min-w-56">
                  <p class="font-semibold">Çağrının gönderimi</p>
                  <p class="text-sm muted">Uygulama, e-posta ve SMS ile gönderilir; bildirimleri kapatan maliklere de gider. Elden teslim için teslim listesini yazdırın.</p>
                </div>
                @if (manager()) { <button class="btn btn-primary" (click)="openSend()"><svg lucideIcon="send"></svg>{{ recipients().length ? 'Yeniden gönder' : 'Çağrıyı gönder' }}</button> }
              </div>
              @if (recipients().length) {
                <div class="table-wrap">
                  <table class="table">
                    <thead><tr><th>Daire</th><th>Kişi</th><th>Yol</th><th>Tarih</th></tr></thead>
                    <tbody>
                      @for (r of recipients(); track $index) {
                        <tr>
                          <td class="whitespace-nowrap">{{ r.block }} / {{ r.unitNumber }}</td>
                          <td>{{ r.name }} <span class="text-xs muted">· {{ r.role }}</span></td>
                          <td>@if (r.skipReason) { <span class="chip chip-warning">{{ skipText(r.skipReason) }}</span> } @else { {{ channelText(r.channels) }} }</td>
                          <td class="whitespace-nowrap text-sm">{{ when(r.sentAtUtc) }}</td>
                        </tr>
                      }
                    </tbody>
                  </table>
                </div>
              } @else { <p class="text-sm muted">Çağrı henüz platformdan gönderilmedi.</p> }
            </div>

            <div class="card card-pad stack">
              <div>
                <p class="font-semibold">Elden teslim</p>
                <p class="text-sm muted">Teslim edilen dairelerin tarihini ve teslim alanı yazın; teslim listesi PDF'inde görünür.</p>
              </div>
              <div class="table-wrap">
                <table class="table">
                  <thead><tr><th>Daire</th><th>Kat maliki</th><th>Platformdan</th><th>Teslim tarihi</th><th>Teslim alan</th><th></th></tr></thead>
                  <tbody>
                    @for (d of deliveries(); track d.unitId) {
                      <tr>
                        <td class="whitespace-nowrap">{{ d.block }} / {{ d.unitNumber }}</td>
                        <td>{{ d.ownerNames }}</td>
                        <td class="text-sm whitespace-nowrap">{{ d.platform }}</td>
                        <td><input class="input" type="date" [(ngModel)]="hand[d.unitId].on" [disabled]="!manager()" [attr.aria-label]="d.block + ' ' + d.unitNumber + ' teslim tarihi'" /></td>
                        <td><input class="input" [(ngModel)]="hand[d.unitId].by" maxlength="300" placeholder="Ad soyad / yakınlık" [disabled]="!manager()" [attr.aria-label]="d.block + ' ' + d.unitNumber + ' teslim alan'" /></td>
                        <td>@if (manager()) { <button class="btn btn-ghost btn-sm" (click)="saveDelivery(d)" [attr.aria-label]="d.block + ' ' + d.unitNumber + ' teslimini kaydet'"><svg lucideIcon="check"></svg></button> }</td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            </div>
          }

          @case ('meeting') {
            @if (att(); as a) {
              <div class="card card-pad stack">
                <div class="grid sm:grid-cols-3 gap-3">
                  <div class="field"><label for="hs">Yapılan toplantı</label>
                    <select id="hs" class="input" [(ngModel)]="held.session" [disabled]="!manager()">
                      <option [ngValue]="Sess.First">1. toplantı</option><option [ngValue]="Sess.Second">2. toplantı</option>
                    </select></div>
                  <div class="field"><label for="hc">Toplantı başkanı</label><input id="hc" class="input" [(ngModel)]="held.chair" maxlength="300" [disabled]="!manager()" /></div>
                  <div class="field"><label for="hy">Yazman(lar)</label><input id="hy" class="input" [(ngModel)]="held.secretaries" maxlength="300" [disabled]="!manager()" /></div>
                </div>
                @if (manager()) { <div class="row justify-end"><button class="btn btn-secondary" (click)="saveHeld()">Toplantı bilgilerini kaydet</button></div> }
              </div>

              <div class="card card-pad stack" aria-live="polite">
                <p class="font-semibold">Toplantı yeter sayısı: kişi {{ a.quorum.people }}/{{ a.quorum.peopleTotal }} {{ a.quorum.peopleMet ? '✓' : '✗' }}
                  @if (a.showLandShare) { · arsa payı {{ a.quorum.shareMet ? '✓' : '✗' }} }</p>
                @if (a.quorum.unitsMissingShare > 0 && a.showLandShare) { <p class="text-sm" style="color: var(--c-warning)">{{ a.quorum.unitsMissingShare }} dairenin arsa payı eksik</p> }
                @if (mt.heldSession === Sess.Second) { <p class="text-sm muted">İkinci toplantıda yeter sayı aranmaz.</p> }
                @if (!a.showLandShare) { <p class="text-sm muted">Arsa payları girilmediği için yalnızca kişi sayısı hesaplanıyor.</p> }
                @for (w of a.proxyWarnings ?? []; track w.name) {
                  <p class="text-sm" style="color: var(--c-warning)">{{ w.name }} {{ w.count }} kat malikine vekâlet ediyor; bu sitede en fazla {{ w.limit }} kişiye vekâlet edilebilir (KMK md. 31).</p>
                }
              </div>

              <div class="table-wrap">
                <table class="table">
                  <thead><tr><th>Daire</th><th>Kat maliki</th>@if (a.showLandShare) { <th class="right">Arsa payı</th> }<th>Katılım</th><th>Vekil</th></tr></thead>
                  <tbody>
                    @for (r of a.rows; track r.id) {
                      <tr>
                        <td class="whitespace-nowrap">{{ r.block }} / {{ r.unitNumber }}</td>
                        <td>{{ r.ownerNames }}</td>
                        @if (a.showLandShare) { <td class="right num">{{ r.landShare ?? '—' }}</td> }
                        <td>
                          <div class="segmented presence" role="group" [attr.aria-label]="r.block + ' ' + r.unitNumber + ' katılım'">
                            @for (p of presences; track p.v) {
                              <button [class.active]="r.presence === p.v" (click)="mark(r, p.v)" [disabled]="!manager()" [attr.aria-pressed]="r.presence === p.v">{{ p.label }}</button>
                            }
                          </div>
                        </td>
                        <td>@if (r.presence === P.ByProxy) {
                          <input class="input" [ngModel]="r.proxyName" (change)="proxy(r, $any($event.target).value)" maxlength="300" placeholder="Vekilin adı soyadı" [disabled]="!manager()" [attr.aria-label]="r.block + ' ' + r.unitNumber + ' vekil'" />
                        }</td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            } @else { <div class="skeleton h-32"></div> }
          }

          @case ('decisions') {
            @if (decisions(); as ds) {
              @if (!att()?.marked) { <p class="text-sm muted">Katılım işaretlenmediği için oylar toplam sayı olarak girilir. Katılımı işaretlerseniz kişi kişi oy verilir.</p> }
              @else { <p class="text-sm muted">Her dairenin bir oyu vardır; birden çok dairesi olan malikin oyu tüm oyların üçte birini geçemez (KMK md. 31).</p> }
              @for (d of ds; track d.item.id) {
                <div class="card card-pad stack">
                  <div class="row gap-2 items-center">
                    <p class="font-semibold flex-1">{{ d.item.order }}. {{ d.item.title }}</p>
                    @if (d.item.voteMode !== VM.None) { <span class="chip" [class]="d.result.accepted ? 'chip-success' : 'chip-danger'">{{ d.result.accepted ? 'Kabul edildi' : 'Kabul edilmedi' }} · {{ d.result.yes }}/{{ d.result.no }}/{{ d.result.abstain }}</span> }
                  </div>
                  <div class="field"><label [for]="'dt' + d.item.id">Karar metni</label>
                    <textarea [id]="'dt' + d.item.id" class="input" rows="2" [(ngModel)]="forms[d.item.id].text" maxlength="4000" [disabled]="!manager()"></textarea></div>
                  <label class="row gap-2 items-center text-sm"><input type="checkbox" [(ngModel)]="forms[d.item.id].voted" [disabled]="!manager()" /> Bu madde oylandı</label>
                  @if (forms[d.item.id].voted) {
                    @if (att()?.marked) {
                      @if (d.item.voteMode === VM.Totals) {
                        <p class="text-sm muted">Bu madde toplam sayıyla oylandı ({{ d.result.yes }} kabul, {{ d.result.no }} ret, {{ d.result.abstain }} çekimser). Kişi kişi kaydederseniz toplamların yerine geçer.</p>
                      }
                      <div class="stack gap-1">
                        @for (r of present(); track r.id) {
                          <div class="row flex-wrap gap-2 items-center">
                            <span class="flex-1 min-w-40 text-sm">{{ r.block }} / {{ r.unitNumber }} · {{ r.ownerNames }}</span>
                            @for (c of choices; track c.v) {
                              <button class="btn btn-sm vote" [class]="forms[d.item.id].votes[r.id] === c.v ? c.cls : 'btn-secondary'" (click)="forms[d.item.id].votes[r.id] = c.v" [disabled]="!manager()"
                                [attr.aria-pressed]="forms[d.item.id].votes[r.id] === c.v" [attr.aria-label]="r.block + ' ' + r.unitNumber + ' ' + c.label">{{ c.label }}</button>
                            }
                          </div>
                        }
                      </div>
                    } @else {
                      <div class="grid grid-cols-3 gap-3 max-w-md">
                        <div class="field"><label [for]="'dy' + d.item.id">Kabul</label><input [id]="'dy' + d.item.id" class="input num" type="number" min="0" [(ngModel)]="forms[d.item.id].yes" [disabled]="!manager()" /></div>
                        <div class="field"><label [for]="'dn' + d.item.id">Ret</label><input [id]="'dn' + d.item.id" class="input num" type="number" min="0" [(ngModel)]="forms[d.item.id].no" [disabled]="!manager()" /></div>
                        <div class="field"><label [for]="'da' + d.item.id">Çekimser</label><input [id]="'da' + d.item.id" class="input num" type="number" min="0" [(ngModel)]="forms[d.item.id].abstain" [disabled]="!manager()" /></div>
                      </div>
                    }
                  }
                  @if (d.noNames.length) { <p class="text-xs muted">Ret: {{ d.noNames.join(', ') }}</p> }
                  @if (d.abstainNames.length) { <p class="text-xs muted">Çekimser: {{ d.abstainNames.join(', ') }}</p> }
                  @if (manager()) { <div class="row justify-end"><button class="btn btn-secondary btn-sm" (click)="saveDecision(d)" [disabled]="busy() === d.item.id">Kaydet</button></div> }
                </div>
              }
            } @else { <div class="skeleton h-32"></div> }
          }

          @case ('minutes') {
            <div class="card card-pad stack">
              <p class="font-semibold">Toplantı tutanağı</p>
              <p class="text-sm muted">Tutanak; katılımı, oylamayı ve karar metinlerini içerir. Yazdırıp imzalatın ve karar defterine yapıştırın. Katılım işaretlendiyse imza bölümünde yalnızca katılanlar yer alır.</p>
              <div class="row flex-wrap gap-2">
                <button class="btn btn-secondary" (click)="pdf('minutes')" [disabled]="busy() === 'minutes'"><svg lucideIcon="file-down"></svg>Tutanağı indir</button>
                @if (manager()) {
                  <button class="btn btn-primary" (click)="publish()" [disabled]="saving()"><svg lucideIcon="megaphone"></svg>{{ mt.status === S.Closed ? 'Kararları yeniden yayınla' : 'Kararları sakinlere yayınla' }}</button>
                }
              </div>
              @if (mt.status === S.Closed) { <p class="text-sm" style="color: var(--c-success)">Kararlar Duyurular'da yayında. Yeniden yayınlarsanız aynı duyuru güncellenir.</p> }
            </div>
          }
        }
      } @else { <div class="skeleton h-48"></div> }
    </div>

    <app-modal [open]="sendOpen()" title="Çağrıyı gönder" subtitle="Çağrı zorunlu bildirimdir; duyuru bildirimini kapatanlara da gider" (closed)="sendOpen.set(false)">
      <div class="stack">
        <label class="row gap-2 items-center"><input type="checkbox" [(ngModel)]="send.push" /> Uygulama bildirimi</label>
        <label class="row gap-2 items-center"><input type="checkbox" [(ngModel)]="send.email" /> E-posta</label>
        <label class="row gap-2 items-center"><input type="checkbox" [(ngModel)]="send.sms" /> SMS (sitenin SMS ayarı açıksa)</label>
        <label class="row gap-2 items-center"><input type="checkbox" [(ngModel)]="send.includeTenants" /> Kiracılara da gönder (bilgi amaçlı)</label>
        @if (recipients().length) { <label class="row gap-2 items-center"><input type="checkbox" [(ngModel)]="send.onlyNew" /> Yalnızca yeni maliklere (daha önce ulaşılanlara tekrar gitmez)</label> }
        <div class="row justify-end gap-2">
          <button class="btn btn-ghost" (click)="sendOpen.set(false)">Vazgeç</button>
          <button class="btn btn-primary" (click)="sendCall()" [disabled]="saving()">{{ saving() ? 'Gönderiliyor…' : 'Gönder' }}</button>
        </div>
      </div>
    </app-modal>
  `
})
export class MeetingPage {
  private readonly api = inject(ApiService);
  protected readonly session = inject(SessionService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  private readonly router = inject(Router);
  private readonly id = inject(ActivatedRoute).snapshot.paramMap.get('id')!;

  protected readonly K = MeetingKind;
  protected readonly S = MeetingStatus;
  protected readonly Sess = MeetingSession;
  protected readonly P = Presence;
  protected readonly VM = VoteMode;
  readonly kind = kindText;
  readonly when = meetingWhen;
  readonly status = statusText;
  readonly chip = statusChip;

  readonly tabs: { key: Tab; label: string }[] = [
    { key: 'info', label: 'Bilgiler ve gündem' }, { key: 'call', label: 'Çağrı' }, { key: 'meeting', label: 'Toplantı' },
    { key: 'decisions', label: 'Kararlar' }, { key: 'minutes', label: 'Tutanak' }
  ];
  readonly docs: { kind: MeetingPdf; label: string }[] = [
    { kind: 'call', label: 'Çağrı yazısı' }, { kind: 'delivery', label: 'Teslim listesi' }, { kind: 'hazirun', label: 'Hazirun cetveli' },
    { kind: 'proxy', label: 'Vekâletname' }, { kind: 'minutes', label: 'Tutanak' }
  ];
  readonly presences = [{ v: Presence.Absent, label: 'Yok' }, { v: Presence.InPerson, label: 'Bizzat' }, { v: Presence.ByProxy, label: 'Vekâleten' }];
  readonly choices = [{ v: VoteChoice.Yes, label: 'Kabul', cls: 'on-yes' }, { v: VoteChoice.No, label: 'Ret', cls: 'on-no' }, { v: VoteChoice.Abstain, label: 'Çekimser', cls: 'on-abs' }];

  readonly m = signal<Meeting | null>(null);
  readonly tab = signal<Tab>('info');
  readonly saving = signal(false);
  readonly busy = signal<string | null>(null);
  readonly recipients = signal<MeetingRecipient[]>([]);
  readonly deliveries = signal<MeetingDeliveryRow[]>([]);
  readonly att = signal<MeetingAttendance | null>(null);
  readonly decisions = signal<MeetingDecision[] | null>(null);
  readonly sendOpen = signal(false);
  readonly manager = computed(() => this.session.isManager());
  readonly present = computed(() => (this.att()?.rows ?? []).filter(r => r.presence !== Presence.Absent));

  info = { kind: MeetingKind.Ordinary, title: '', firstAt: '', firstPlace: '', secondAt: '', secondPlace: '', agenda: '', callText: '' };
  held = { session: MeetingSession.First, chair: '', secretaries: '' };
  send = { includeTenants: false, push: true, email: true, sms: false, onlyNew: false };
  hand: Record<string, { on: string; by: string }> = {};
  forms: Record<string, ItemForm> = {};

  constructor() { this.load(); }

  private fail = (e: unknown) => { this.saving.set(false); this.busy.set(null); this.toast.error(errorText(e)); };

  private load(): void {
    this.api.meeting(this.id).subscribe({ next: m => this.setMeeting(m), error: this.fail });
  }

  private setMeeting(m: Meeting): void {
    this.m.set(m);
    this.info = {
      kind: m.kind, title: m.title, firstAt: toLocalInput(m.firstAt), firstPlace: m.firstPlace, secondAt: toLocalInput(m.secondAt),
      secondPlace: m.secondPlace ?? '', agenda: m.agenda.map(a => a.title).join('\n'), callText: m.callText ?? ''
    };
    this.held = { session: m.heldSession ?? MeetingSession.First, chair: m.chairName ?? '', secretaries: m.secretaryNames ?? '' };
  }

  go(t: Tab): void {
    this.tab.set(t);
    if (t === 'call') this.loadCall();
    // Decisions load after attendance: the per-person vote buttons are built from who is present.
    if (t === 'meeting' || t === 'decisions')
      this.api.meetingAttendance(this.id).subscribe({ next: a => { this.att.set(a); if (t === 'decisions') this.loadDecisions(); }, error: this.fail });
  }

  private loadCall(): void {
    this.api.meetingRecipients(this.id).subscribe({ next: r => this.recipients.set(r), error: this.fail });
    this.api.meetingDeliveryRows(this.id).subscribe({
      next: rows => {
        for (const d of rows) this.hand[d.unitId] = { on: d.deliveredOn ? this.isoFromTr(d.deliveredOn) : '', by: d.receivedBy ?? '' };
        this.deliveries.set(rows);
      },
      error: this.fail
    });
  }

  /** "20.12.2026" → "2026-12-20". */
  private isoFromTr(text: string): string { const [d, m, y] = text.split('.'); return `${y}-${m}-${d}`; }

  private loadDecisions(): void {
    this.api.meetingDecisions(this.id).subscribe({ next: d => this.setDecisions(d), error: this.fail });
  }

  private setDecisions(ds: MeetingDecision[]): void {
    for (const d of ds) {
      const votes: Record<string, VoteChoice> = {};
      for (const r of this.present()) votes[r.id] = d.votes?.[r.id] ?? VoteChoice.Yes;
      this.forms[d.item.id] = {
        text: d.item.decisionText ?? '', voted: d.item.voteMode !== VoteMode.None,
        yes: d.result.yes, no: d.result.no, abstain: d.result.abstain, votes
      };
    }
    this.decisions.set(ds);
  }

  pdf(kind: MeetingPdf): void {
    const names: Record<MeetingPdf, string> = {
      call: 'genel-kurul-cagri.pdf', delivery: 'cagri-teslim-listesi.pdf', hazirun: 'hazirun-cetveli.pdf', proxy: 'vekaletname.pdf', minutes: 'genel-kurul-tutanagi.pdf'
    };
    this.busy.set(kind);
    this.api.download(this.api.meetingPdfUrl(this.id, kind)).subscribe({ next: b => { this.busy.set(null); saveBlob(b, names[kind]); }, error: this.fail });
  }

  saveInfo(): void {
    const f = this.info;
    const agenda = f.agenda.split('\n').map(x => x.trim()).filter(Boolean);
    if (!f.title.trim() || !f.firstAt || !f.firstPlace.trim() || !agenda.length) { this.toast.error('Başlık, 1. toplantı tarihi, yeri ve gündem zorunludur.'); return; }
    this.saving.set(true);
    this.api.updateMeeting(this.id, {
      kind: f.kind, title: f.title.trim(), firstAt: fromLocalInput(f.firstAt)!, firstPlace: f.firstPlace.trim(), secondAt: fromLocalInput(f.secondAt),
      secondPlace: f.secondPlace.trim() || null, callText: f.callText.trim() || null, agenda
    }).subscribe({ next: m => { this.saving.set(false); this.setMeeting(m); this.decisions.set(null); this.toast.success('Kaydedildi.'); }, error: this.fail });
  }

  async remove(): Promise<void> {
    const r = await this.confirm.ask({ title: 'Toplantı silinsin mi?', text: 'Taslak toplantı ve gündemi silinir.', confirmText: 'Sil', danger: true });
    if (!r.ok) return;
    this.api.deleteMeeting(this.id).subscribe({ next: () => { this.toast.success('Toplantı silindi.'); this.router.navigate(['/panel/yonetim/genel-kurul']); }, error: this.fail });
  }

  openSend(): void { this.send = { includeTenants: false, push: true, email: true, sms: false, onlyNew: this.recipients().length > 0 }; this.sendOpen.set(true); }

  sendCall(): void {
    this.saving.set(true);
    this.api.sendMeetingCall(this.id, this.send).subscribe({
      next: r => {
        this.saving.set(false); this.sendOpen.set(false);
        this.toast.success(`Çağrı gönderildi: ${r.app} uygulama, ${r.email} e-posta, ${r.sms} SMS` + (r.skipped ? `; ${r.skipped} kişiye ulaşılamadı (elden teslim edin)` : '') + '.');
        this.load(); this.loadCall();
      },
      error: this.fail
    });
  }

  saveDelivery(d: MeetingDeliveryRow): void {
    const h = this.hand[d.unitId];
    this.api.saveMeetingDelivery(this.id, { unitId: d.unitId, deliveredOn: h.on || null, receivedBy: h.by.trim() || null })
      .subscribe({ next: () => { this.toast.success(`${d.block} / ${d.unitNumber} kaydedildi.`); this.loadCall(); }, error: this.fail });
  }

  saveHeld(): void {
    this.api.setMeetingHeld(this.id, { session: this.held.session, chairName: this.held.chair.trim() || null, secretaryNames: this.held.secretaries.trim() || null })
      .subscribe({ next: m => { this.setMeeting(m); this.toast.success('Toplantı bilgileri kaydedildi.'); }, error: this.fail });
  }

  mark(r: MeetingAttendee, presence: Presence): void {
    this.api.setMeetingAttendance(this.id, [{ attendeeId: r.id, presence, proxyName: presence === Presence.ByProxy ? r.proxyName ?? null : null }])
      .subscribe({ next: a => { this.att.set(a); this.decisions.set(null); }, error: this.fail });
  }

  proxy(r: MeetingAttendee, name: string): void {
    this.api.setMeetingAttendance(this.id, [{ attendeeId: r.id, presence: Presence.ByProxy, proxyName: name.trim() || null }])
      .subscribe({ next: a => this.att.set(a), error: this.fail });
  }

  saveDecision(d: MeetingDecision): void {
    const f = this.forms[d.item.id];
    const marked = !!this.att()?.marked;
    const body = !f.voted
      ? { decisionText: f.text.trim() || null }
      : marked
        ? { decisionText: f.text.trim() || null, votes: this.present().map(r => ({ attendeeId: r.id, choice: f.votes[r.id] ?? VoteChoice.Yes })) }
        : { decisionText: f.text.trim() || null, yes: Number(f.yes) || 0, no: Number(f.no) || 0, abstain: Number(f.abstain) || 0 };
    this.busy.set(d.item.id);
    this.api.saveMeetingDecision(this.id, d.item.id, body).subscribe({
      next: ds => { this.busy.set(null); this.setDecisions(ds); this.toast.success(`${d.item.order}. madde kaydedildi.`); },
      error: this.fail
    });
  }

  async publish(): Promise<void> {
    const r = await this.confirm.ask({ title: 'Kararlar yayınlansın mı?', text: 'Kararlar ve oylama sonuçları Duyurular\'da sakinlere gösterilir; kişi adları yer almaz.', confirmText: 'Yayınla' });
    if (!r.ok) return;
    this.saving.set(true);
    this.api.publishMeeting(this.id).subscribe({ next: m => { this.saving.set(false); this.setMeeting(m); this.toast.success('Kararlar yayınlandı.'); }, error: this.fail });
  }

  skipText(reason: string): string { return reason === 'no-contact' ? 'İletişim istemiyor · elden verin' : reason === 'sms-limit' ? 'SMS hakkı bitti · elden verin' : 'Adres yok · elden verin'; }

  channelText(channels: string): string {
    const map: Record<string, string> = { app: 'Uygulama', email: 'E-posta', sms: 'SMS' };
    return channels.split(',').filter(Boolean).map(c => map[c] ?? c).join(', ') || '—';
  }

  protected readonly today = todayIso;
}
