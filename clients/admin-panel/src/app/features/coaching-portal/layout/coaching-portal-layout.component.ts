import { DarkModeService } from '../../../core/services/dark-mode.service';
import { CommonModule } from '@angular/common';
import { Component, DestroyRef, ElementRef, HostListener, ViewChild, ViewEncapsulation, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CdkTrapFocus } from '@angular/cdk/a11y';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter } from 'rxjs';
import { AuthService } from '../../../core/auth/auth.service';
import { CoachingPortalView, CoachingPortalViewService } from '../coaching-portal-view.service';
import { StaffPortalRedirectService } from '../staff-portal-redirect.service';
import { CoachingIcon, CoachingIconComponent } from '../coaching-icon.component';
import { CoachingStudentNavigationService } from '../../../core/services/coaching-student-navigation.service';
import { CoachingMessagesUnreadService } from '../../../core/services/coaching-messages-unread.service';
import { NotificationService } from '../../../core/services/notification.service';
import { CoachingNotificationPanelComponent } from './coaching-notification-panel.component';

interface PortalLink { label: string; path: string; icon: CoachingIcon; exact?: boolean; short?: string; badge?: number; matches?: (path: string) => boolean }

const ROOT = '/coaching-portal';
/** Header titles for the sections (T2, 31.10.2026). Longest prefix wins. */
const PAGE_LABELS: [string, string][] = [
  [`${ROOT}/account/settings`, 'Profil ve ayarlar'], [`${ROOT}/account/payments`, 'Ödemeler'], [`${ROOT}/account/data`, 'Kişisel verilerim'],
  [`${ROOT}/plan`, 'Planım'], [`${ROOT}/growth`, 'Gelişimim'], [`${ROOT}/assignments`, 'Ödevlerim'], [`${ROOT}/messages`, 'Mesajlar'],
  [`${ROOT}/sessions`, 'Seanslar'], [`${ROOT}/notifications`, 'Bildirimler']
];
/** V4 (01.11.2026): header titles in the parent shell. Longest prefix wins. */
const PARENT_PAGE_LABELS: [string, string][] = [
  [`${ROOT}/parent/account/settings`, 'Hesabım'], [`${ROOT}/parent/account/notifications`, 'Bildirim tercihleri'], [`${ROOT}/parent/account/data`, 'Kişisel verilerim'],
  [`${ROOT}/parent/notifications`, 'Bildirimler'], [`${ROOT}/parent/announcements`, 'Kurum duyuruları'], [`${ROOT}/parent/children`, 'Çocuğum'], [`${ROOT}/messages`, 'Mesajlar'], [`${ROOT}/parent`, 'Çocuklarım']
];

/**
 * T2 (31.10.2026): the student shell — six menu items, a five-item phone bar, notifications behind the bell and an
 * account menu (profile and settings, payments, personal data, sign-out) on the avatar. The colour theme is chosen in
 * Profil ve ayarlar › Görünüm; since 22.11.2026 the header also has a light/dark switch, like the other panels.
 */
@Component({
  selector: 'app-coaching-portal-layout',
  standalone: true,
  imports: [CommonModule, RouterLink, RouterLinkActive, RouterOutlet, CoachingIconComponent, CdkTrapFocus, CoachingNotificationPanelComponent],
  templateUrl: './coaching-portal-layout.component.html',
  styleUrl: './coaching-portal-layout.component.scss',
  changeDetection: ChangeDetectionStrategy.Eager,
  encapsulation: ViewEncapsulation.None
})
export class CoachingPortalLayoutComponent {
  readonly currentYear = new Date().getFullYear();
  readonly studentNavigation = inject(CoachingStudentNavigationService);
  readonly unreadCount = inject(NotificationService).unreadCount;
  readonly theme = inject(DarkModeService);
  private readonly messagesUnread = inject(CoachingMessagesUnreadService);
  readonly unreadMessages = this.messagesUnread.count;
  private readonly authService = inject(AuthService);
  private readonly router = inject(Router);
  private readonly views = inject(CoachingPortalViewService);
  private readonly staffPortalRedirect = inject(StaffPortalRedirectService);

