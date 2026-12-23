import { Component, DestroyRef, HostListener, computed, effect, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { filter } from 'rxjs';
import { AccountApi } from './account-api';
import { TutorApi } from './tutor-api';
import { LearningSession } from './session';
import { ThemeService } from './theme';
import { SiteAnalyticsService } from '../../../../src/app/core/services/site-analytics.service';
import { CookieConsentComponent } from '../../../../src/app/shared/components/cookie-consent.component';

interface NavItem { label: string; link: string; icon: string; tone: string; exact?: boolean; badge?: () => number }

/** Inline stroke icons (24×24), drawn with currentColor. */
export const ICONS: Record<string, string> = {
  home: 'M3 10.5 12 3l9 7.5V20a1 1 0 0 1-1 1h-5v-6H9v6H4a1 1 0 0 1-1-1z',
  book: 'M4 19.5V5a2 2 0 0 1 2-2h14v16H6a2 2 0 0 0-2 2zM8 7h8',
  task: 'M9 3h6v3H9zM6 5h12v16H6zM9 13l2 2 4-4',
  chart: 'M4 20V10M10 20V4M16 20v-7M22 20H2',
  star: 'M12 3l2.7 5.6 6.1.9-4.4 4.3 1 6.1L12 17l-5.4 2.9 1-6.1L3.2 9.5l6.1-.9z',
  chat: 'M21 12a8 8 0 0 1-11.6 7.1L4 20l1-4.6A8 8 0 1 1 21 12z',
  users: 'M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM22 21v-2a4 4 0 0 0-3-3.9M16 3.1a4 4 0 0 1 0 7.8',
  box: 'M21 8 12 3 3 8v8l9 5 9-5zM3 8l9 5 9-5M12 13v8',
  user: 'M20 21a8 8 0 0 0-16 0M12 13a5 5 0 1 0 0-10 5 5 0 0 0 0 10z',
  bell: 'M6 8a6 6 0 1 1 12 0c0 7 3 8 3 8H3s3-1 3-8M10.3 21a1.94 1.94 0 0 0 3.4 0',
  menu: 'M4 7h16M4 12h16M4 17h10',
  close: 'M6 6l12 12M18 6 6 18',
  moon: 'M21 12.8A9 9 0 1 1 11.2 3a7 7 0 0 0 9.8 9.8z',
  out: 'M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4M16 17l5-5-5-5M21 12H9'
};

/**
 * maxöğren's shell (11.12.2026 design, "maxöğren tasarım önerisi"): a dark indigo menu on the left; on a phone a top bar, a
 * drawer with the same menu and a tab bar with the four places a student goes most. Signed-out pages have their own frame.
 */
@Component({
  selector: 'mo-root', standalone: true, imports: [RouterOutlet, RouterLink, RouterLinkActive, CookieConsentComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `<a class="skip" href="#main">İçeriğe geç</a>
    @if (session.signedIn()) {
      <div class="shell">
        @if (drawer()) { <div class="scrim" aria-hidden="true" (click)="drawer.set(false)"></div> }
        <aside class="side" [class.open]="drawer()" id="mo-menu" aria-label="Ana menü">
          <div class="side-head">
            <a class="brand" routerLink="/" aria-label="maxöğren ana sayfa"><img src="brand/maxogren.svg" alt="" width="34" height="34"><strong>maxöğren</strong></a>
            <button type="button" class="icon-btn side-close" aria-label="Menüyü kapat" (click)="drawer.set(false)"><svg viewBox="0 0 24 24" aria-hidden="true"><path [attr.d]="icons['close']"/></svg></button>
          </div>
          <nav class="side-nav" aria-label="Çalışma">
            @for (n of nav(); track n.link) {
              <a class="nav-link" [routerLink]="n.link" routerLinkActive="active" ariaCurrentWhenActive="page" [routerLinkActiveOptions]="{ exact: !!n.exact }">
                <span class="tile" [attr.data-tone]="n.tone"><svg viewBox="0 0 24 24" aria-hidden="true"><path [attr.d]="icons[n.icon]"/></svg></span>
                <span class="nav-text">{{ n.label }}</span>
                @if (n.badge && n.badge()) { <span class="nav-badge" [attr.aria-label]="n.badge() + ' yeni'">{{ n.badge() }}</span> }
              </a>
            }
          </nav>
          <div class="side-rule"></div>
          <nav class="side-nav quiet" aria-label="Hesap">
            @for (n of account; track n.link) {
              <a class="nav-link" [routerLink]="n.link" routerLinkActive="active" ariaCurrentWhenActive="page">
                <span class="tile" [attr.data-tone]="n.tone"><svg viewBox="0 0 24 24" aria-hidden="true"><path [attr.d]="icons[n.icon]"/></svg></span><span class="nav-text">{{ n.label }}</span></a>
            }
          </nav>
          <div class="side-me">
            <span class="avatar" aria-hidden="true">{{ initial() }}</span>
            <span class="me-name">{{ session.name() || 'Profilim' }}</span>
            <div class="me-actions">
              <button type="button" (click)="theme.toggle()" [attr.aria-pressed]="theme.dark()">{{ theme.dark() ? 'Açık tema' : 'Koyu tema' }}</button>
              <button type="button" (click)="logout()">Çıkış</button>
            </div>
          </div>
        </aside>
        <div class="content">
          <header class="topbar">
            <button type="button" class="icon-btn" aria-label="Menüyü aç" aria-controls="mo-menu" [attr.aria-expanded]="drawer()" (click)="drawer.set(true)"><svg viewBox="0 0 24 24" aria-hidden="true"><path [attr.d]="icons['menu']"/></svg></button>
            <a class="brand" routerLink="/" aria-label="maxöğren ana sayfa"><img src="brand/maxogren.svg" alt="" width="30" height="30"><strong>maxöğren</strong></a>
            <span class="spacer"></span>
            <a class="bell" routerLink="/bildirimler" routerLinkActive="active" ariaCurrentWhenActive="page" [attr.aria-label]="bellLabel()">
              <svg viewBox="0 0 24 24" aria-hidden="true"><path [attr.d]="icons['bell']"/></svg>
              @if (account_.unread()) { <span class="count" aria-hidden="true">{{ account_.unread() > 9 ? '9+' : account_.unread() }}</span> }
            </a>
          </header>
          <main id="main" tabindex="-1"><router-outlet /></main>
          <nav class="tabbar" aria-label="Kısayollar">
            @for (n of tabs; track n.link) {
              <a [routerLink]="n.link" routerLinkActive="active" ariaCurrentWhenActive="page" [routerLinkActiveOptions]="{ exact: !!n.exact }">
                <svg viewBox="0 0 24 24" aria-hidden="true"><path [attr.d]="icons[n.icon]"/></svg>{{ n.label }}</a>
            }
          </nav>
        </div>
      </div>
    } @else {
      <div id="main" tabindex="-1" class="bare"><router-outlet /></div>
      <app-cookie-consent />
    }`
})
export class AppComponent {
  readonly session = inject(LearningSession);
  readonly theme = inject(ThemeService);
  /** GA4 on maxogren.com after consent (18.12.2026): the banner is on the signed-out pages only. */
  private readonly analytics = inject(SiteAnalyticsService);
  readonly account_ = inject(AccountApi);
  /** ADR-005 A4: the helper's menu item shows only where ai-service is configured. */
  readonly tutor = inject(TutorApi);
  private readonly router = inject(Router);
  readonly icons = ICONS;
  readonly drawer = signal(false);
  readonly initial = computed(() => (this.session.name() || 'Ö').trim().charAt(0).toLocaleUpperCase('tr-TR'));
  readonly bellLabel = computed(() => this.account_.unread() ? `Bildirimler, ${this.account_.unread()} okunmamış` : 'Bildirimler');
  readonly nav = computed<NavItem[]>(() => [
    { label: 'Ana sayfa', link: '/', icon: 'home', tone: 'primary', exact: true },
    { label: 'Derslerim', link: '/derslerim', icon: 'book', tone: 'math' },
    { label: 'Ödevlerim', link: '/odevlerim', icon: 'task', tone: 'turkish' },
    { label: 'Raporlarım', link: '/raporlarim', icon: 'chart', tone: 'science' },
    { label: 'Takibimdekiler', link: '/takibimdekiler', icon: 'star', tone: 'warning' },
    ...(this.tutor.enabled() ? [{ label: 'Çalışma yardımcısı', link: '/yardimci', icon: 'chat', tone: 'violet' }] : []),
    { label: 'Bildirimler', link: '/bildirimler', icon: 'bell', tone: 'history', badge: () => this.account_.unread() }
  ]);
  readonly account: NavItem[] = [
    { label: 'Velim', link: '/velim', icon: 'users', tone: 'quiet' },
    { label: 'Paketlerim', link: '/paketlerim', icon: 'box', tone: 'quiet' },
    { label: 'Profilim', link: '/profilim', icon: 'user', tone: 'quiet' }
  ];
  readonly tabs: NavItem[] = [
    { label: 'Ana sayfa', link: '/', icon: 'home', tone: '', exact: true },
    { label: 'Dersler', link: '/derslerim', icon: 'book', tone: '' },
    { label: 'Ödevler', link: '/odevlerim', icon: 'task', tone: '' },
    { label: 'Raporlar', link: '/raporlarim', icon: 'chart', tone: '' }
  ];

  constructor() {
    // ADR-004 L2.4: the badge is asked when the student signs in and every two minutes after; a failure waits for the next turn.
    const ask = () => { if (this.session.signedIn() && globalThis.document?.visibilityState !== 'hidden') this.account_.inbox().subscribe({ error: () => undefined }); };
    effect(() => { if (this.session.signedIn()) { ask(); this.tutor.load().subscribe({ error: () => undefined }); } });
    const timer = setInterval(ask, 120_000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
    this.router.events.pipe(filter(e => e instanceof NavigationEnd), takeUntilDestroyed()).subscribe(() => this.drawer.set(false));
  }

  @HostListener('document:keydown.escape')
  closeDrawer(): void { this.drawer.set(false); }

  async logout(): Promise<void> {
    await this.session.logout();
    await this.router.navigateByUrl('/giris');
  }
}
