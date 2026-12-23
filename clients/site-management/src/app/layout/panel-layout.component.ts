import { Component, DestroyRef, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { filter, map } from 'rxjs';
import { LucideDynamicIcon } from '@lucide/angular';
import { LiveService } from '../core/live.service';
import { PlanStatus, ROLE_LABEL } from '../core/models';
import { SessionService } from '../core/session.service';
import { ThemeService } from '../core/theme.service';
import { daysUntil, date } from '../core/format';
import { BrandComponent } from './brand.component';
import { NAV, NavItem } from './nav';

@Component({
  selector: 'app-panel-layout',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, LucideDynamicIcon, BrandComponent],
  styles: [`
    .nav-link { display:flex; align-items:center; gap:.75rem; padding:.6rem .75rem; border-radius:var(--r-md); color:var(--c-text-2); font-weight:600; font-size:.92rem; text-decoration:none; transition: background var(--d-fast) ease, color var(--d-fast) ease; min-height:44px; }
    .nav-link:hover { background: var(--c-surface-2); color: var(--c-text); text-decoration:none; }
    .nav-link.active { background: var(--accent-soft); color: var(--accent); }
    .nav-link svg { width:1.2rem; height:1.2rem; flex-shrink:0; }
    .nav-link .ico { color: var(--accent); }
    .badge { margin-left:auto; min-width:1.4rem; height:1.4rem; padding:0 .4rem; border-radius:999px; background:var(--c-danger); color:#fff; font-size:.72rem; font-weight:800; display:inline-grid; place-items:center; }
    .bottom a { flex:1; display:flex; flex-direction:column; align-items:center; gap:2px; padding:.45rem 0 .35rem; font-size:.7rem; font-weight:700; color:var(--c-text-3); text-decoration:none; min-height:56px; position:relative; }
    .bottom a.active { color: var(--c-brand); }
    .bottom a svg { width:1.4rem; height:1.4rem; }
    .bell-dot { position:absolute; top:2px; right:calc(50% - 1.1rem); min-width:1.05rem; height:1.05rem; border-radius:999px; background:var(--c-danger); color:#fff; font-size:.62rem; font-weight:800; display:grid; place-items:center; padding:0 .25rem; }
  `],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="min-h-dvh lg:grid lg:grid-cols-[17.5rem_1fr]">
      <!-- Sidebar (desktop) / drawer (mobile) -->
      @if (drawer()) { <div class="fixed inset-0 z-40 bg-slate-900/50 lg:hidden" (click)="drawer.set(false)" style="animation: page-in var(--d-base) both"></div> }
      <aside class="fixed lg:sticky top-0 z-50 h-dvh w-[17.5rem] flex flex-col border-r transition-transform lg:translate-x-0"
             [class.-translate-x-full]="!drawer()" style="background:var(--c-surface);border-color:var(--c-border);transition-duration:var(--d-base)">
        <div class="px-5 pt-5 pb-3 flex items-center justify-between">
          <app-brand link="/panel" />
          <button class="btn btn-ghost btn-icon btn-sm lg:hidden" (click)="drawer.set(false)" aria-label="Menüyü kapat"><svg lucideIcon="x"></svg></button>
        </div>

        @if (session.properties().length > 0) {
          <div class="px-4 pb-2">
            <label class="sr-only" for="site-switch">Site</label>
            <div class="relative">
              <select id="site-switch" class="select pr-9 font-semibold" [value]="session.propertyId()" (change)="switchSite($any($event.target).value)">
                @for (p of session.properties(); track p.id) { <option [value]="p.id">{{ p.name }}</option> }
              </select>
            </div>
            <p class="text-xs muted mt-1.5 px-1">{{ roleText() }}</p>
          </div>
        }

        <nav class="flex-1 overflow-y-auto px-3 py-2 flex flex-col gap-4" aria-label="Ana menü">
          @for (g of groups(); track g.title) {
            <div [attr.role]="g.title ? 'group' : null" [attr.aria-label]="g.title || null">
              @if (g.title) { <p class="px-3 pb-1.5 text-[0.7rem] font-extrabold uppercase tracking-wider muted" aria-hidden="true">{{ g.title }}</p> }
              <div class="flex flex-col gap-0.5">
                @for (i of g.items; track i.link) {
                  <a class="nav-link" [class]="i.module" [routerLink]="i.link" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: !!i.exact }" (click)="drawer.set(false)">
                    <svg class="ico" [lucideIcon]="i.icon"></svg><span>{{ i.label }}</span>
                    @if (i.badge === 'notices' && live.pendingNotices() > 0) { <span class="badge">{{ live.pendingNotices() }}</span> }
                  </a>
                }
              </div>
            </div>
          }
        </nav>

        <div class="p-3 border-t" style="border-color:var(--c-border)">
          <a class="nav-link m-member" routerLink="/panel/profil" routerLinkActive="active" (click)="drawer.set(false)">
            <span class="inline-grid place-items-center size-8 rounded-full font-extrabold text-sm" style="background:var(--c-brand-soft);color:var(--c-brand-strong)">{{ initials() }}</span>
            <span class="min-w-0 flex-1"><span class="block truncate">{{ session.profile()?.fullName }}</span><span class="block text-xs muted truncate font-medium">{{ session.profile()?.email }}</span></span>
          </a>
          <button class="nav-link w-full border-0 bg-transparent cursor-pointer" (click)="session.logout()"><svg lucideIcon="log-out"></svg><span>Çıkış yap</span></button>
        </div>
      </aside>

      <div class="min-w-0 flex flex-col min-h-dvh">
        <!-- Top bar -->
        <header class="sticky top-0 z-30 backdrop-blur-md border-b no-print" style="background:color-mix(in srgb, var(--c-page) 82%, transparent);border-color:var(--c-border)">
          <div class="h-16 px-3 md:px-6 flex items-center gap-2">
            <button class="btn btn-ghost btn-icon lg:hidden" (click)="drawer.set(true)" aria-label="Menüyü aç"><svg lucideIcon="menu"></svg></button>
            <div class="lg:hidden"><app-brand link="/panel" [compact]="true" /></div>
            <div class="hidden lg:block min-w-0">
              <p class="font-display font-bold truncate">{{ session.property()?.name ?? 'OnAl Site Takip' }}</p>
              @if (session.property(); as p) { <p class="text-xs muted">{{ p.city || '' }}{{ p.district ? ' / ' + p.district : '' }} · {{ p.unitCount }} daire</p> }
            </div>
            <span class="spacer"></span>
            @if (planChip(); as c) { <a routerLink="/panel/yonetim/ayarlar" [queryParams]="{ sekme: 'plan' }" class="chip hidden sm:inline-flex" [class]="c.cls">{{ c.text }}</a> }
            <button class="btn btn-ghost btn-icon" (click)="theme.toggle()" [attr.aria-label]="theme.mode() === 'dark' ? 'Açık temaya geç' : 'Koyu temaya geç'">
              <svg [lucideIcon]="theme.mode() === 'dark' ? 'sun' : 'moon'"></svg>
            </button>
            <a class="btn btn-ghost btn-icon relative" routerLink="/panel/bildirimler" aria-label="Bildirimler">
              <svg lucideIcon="bell"></svg>
              @if (unread() > 0) { <span class="bell-dot" style="right:4px;top:6px">{{ unread() > 99 ? '99+' : unread() }}</span> }
            </a>
          </div>
        </header>

        @if (planBanner(); as b) {
          <div class="px-3 md:px-6 pt-4 no-print">
            <div class="alert" [class.alert-danger]="b.danger" [class.alert-warning]="!b.danger">
              <svg lucideIcon="hourglass"></svg>
              <div class="flex-1"><strong>{{ b.title }}</strong> {{ b.text }}</div>
              @if (session.isManager()) { <a class="btn btn-sm btn-secondary" routerLink="/panel/yonetim/ayarlar" [queryParams]="{ sekme: 'plan' }">Planı gör</a> }
            </div>
          </div>
        }

        <main class="flex-1 px-3 md:px-6 py-5 md:py-7 pb-28 lg:pb-10 w-full max-w-[1280px] mx-auto" id="main">
          <router-outlet />
        </main>
      </div>
    </div>

    <!-- Bottom navigation (phones) -->
    <nav class="bottom lg:hidden fixed bottom-0 inset-x-0 z-30 border-t flex no-print" aria-label="Kısa menü"
         style="background:var(--c-surface);border-color:var(--c-border);padding-bottom:env(safe-area-inset-bottom)">
      @for (i of bottom(); track i.link) {
        <a [routerLink]="i.link" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: !!i.exact }">
          <svg [lucideIcon]="i.icon"></svg><span>{{ i.short ?? i.label }}</span>
          @if (i.link === '/panel/bildirimler' && unread() > 0) { <span class="bell-dot">{{ unread() > 9 ? '9+' : unread() }}</span> }
          @if (i.badge === 'notices' && live.pendingNotices() > 0) { <span class="bell-dot">{{ live.pendingNotices() }}</span> }
        </a>
      }
      <a href="javascript:void(0)" (click)="drawer.set(true)"><svg lucideIcon="ellipsis"></svg><span>Menü</span></a>
    </nav>
  `
})
export class PanelLayoutComponent {
  readonly session = inject(SessionService);
  readonly theme = inject(ThemeService);
  readonly live = inject(LiveService);
  private readonly router = inject(Router);
  readonly drawer = signal(false);

  readonly unread = computed(() => this.live.inbox()?.unreadCount ?? 0);
  readonly initials = computed(() => (this.session.profile()?.fullName ?? '?').split(' ').filter(Boolean).slice(0, 2).map(s => s[0]).join('').toLocaleUpperCase('tr'));
  readonly roleText = computed(() => this.session.roles().map(r => ROLE_LABEL[r]).join(' · ') || (this.session.isAdmin() ? 'Sistem yöneticisi' : ''));

  private readonly url = toSignal(this.router.events.pipe(filter(e => e instanceof NavigationEnd), map(e => (e as NavigationEnd).urlAfterRedirects)), { initialValue: this.router.url });

  readonly groups = computed(() => {
    const auditorOnly = this.session.isAuditorOnly();
    return NAV.map(g => ({
      title: g.title,
      items: g.items.filter(i => this.session.property() && (!i.roles || this.session.has(...i.roles)) && (!auditorOnly || i.link === '/panel' || i.link === '/panel/raporlar' || i.link === '/panel/yonetim/genel-kurul'))
    })).filter(g => g.items.length > 0);
  });

  readonly bottom = computed<NavItem[]>(() => {
    const all = this.groups().flatMap(g => g.items);
    const pick = (links: string[]) => links.map(l => all.find(i => i.link === l)).filter((i): i is NavItem => !!i);
    const bell: NavItem = { label: 'Bildirim', icon: 'bell', link: '/panel/bildirimler', module: 'm-notice' };
    // 15.12.2026: collecting is the manager's daily work, so Tahsilat is one tap away (as in the app); the bell stays in the top bar.
    if (this.session.isManager() || this.session.has(2)) return pick(['/panel', '/panel/yonetim/borclandirma', '/panel/yonetim/tahsilat', '/panel/yonetim/odeme-bildirimleri']);
    if (this.session.isResident()) return [...pick(['/panel', '/panel/odemeler', '/panel/duyurular']), bell];
    return [...pick(['/panel', '/panel/raporlar', '/panel/talepler']), bell];
  });

  readonly planChip = computed(() => {
    const p = this.session.plan();
    if (!p || !this.session.isOversight()) return null;
    if (p.status === PlanStatus.Trial) return { text: `Deneme · ${Math.max(0, daysUntil((p.endsAtUtc ?? '').slice(0, 10)))} gün`, cls: 'chip-info' };
    if (p.status === PlanStatus.Expired) return { text: 'Abonelik bitti', cls: 'chip-danger' };
    if (p.status === PlanStatus.Active && p.planName) return { text: p.planName, cls: 'chip-brand' };
    return null;
  });

  readonly planBanner = computed(() => {
    const p = this.session.plan();
    if (!p || !this.session.isOversight()) return null;
    if (p.status === PlanStatus.Expired)
      return { danger: true, title: 'Aboneliğinizin süresi doldu.', text: 'Site salt okunur: sakinler ödeme yapmaya devam eder, yönetim değişiklik yapamaz.' };
    const days = p.endsAtUtc ? daysUntil(p.endsAtUtc.slice(0, 10)) : 99;
    if (days <= 7 && (p.status === PlanStatus.Trial || p.status === PlanStatus.Active))
      return { danger: false, title: p.status === PlanStatus.Trial ? 'Deneme süreniz bitiyor.' : 'Aboneliğiniz bitiyor.', text: `${date(p.endsAtUtc)} tarihinde sona eriyor.` };
    return null;
  });

  constructor() {
    this.live.start(inject(DestroyRef));
    void this.url;
  }

  switchSite(id: string): void {
    this.session.select(id);
    this.drawer.set(false);
    this.router.navigateByUrl('/panel');
  }
}
