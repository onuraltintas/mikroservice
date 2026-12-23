import {
  Component, OnInit, OnDestroy, inject, signal, computed,
  HostListener,
  ChangeDetectionStrategy
} from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterModule, Router, NavigationEnd } from '@angular/router';
import { filter, takeUntil } from 'rxjs/operators';
import { Subject } from 'rxjs';
import { AuthService } from '../../../core/services/auth.service';
import { NavigationService, MenuItem } from '../../../core/services/navigation.service';
import { ThemeService } from '../../../core/services/theme.service';
import { canUseStaffTraining } from '../../../core/guards/staff-training.guard';

@Component({
  selector: 'app-student-shell',
  standalone: true,
  imports: [CommonModule, RouterModule],
  templateUrl: './student-shell.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./student-shell.component.scss']
  // Live test 17.11.2026 (#50): no OnPush here. The pages inside this shell keep their data in plain fields; with an
  // OnPush shell a page opened by its address was not drawn again when its data arrived, only after the next click.
})
export class StudentShellComponent implements OnInit, OnDestroy {
  private readonly authService  = inject(AuthService);
  private readonly navService   = inject(NavigationService);
  private readonly router       = inject(Router);
  private readonly destroy$     = new Subject<void>();
  readonly themeService         = inject(ThemeService);

  // ── State ──────────────────────────────────────────────────────────────────
  menuItems        = signal<MenuItem[]>([]);
  sidebarOpen      = signal(false);   // mobile drawer
  userMenuOpen     = signal(false);
  currentUrl       = signal(this.router.url);
  isTeacherPreview = signal(false);

  // ── Computed ───────────────────────────────────────────────────────────────
  /** Hide shell header & sidebar for the exercise player */
  showHeader = computed(() =>
    !this.currentUrl().includes('/exercises/universal-player/')
  );

  user = computed(() => this.authService.currentUserValue);

  /** The reading page stays calm: no bottom menu over the text. */
  isReadingRoute = computed(() => this.currentUrl().startsWith('/student/reading/'));

  /** Phone bottom menu: the first four pages of the menu (lively design, 21.11.2026). */
  bottomItems = computed(() => this.menuItems().slice(0, 4));

  private readonly shortLabels: Record<string, string> = {
    '/student/dashboard': 'Ana sayfa', '/student/daily-exercises': 'Egzersiz', '/student/assignments': 'Ödevler',
    '/student/reviews': 'Tekrar', '/student/reports': 'Raporlar', '/student/learning-path': 'Yol', '/student/achievements': 'Rozetler'
  };
  /** A short name that fits under the bottom-menu icon; the full name stays in the drawer. */
  shortLabel(item: MenuItem): string { return this.shortLabels[item.route ?? ''] ?? item.label; }

  // 26.11.2026: kum ve şeftali zeminler kalktı; nane, odak (turuncu çerçeve) ve deniz sırayla.
  private readonly navTones = ['mint', 'focus', 'sea'] as const;
  /** Each menu entry gets a soft tone of the same family, in turn. */
  navTone(index: number): string { return this.navTones[index % this.navTones.length]; }

  /** V2: only students link a parent (the page lives at /veli-baglantisi). */
  isStudent = computed(() => this.authService.hasRole('Student'));

  avatarLetters = computed(() => {
    const u = this.user();
    if (!u) return '?';
    const first = u.firstName?.[0] ?? '';
    const last  = u.lastName?.[0]  ?? '';
    return (first + last).toUpperCase() || u.email?.[0]?.toUpperCase() || '?';
  });

  // ── Lifecycle ──────────────────────────────────────────────────────────────
  ngOnInit(): void {
    const isTeacher        = this.authService.hasRole('Teacher');
    const isInstitutionAdmin = this.authService.hasRole('InstitutionAdmin')
      || this.authService.hasRole('InstitutionOwner');
    const isPlatformPreview = this.authService.hasRole('Admin')
      || this.authService.hasRole('SystemAdmin')
      || this.authService.hasRole('Editor');
    const preview          = this.authService.canPreviewExercises();
    const staffTraining = canUseStaffTraining(this.authService);
    this.isTeacherPreview.set(preview && !staffTraining);

    if (staffTraining || this.authService.hasRole('Student')) {
      this.menuItems.set(this.navService.getStudentMenuItems());
    } else if (isPlatformPreview) {
      this.menuItems.set([{
        label: 'Egzersiz kataloğu',
        icon: 'fitness_center',
        route: '/student/exercises'
      }]);
    } else if (preview) {
      const label = isInstitutionAdmin ? 'Kurum Paneli' : 'Öğretmen Paneli';
      this.menuItems.set([{ label, icon: 'arrow_back', route: '/teacher/dashboard' }]);
    } else {
      this.menuItems.set(this.navService.getStudentMenuItems());
    }

    // Track URL changes to highlight active nav items and handle player visibility
    this.router.events.pipe(
      filter(e => e instanceof NavigationEnd),
      takeUntil(this.destroy$)
    ).subscribe((e: any) => {
      this.currentUrl.set(e.urlAfterRedirects ?? e.url);
      this.sidebarOpen.set(false); // close mobile drawer on navigation
    });
  }

  ngOnDestroy(): void {
    this.destroy$.next();
    this.destroy$.complete();
  }

  // ── Helpers ────────────────────────────────────────────────────────────────
  isActive(route?: string): boolean {
    if (!route) return false;
    const url = this.currentUrl();
    return url === route || url.startsWith(route + '/');
  }

  toggleSidebar(): void {
    this.sidebarOpen.update(v => !v);
  }

  toggleUserMenu(): void {
    this.userMenuOpen.update(v => !v);
  }

  closeUserMenu(): void {
    this.userMenuOpen.set(false);
  }

  logout(): void {
    this.authService.logout();
  }

  navigate(route?: string): void {
    if (route) this.router.navigate([route]);
  }

  // Close dropdown when clicking outside
  @HostListener('document:click', ['$event'])
  onDocumentClick(event: MouseEvent): void {
    const target = event.target as HTMLElement;
    if (!target.closest('.user-menu-container')) {
      this.userMenuOpen.set(false);
    }
  }
}
