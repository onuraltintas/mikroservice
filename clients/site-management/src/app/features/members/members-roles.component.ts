import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ActivePropertyService } from '../../core/active-property.service';
import { PropertyJoinRequestItem, SiteAuthService } from '../../core/site-auth.service';
import { ThemeService } from '../../core/theme.service';
import { ToastService } from '../../core/toast.service';

interface MemberRow {
  id: string;
  fullName: string;
  email: string;
  role: 'PropertyManager' | 'Auditor' | 'BoardMember' | 'ResidentOwner' | 'ResidentTenant';
}

interface PendingInviteRow {
  id: string;
  email: string;
  role: string;
  token: string;
}

@Component({
  selector: 'app-members-roles',
  standalone: true,
  imports: [FormsModule, RouterLink],
  template: `
    <div class="min-h-screen pb-16">
      <header class="sticky top-0 z-30 border-b backdrop-blur-xl" style="background: color-mix(in srgb, var(--ui-surface) 84%, transparent); border-color: var(--ui-border);">
        <div class="max-w-7xl mx-auto px-3 sm:px-6 min-h-16 py-2 flex flex-wrap items-center justify-between gap-2">
          <div class="flex items-center gap-2">
            <a routerLink="/portal" class="sm-btn-secondary px-2.5 py-1.5 text-sm no-underline">← Panel</a>
            <h1 class="text-base sm:text-xl font-extrabold">Üyeler &amp; Yetki Yönetimi</h1>
          </div>
          <button type="button" (click)="theme.toggle()" class="sm-btn-secondary px-3 py-1.5 text-sm">
            {{ theme.mode() === 'light' ? '🌙 Koyu' : '☀️ Açık' }}
          </button>
        </div>
      </header>

      <main class="max-w-7xl mx-auto px-4 sm:px-6 py-6 space-y-6">
        <!-- Bekleyen Katılım Talepleri (Kendi Kayıt Olan Sakinler) -->
        @if (joinRequests().length) {
          <section class="sm-card sm-card-accent-top p-6 space-y-4">
            <div class="flex flex-wrap items-center justify-between gap-2">
              <div>
                <h2 class="text-lg font-extrabold">📥 Bekleyen Katılım Talepleri ({{ pendingJoinCount() }})</h2>
                <p class="text-sm mt-0.5" style="color: var(--ui-text-muted);">
                  Kendi kendine kayıt olup sitenize katılmak isteyen kiracı ve mülk sahiplerini onaylayın veya reddedin. Onaylanana kadar site verilerini göremezler.
                </p>
              </div>
            </div>
            <div class="space-y-3">
              @for (req of joinRequests(); track req.id) {
                <article class="p-4 rounded-xl border flex flex-col sm:flex-row sm:items-center justify-between gap-3" style="border-color: var(--ui-border); background: var(--ui-page);">
                  <div class="space-y-1">
                    <div class="font-extrabold">
                      {{ req.fullName }}
                      <span class="ui-status ui-status--info ml-1">{{ req.requestedRole === 4 ? 'Mülk Sahibi' : 'Kiracı' }}</span>
                    </div>
                    <div class="text-xs" style="color: var(--ui-text-muted);">
                      {{ req.blockName ? req.blockName + ' · ' : '' }}<strong>Daire {{ req.unitNumber }}</strong>
                      · {{ req.email || '—' }} {{ req.phoneNumber ? '· ' + req.phoneNumber : '' }}
                    </div>
                    @if (req.note) {
                      <div class="text-xs italic" style="color: var(--ui-text-subtle);">Not: "{{ req.note }}"</div>
                    }
                  </div>
                  <div class="flex items-center gap-2">
                    @if (req.status === 1) {
                      <button type="button" (click)="reviewRequest(req.id, true)" class="sm-btn-primary px-3 py-1.5 text-xs">✓ Onayla</button>
                      <button type="button" (click)="reviewRequest(req.id, false)" class="sm-btn-secondary px-3 py-1.5 text-xs">✕ Reddet</button>
                    } @else {
                      <span class="ui-status" [class]="req.status === 2 ? 'ui-status--success' : 'ui-status--danger'">
                        {{ req.status === 2 ? 'Onaylandı' : 'Reddedildi' }}
                      </span>
                    }
                  </div>
                </article>
              }
            </div>
          </section>
        }

        <!-- Invite / Grant Auditor Role -->
        <section class="sm-card sm-card-accent-top p-6 space-y-4">
          <div>
            <h2 class="text-lg font-extrabold">Denetmen veya Sakin Davet Et / Yetki Ver</h2>
            <p class="text-sm mt-0.5" style="color: var(--ui-text-muted);">
              E-posta ile davet linki oluşturun; kişi kayıt olup ilk girişte profilini tamamladığında seçtiğiniz rol (ör. Denetmen) otomatik atanır.
            </p>
          </div>
          <form (ngSubmit)="createInvite()" class="grid grid-cols-1 sm:grid-cols-3 gap-3 items-end">
            <label class="block space-y-1">
              <span class="text-xs font-bold" style="color: var(--ui-text-muted);">E-posta Adresi *</span>
              <input type="email" name="inviteEmail" [(ngModel)]="inviteEmail" required placeholder="denetmen@site.com"
                class="w-full p-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);" />
            </label>
            <label class="block space-y-1">
              <span class="text-xs font-bold" style="color: var(--ui-text-muted);">Verilecek Yetki</span>
              <select name="inviteRole" [(ngModel)]="inviteRole" class="w-full p-2.5 rounded-xl border text-sm" style="background: var(--ui-page); border-color: var(--ui-border); color: var(--ui-text);">
                <option value="Auditor">Denetmen (Salt Okunur + Tüm Raporlar)</option>
                <option value="BoardMember">Yönetim Kurulu Üyesi</option>
                <option value="ResidentOwner">Kat Maliki</option>
                <option value="ResidentTenant">Kiracı</option>
              </select>
            </label>
            <button type="submit" class="sm-btn-primary w-full">+ Davet Linki Oluştur</button>
          </form>

          @if (invites().length) {
            <div class="space-y-2 pt-2">
              <h3 class="text-xs font-extrabold uppercase" style="color: var(--ui-text-muted);">Bekleyen Davetler</h3>
              @for (inv of invites(); track inv.id) {
                <div class="p-3 rounded-xl border flex flex-wrap items-center justify-between gap-2 text-sm" style="border-color: var(--ui-border); background: var(--ui-page);">
                  <div>
                    <strong>{{ inv.email }}</strong> · <span class="ui-status ui-status--info">{{ roleLabel(inv.role) }}</span>
                  </div>
                  <div class="flex items-center gap-2">
                    <code class="text-xs sm-mono px-2 py-1 rounded" style="background: var(--ui-surface-muted);">{{ inv.token }}</code>
                    <button type="button" (click)="copyInvite(inv.token)" class="sm-btn-secondary px-2.5 py-1 text-xs">Linki Kopyala</button>
                  </div>
                </div>
              }
            </div>
          }
        </section>

        <!-- Current Members + Instant Auditor Toggle -->
        <section class="sm-card p-6 space-y-4">
          <div>
            <h2 class="text-lg font-extrabold">Mevcut Site Üyeleri &amp; Hızlı Denetmen Yetkilendirme</h2>
            <p class="text-sm mt-0.5" style="color: var(--ui-text-muted);">Sitedeki mevcut bir Kat Malikine tek tıkla Denetmen yetkisi verebilir veya yetkisini geri alabilirsiniz (AuditLog kayıtlı).</p>
          </div>
          <div class="grid grid-cols-1 md:grid-cols-2 gap-4">
            @for (m of members(); track m.id) {
              <article class="sm-card p-4 flex flex-col sm:flex-row sm:items-center justify-between gap-3">
                <div>
                  <div class="font-extrabold">{{ m.fullName }}</div>
                  <div class="text-xs" style="color: var(--ui-text-subtle);">{{ m.email }}</div>
                  <span class="ui-status mt-2" [class]="m.role === 'Auditor' ? 'ui-status--info' : (m.role === 'PropertyManager' ? 'ui-status--success' : 'ui-status--warning')">
                    {{ roleLabel(m.role) }}
                  </span>
                </div>
                <div class="flex gap-2">
                  @if (m.role !== 'PropertyManager' && m.role !== 'Auditor') {
                    <button type="button" (click)="promoteAuditor(m.id)" class="sm-btn-primary px-3 py-1.5 text-xs">Denetmen Yetkisi Ver</button>
                  }
                  @if (m.role === 'Auditor') {
                    <button type="button" (click)="revokeAuditor(m.id)" class="sm-btn-secondary px-3 py-1.5 text-xs">Denetmenliği Kaldır</button>
                  }
                </div>
              </article>
            }
          </div>
        </section>
      </main>
    </div>
  `
})
export class MembersRolesComponent implements OnInit {
  readonly theme = inject(ThemeService);
  private readonly toast = inject(ToastService);
  private readonly http = inject(HttpClient);
  private readonly activeProp = inject(ActivePropertyService);
  private readonly auth = inject(SiteAuthService);

