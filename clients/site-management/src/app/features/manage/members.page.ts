import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { Invitation, JoinRequest, Member, ROLE_LABEL, Structure } from '../../core/models';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { ConfirmService } from '../../ui/confirm.service';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { AgoPipe, TrDatePipe } from '../../ui/pipes';

@Component({
  selector: 'app-members',
  imports: [FormsModule, LucideDynamicIcon, PageHeaderComponent, TrDatePipe, AgoPipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page">
      <app-page-header title="Üyeler ve davetler" subtitle="Yönetim kurulu, denetçiler, personel ve sakinler" icon="users" module="m-member" />

      <div class="grid gap-4 lg:grid-cols-[1fr_22rem]">
        <div class="stack">
          @if (requests().length > 0) {
            <div class="card card-pad stack m-notice">
              <div class="row"><span class="icon-tile"><svg lucideIcon="door-open"></svg></span><h2 class="flex-1">Katılım istekleri</h2><span class="chip chip-danger">{{ requests().length }}</span></div>
              @for (r of requests(); track r.id) {
                <div class="row p-3 rounded-[var(--r-md)]" style="background:var(--c-surface-2)">
                  <div class="flex-1 min-w-48"><p class="font-bold">{{ r.fullName }} <span class="chip ml-1">{{ role(r.requestedRole) }}</span></p>
                    <p class="text-sm muted">{{ r.blockName }} {{ r.unitNumber }} · {{ r.email }} {{ r.phoneNumber }} · {{ r.createdAtUtc | ago }}</p>@if (r.note) { <p class="text-sm">“{{ r.note }}”</p> }</div>
                  <select class="select !w-40" [(ngModel)]="assign[r.id]" aria-label="Daire">@for (u of units(); track u.id) { <option [value]="u.id">{{ u.blockName }} / {{ u.unitNumber }}</option> }</select>
                  <button class="btn btn-ghost btn-sm" (click)="review(r, false)">Reddet</button>
                  <button class="btn btn-primary btn-sm" (click)="review(r, true)"><svg lucideIcon="check"></svg>Onayla</button>
                </div>
              }
            </div>
          }

          <div class="table-wrap">
            <table class="table">
              <thead><tr><th>Ad</th><th>Rol</th><th>İletişim</th><th>Katılım</th><th></th></tr></thead>
              <tbody>
                @for (m of members(); track m.membershipId) {
                  <tr><td class="font-semibold">{{ m.fullName }}</td><td><span class="chip" [class.chip-brand]="m.role === 1">{{ role(m.role) }}</span></td>
                    <td class="text-sm">{{ m.email }}<br><span class="muted">{{ m.phoneNumber }}</span></td><td class="text-sm">{{ m.createdAtUtc | trDate }}</td>
                    <td class="right">@if (m.identityUserId !== me()) { <button class="btn btn-ghost btn-sm" (click)="remove(m)" aria-label="Üyeliği kaldır"><svg lucideIcon="trash"></svg></button> }</td></tr>
                }
              </tbody>
            </table>
          </div>

          @if (invitations().length > 0) {
            <div class="card overflow-hidden">
              <div class="px-5 pt-4 pb-2"><h3>Bekleyen davetler</h3></div>
              <div class="list">@for (i of invitations(); track i.id) {
                <div class="list-item"><span class="icon-tile m-member" style="width:2.25rem;height:2.25rem"><svg lucideIcon="mail"></svg></span>
                  <div class="flex-1"><p class="font-semibold">{{ i.email }}</p><p class="text-xs muted">{{ role(i.role) }} · {{ i.expiresAtUtc | trDate }} tarihine kadar</p></div></div>
              }</div>
            </div>
          }
        </div>

        <div class="card card-pad stack self-start m-member">
          <span class="icon-tile"><svg lucideIcon="user-plus"></svg></span>
          <h2>Davet gönder</h2>
          <p class="text-sm muted">Davet bağlantısı e-postayla gider; kişi hesabını açınca bu siteye bu rolle katılır.</p>
          <div class="field"><label for="ie">E-posta</label><input id="ie" class="input" type="email" [(ngModel)]="email" /></div>
          <div class="field"><label for="ir">Rol</label><select id="ir" class="select" [(ngModel)]="inviteRole">@for (r of roles; track r) { <option [ngValue]="r">{{ role(r) }}</option> }</select></div>
          @if (inviteRole === 4 || inviteRole === 5) {
            <div class="field"><label for="iu">Daire</label><select id="iu" class="select" [(ngModel)]="unitId"><option value="">Seçin</option>@for (u of units(); track u.id) { <option [value]="u.id">{{ u.blockName }} / {{ u.unitNumber }}</option> }</select></div>
          }
          <div class="field"><label for="iv">Geçerlilik</label><select id="iv" class="select" [(ngModel)]="days"><option [ngValue]="7">7 gün</option><option [ngValue]="14">14 gün</option><option [ngValue]="30">30 gün</option></select></div>
          <button class="btn btn-primary" (click)="invite()" [disabled]="busy() || !email.includes('@') || ((inviteRole === 4 || inviteRole === 5) && !unitId)"><svg lucideIcon="send"></svg>Davet gönder</button>
          <div class="divider"></div>
          <p class="text-sm"><strong>Katılım kodu:</strong> sakinler uygulamada "Siteme katılıyorum" deyip bu kodla istek gönderebilir.</p>
          <p class="font-mono text-lg font-extrabold tracking-wider" style="color:var(--c-brand)">{{ joinCode() ?? '—' }}</p>
        </div>
      </div>
    </div>
  `
})
export class MembersPage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  readonly daire = input<string>();
  readonly roles = [4, 5, 2, 3, 6, 1];
  readonly members = signal<Member[]>([]);
  readonly invitations = signal<Invitation[]>([]);
  readonly requests = signal<JoinRequest[]>([]);
  readonly structure = signal<Structure | null>(null);
  readonly joinCode = signal<string | null>(null);
  readonly busy = signal(false);
  readonly units = computed(() => (this.structure()?.blocks ?? []).flatMap(b => b.units));
  readonly me = computed(() => this.session.profile()?.identityUserId);
  assign: Record<string, string> = {};
  email = ''; inviteRole = 4; unitId = ''; days = 14;

  constructor() {
    effect(() => { if (this.daire()) { this.unitId = this.daire()!; } });
    effect(() => { if (this.session.propertyId()) this.load(); });
  }

  load(): void {
    this.api.members().subscribe(m => { this.members.set(m.members); this.invitations.set(m.pendingInvitations.filter(i => !i.isAccepted && !i.isRevoked)); });
    this.api.structure().subscribe(s => { this.structure.set(s); this.matchRequests(); });
    this.api.joinRequests().subscribe(r => { this.requests.set(r.filter(x => x.status === 1)); this.matchRequests(); });
    this.api.onboardingState().subscribe({ next: s => this.joinCode.set(s.activeMemberships.find(m => m.propertyId === this.session.propertyId())?.joinCode ?? null), error: () => {} });
  }

  private matchRequests(): void {
    for (const r of this.requests()) {
      if (this.assign[r.id]) continue;
      const hit = r.unitId ?? this.units().find(u => u.unitNumber.toLocaleLowerCase('tr') === r.unitNumber.toLocaleLowerCase('tr')
        && (!r.blockName || u.blockName.toLocaleLowerCase('tr') === r.blockName.toLocaleLowerCase('tr')))?.id;
      if (hit) this.assign[r.id] = hit;
    }
  }

  role(r: number): string { return ROLE_LABEL[r]; }

  invite(): void {
    this.busy.set(true);
    this.api.invite({ email: this.email.trim(), role: this.inviteRole, unitId: this.unitId || null, validDays: this.days }).subscribe({
      next: () => { this.busy.set(false); this.toast.success('Davet e-postası gönderildi.'); this.email = ''; this.load(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }

  async review(r: JoinRequest, approve: boolean): Promise<void> {
    let reason: string | null = null;
    if (!approve) { const x = await this.confirm.ask({ title: 'İstek reddedilsin mi?', reasonLabel: 'Gerekçe', danger: true, confirmText: 'Reddet' }); if (!x.ok) return; reason = x.reason; }
    else if (!this.assign[r.id]) { this.toast.error('Önce daireyi seçin.'); return; }
    this.api.reviewJoinRequest(r.id, approve, approve ? this.assign[r.id] : null, reason).subscribe({
      next: () => { this.toast.success(approve ? 'Katılım onaylandı.' : 'İstek reddedildi.'); this.load(); }, error: e => this.toast.error(errorText(e))
    });
  }

  async remove(m: Member): Promise<void> {
    const x = await this.confirm.ask({ title: `${m.fullName} siteden çıkarılsın mı?`, text: 'Kişi bu siteyi göremez; geçmiş kayıtları silinmez.', danger: true, confirmText: 'Çıkar' });
    if (!x.ok) return;
    this.api.removeMember(m.membershipId).subscribe({ next: () => { this.toast.success('Üyelik kaldırıldı.'); this.load(); }, error: e => this.toast.error(errorText(e)) });
  }
}