  readonly user = this.authService.userProfile;
  @ViewChild('menuToggle') private menuToggle?: ElementRef<HTMLButtonElement>;
  @ViewChild('accountToggle') private accountToggle?: ElementRef<HTMLButtonElement>;
  @ViewChild('bellToggle') private bellToggle?: ElementRef<HTMLButtonElement>;
  readonly isStudent = computed(() => this.views.current() === 'Student');
  // Roadmap Y7: a parent who is not also a student sees the parent panel menu.
  /** Paket I3: this browser signed in with another account while this tab stayed open. */
  readonly otherAccount = computed(() => this.authService.otherAccountSignedIn?.() ?? false);
  reloadPage(): void { globalThis.location?.reload(); }
  readonly isParent = computed(() => !!this.user()?.roles?.includes('Parent') && !this.user()?.roles?.includes('Student'));
  /** V4: Çocuklarım (with the child pages), Mesajlar and Bildirimler, each with its unread count. */
  readonly parentLinks = computed<PortalLink[]>(() => [
    { label: 'Çocuklarım', path: `${ROOT}/parent`, icon: 'home',
      matches: path => path === `${ROOT}/parent` || path.startsWith(`${ROOT}/parent/children/`) },
    { label: 'Mesajlar', path: `${ROOT}/messages`, icon: 'chat', badge: this.unreadMessages(), matches: path => path === `${ROOT}/messages` || path.startsWith(`${ROOT}/messages/`) },
    { label: 'Bildirimler', path: `${ROOT}/parent/notifications`, icon: 'bell', badge: this.unreadCount(), matches: path => path === `${ROOT}/parent/notifications` }
  ]);
  readonly currentPath = signal('');
  readonly notificationsPage = computed(() => this.isParent() ? `${ROOT}/parent/notifications` : `${ROOT}/notifications`);
  readonly menuOpen = signal(false);
  readonly accountOpen = signal(false);
  readonly notificationsOpen = signal(false);
  readonly pageLabel = signal('Bugün');
  readonly initials = computed(() => (this.user()?.firstName?.charAt(0) || 'Ö') + (this.user()?.lastName?.charAt(0) || ''));
  readonly fullName = computed(() => `${this.user()?.firstName || (this.isParent() ? 'Veli' : 'Öğrenci')} ${this.user()?.lastName ?? ''}`.trim());

  /**
   * The six student destinations; Ödevlerim and Seanslar only when the student has them. Paket F #36: they wait for the
   * server's answer (no flash of items that then disappear); a failed answer keeps them reachable.
   */
  private readonly navigationLoaded = computed(() => this.studentNavigation.loaded());
  readonly links = computed<PortalLink[]>(() => [
    { label: 'Bugün', path: ROOT, icon: 'home', exact: true },
    { label: 'Planım', path: `${ROOT}/plan`, icon: 'plan' },
    ...(this.navigationLoaded() && this.studentNavigation.showAssignments() ? [{ label: 'Ödevlerim', short: 'Ödevler', path: `${ROOT}/assignments`, icon: 'book' as const }] : []),
    { label: 'Gelişimim', path: `${ROOT}/growth`, icon: 'chart' },
    { label: 'Mesajlar', path: `${ROOT}/messages`, icon: 'chat', badge: this.unreadMessages() },
    ...(this.navigationLoaded() && this.studentNavigation.showSessions() ? [{ label: 'Seanslar', path: `${ROOT}/sessions`, icon: 'calendar' as const }] : [])
  ]);
  /** The phone bar: everything but Seanslar (the next session also shows on Bugün). */
  readonly mobileLinks = computed(() => this.links().filter(link => link.path !== `${ROOT}/sessions`));
  readonly notificationLabel = computed(() => this.unreadCount() ? `Bildirimler (${this.unreadCount()} okunmamış)` : 'Bildirimler');