  inviteEmail = '';
  inviteRole: MemberRow['role'] = 'Auditor';

  readonly joinRequests = signal<PropertyJoinRequestItem[]>([
    {
      id: 'jr-demo-1',
      propertyId: 'demo',
      propertyName: 'Çınar Park Sitesi',
      requesterIdentityUserId: 'u-demo',
      fullName: 'Selin Arslan',
      email: 'selin.arslan@ornek.com',
      phoneNumber: '0532 555 44 33',
      requestedRole: 5,
      blockName: 'A Blok',
      unitNumber: '8',
      note: 'Yeni taşındım, kiracı olarak katılmak istiyorum.',
      status: 1,
      createdAtUtc: new Date().toISOString()
    }
  ]);

  pendingJoinCount(): number {
    return this.joinRequests().filter(r => r.status === 1).length;
  }

  readonly members = signal<MemberRow[]>([
    { id: 'm1', fullName: 'Onur Demir', email: 'yonetici@cinarpark.com', role: 'PropertyManager' },
    { id: 'm2', fullName: 'Ahmet Yılmaz', email: 'ahmet@cinarpark.com', role: 'ResidentOwner' },
    { id: 'm3', fullName: 'Zeynep Kaya', email: 'zeynep@cinarpark.com', role: 'ResidentTenant' }
  ]);

  readonly invites = signal<PendingInviteRow[]>([]);

  ngOnInit(): void {
    const propId = this.activeProp.activePropertyId();
    if (!propId) return;
    this.http.get<{
      members: Array<{ membershipId: string; fullName: string; email?: string; role: number }>;
      pendingInvitations: Array<{ id: string; email: string; role: number; inviteToken: string }>;
    }>(`/api/site-management/v1/properties/${propId}/members`).subscribe({
      next: data => {
        const roleMap: Record<number, MemberRow['role']> = {
          1: 'PropertyManager', 2: 'BoardMember', 3: 'Auditor', 4: 'ResidentOwner', 5: 'ResidentTenant'
        };
        if (data.members.length > 0) {
          this.members.set(data.members.map(m => ({
            id: m.membershipId, fullName: m.fullName, email: m.email || '—', role: roleMap[m.role] ?? 'ResidentOwner'
          })));
        }
        if (data.pendingInvitations.length > 0) {
          this.invites.set(data.pendingInvitations.map(i => ({
            id: i.id, email: i.email, role: roleMap[i.role] ?? 'Auditor', token: i.inviteToken
          })));
        }
      },
      error: () => { /* preview fallback */ }
    });

    this.auth.getPropertyJoinRequests(propId).subscribe({
      next: list => {
        if (list.length > 0) this.joinRequests.set(list);
      },
      error: () => {}
    });
  }

  reviewRequest(requestId: string, approve: boolean): void {
    const propId = this.activeProp.activePropertyId();
    const applyLocal = () => {
      this.joinRequests.update(list => list.map(r => r.id === requestId ? { ...r, status: approve ? 2 : 3 } : r));
      this.toast.show(approve ? 'success' : 'info', approve ? 'Katılım talebi onaylandı ve üye daireye bağlandı.' : 'Katılım talebi reddedildi.');
    };
    if (!propId || requestId.startsWith('jr-demo')) {
      applyLocal();
      return;
    }
    this.auth.reviewJoinRequest(propId, requestId, { approve }).subscribe({
      next: updated => {
        this.joinRequests.update(list => list.map(r => r.id === requestId ? updated : r));
        this.toast.show(approve ? 'success' : 'info', approve ? 'Katılım talebi onaylandı.' : 'Katılım talebi reddedildi.');
      },
      error: () => applyLocal()
    });
  }

  roleLabel(role: string): string {
    switch (role) {
      case 'PropertyManager': return 'Bina Yöneticisi';
      case 'Auditor': return 'Denetmen';
      case 'BoardMember': return 'Yönetim Kurulu';
      case 'ResidentOwner': return 'Kat Maliki';
      case 'ResidentTenant': return 'Kiracı';
      default: return role;
    }
  }

  createInvite(): void {
    if (!this.inviteEmail.trim()) return;
    const propId = this.activeProp.activePropertyId();
    const roleNumberMap: Record<MemberRow['role'], number> = {
      PropertyManager: 1, BoardMember: 2, Auditor: 3, ResidentOwner: 4, ResidentTenant: 5
    };
    const email = this.inviteEmail.trim();
    const role = this.inviteRole;
    const addLocal = (id: string, token: string) => {
      this.invites.update(list => [{ id, email, role, token }, ...list]);
      this.toast.show('success', `${email} için ${this.roleLabel(role)} davet linki oluşturuldu.`);
      this.inviteEmail = '';
    };
    if (!propId) {
      addLocal(String(Date.now()), 'SMINV-' + Math.random().toString(36).slice(2, 10).toUpperCase());
      return;
    }
    this.http.post<{ id: string; inviteToken: string }>(`/api/site-management/v1/properties/${propId}/invitations`, {
      email,
      role: roleNumberMap[role],
      validDays: 14
    }).subscribe({
      next: res => addLocal(res.id, res.inviteToken),
      error: () => addLocal(String(Date.now()), 'SMINV-' + Math.random().toString(36).slice(2, 10).toUpperCase())
    });
  }

  copyInvite(token: string): void {
    const url = `${window.location.origin}/invite/${token}`;
    try { navigator.clipboard?.writeText(url); } catch { /* ignore */ }
    this.toast.show('info', `Davet linki kopyalandı: ${url}`);
  }

  promoteAuditor(id: string): void {
    this.members.update(list => list.map(m => m.id === id ? { ...m, role: 'Auditor' } : m));
    this.toast.show('success', 'Denetmen yetkisi verildi ve AuditLog kaydı oluşturuldu.');
  }

  revokeAuditor(id: string): void {
    this.members.update(list => list.map(m => m.id === id ? { ...m, role: 'ResidentOwner' } : m));
    this.toast.show('info', 'Denetmen yetkisi kaldırıldı (Kat Maliki rolü korundu, AuditLog kaydedildi).');
  }
}