  constructor() {
    // Review of PR 122: the shell opens for one account; nothing of an earlier account's answers is kept.
    if (!this.isParent()) this.studentNavigation.refresh({ reset: true });
    this.messagesUnread.refresh({ reset: true });
    this.updatePageLabel();
    // Paket F #36: the shell is created inside a navigation; that navigation's NavigationEnd must not ask again (the second
    // request used to abort the first). Later page changes ask once; a change of only the query string asks nothing.
    const opening = this.router.currentNavigation()?.id ?? null;
    let refreshedFor: string | null = null;
    this.router.events.pipe(filter((event): event is NavigationEnd => event instanceof NavigationEnd), takeUntilDestroyed(inject(DestroyRef)))
      .subscribe(event => {
        this.closeMenu(); this.accountOpen.set(false); this.notificationsOpen.set(false); this.updatePageLabel();
        const path = this.currentPath();
        if (event.id === opening) { refreshedFor = path; return; }
        if (path === refreshedFor) return;
        refreshedFor = path;
        if (!this.isParent()) this.studentNavigation.refresh();
        this.messagesUnread.refresh();
      });
  }

  badgeText(count: number): string { return count > 99 ? '99+' : String(count); }
  isActive(link: PortalLink): boolean { return !!link.matches?.(this.currentPath()); }
  linkLabel(link: PortalLink): string | null { return link.badge ? `${link.short || link.label} (${link.badge} okunmamış)` : null; }

  @HostListener('document:keydown.escape')
  closeMenu(): void {
    if (this.accountOpen()) { this.accountOpen.set(false); this.accountToggle?.nativeElement.focus(); }
    if (this.notificationsOpen()) { this.notificationsOpen.set(false); this.bellToggle?.nativeElement.focus(); }
    const wasOpen = this.menuOpen();
    this.menuOpen.set(false);
    if (wasOpen) this.menuToggle?.nativeElement.focus();
  }

  /** Clicks outside the account menu or the notification panel close them. */
  @HostListener('document:click', ['$event'])
  closeOnOutsideClick(event: MouseEvent): void {
    const target = event.target as Element | null;
    if (!target?.closest) return;
    if (this.accountOpen() && !target.closest('.coaching-account')) this.accountOpen.set(false);
    if (this.notificationsOpen() && !target.closest('app-coaching-notification-panel') && !target.closest('.coaching-bell')) this.notificationsOpen.set(false);
  }

  toggleAccount(): void { this.notificationsOpen.set(false); this.accountOpen.update(open => !open); }
  toggleNotifications(): void { this.accountOpen.set(false); this.notificationsOpen.update(open => !open); }
  closeNotifications(): void { this.notificationsOpen.set(false); this.bellToggle?.nativeElement.focus(); }

  private updatePageLabel(): void {
    const path = this.router.url.split(/[?#]/)[0];
    this.currentPath.set(path);
    if (this.isParent()) {
      this.pageLabel.set(PARENT_PAGE_LABELS.find(([prefix]) => path === prefix || path.startsWith(prefix + '/'))?.[1] ?? 'Çocuklarım');
      return;
    }
    const match = PAGE_LABELS.find(([prefix]) => path === prefix || path.startsWith(prefix + '/'));
    this.pageLabel.set(match?.[1] ?? 'Bugün');
  }

  selectView(view: CoachingPortalView): void {
    if (!this.views.canSelect(view)) return;
    if (view === 'Teacher') {
      this.staffPortalRedirect.redirect('coaching');
      return;
    }
    this.views.select(view);
    void this.router.navigate([`${ROOT}/assignments`]);
  }

  async logout() {
    this.accountOpen.set(false);
    await this.authService.logout();
  }
}
