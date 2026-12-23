import { AfterViewInit, ChangeDetectorRef, Component, DestroyRef, ElementRef, HostListener, ViewChild, effect, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { StaffLocationService, StaffPlace, labelTableCells } from './navigation/staff-location.service';
import { StaffSectionMenuComponent, StaffSectionMenuService } from './navigation/staff-section-menu.component';
import { CdkTrapFocus } from '@angular/cdk/a11y';
import { DarkModeService } from '../../../../src/app/core/services/dark-mode.service';
import { CoachingIconComponent } from '../../../../src/app/features/coaching-portal/coaching-icon.component';
import { DOCUMENT } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { StaffAuthService } from './auth/staff-auth.service';
import { StaffProduct, StaffProductAccess } from './auth/staff-auth.models';
import { StaffLearningPanelComponent } from './features/learning/staff-learning-panel.component';
import { environment } from '../environments/environment';
import { canTeachLearning as tokenCanTeachLearning } from './features/learning/learning-access';
import { CoachingTeacherWorkspaceComponent } from './features/coaching/coaching-teacher-workspace.component';
import { CoachingInstitutionWorkspaceComponent } from './features/coaching/coaching-institution-workspace.component';
import { SpeedReadingTeacherWorkspaceComponent } from './features/speed-reading/speed-reading-teacher-workspace.component';
import { SpeedReadingInstitutionWorkspaceComponent } from './features/speed-reading/speed-reading-institution-workspace.component';
import { StaffAccountSettingsComponent } from './account/staff-account-settings.component';
import { StaffNotificationCenterComponent } from './notifications/staff-notification-center.component';
import type { WeeklyDestination } from '../../../../shared/coaching-notification-target';
import { CoursePanelComponent } from './features/course-management/panel/course-panel.component';
import { CourseManagementEnrollmentComponent } from './features/course-management/course-management-enrollment.component';
import { EDUIVME_SITE_URLS, STAFF_PORTAL_PATH, siteForHost } from '../../../../shared/eduivme-sites';

type StaffWorkspaceRole = 'teacher' | 'institution';

@Component({
  selector: 'staff-root',
  standalone: true,
  imports: [FormsModule, CdkTrapFocus, StaffSectionMenuComponent, StaffLearningPanelComponent, CoachingIconComponent, CoachingTeacherWorkspaceComponent, CoachingInstitutionWorkspaceComponent, SpeedReadingTeacherWorkspaceComponent, SpeedReadingInstitutionWorkspaceComponent, StaffAccountSettingsComponent, StaffNotificationCenterComponent, CoursePanelComponent, CourseManagementEnrollmentComponent],
  templateUrl: './app.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './app.component.scss'
})
export class AppComponent implements AfterViewInit {
  @ViewChild('coachingTeacherWorkspace') coachingTeacherWorkspace?: CoachingTeacherWorkspaceComponent;
  // A template reference (not the class) keeps the deferred institution workspace out of the first download (roadmap P3).
  @ViewChild('coachingInstitutionWorkspace') coachingInstitutionWorkspace?: Pick<CoachingInstitutionWorkspaceComponent, 'canLeavePage' | 'openMessageFromNotification'>;
  private async canLeaveCoachingWorkspace(): Promise<boolean> {
    return (await this.coachingTeacherWorkspace?.canLeavePage() ?? true) && (await this.coachingInstitutionWorkspace?.canLeavePage() ?? true);
  }
  readonly auth = inject(StaffAuthService);
  readonly theme = inject(DarkModeService);
  reloadPage(): void { globalThis.location?.reload(); }
  /** Paket I3: this browser signed in with another account while this tab stayed open (false with an auth double that has no such signal). */
  otherAccount(): boolean { return this.auth.otherAccountSignedIn?.() ?? false; }
  readonly menuOpen = signal(false);
  @ViewChild('teacherMenuToggle') private teacherMenuToggle?: ElementRef<HTMLButtonElement>;
  closeTeacherMenu(): void { this.menuOpen.set(false); this.teacherMenuToggle?.nativeElement.focus(); }
  @HostListener('document:keydown.escape') closeTeacherMenuOnEscape(): void { if (this.menuOpen()) this.closeTeacherMenu(); }
  async chooseProductFromMenu(product: StaffProduct): Promise<void> {
    this.closeTeacherMenu();
    if (product !== this.auth.activeProduct()) {
      await this.switchProduct(product);
      if (product !== this.auth.activeProduct()) return;
      this.closeTopPanels();
    }
    this.closeLearning();
  }
  readonly sections = inject(StaffSectionMenuService);
  /** User decision 23.12.2026: the welcome card is on the workspace's first section only; the others start with their content. */
  get showsWelcome(): boolean {
    const section = this.staffLocation?.place()?.section;
    return !this.learningOpen && (!this.hasPhoneMenu || !section || section === (this.isTeacherWorkspaceSelected ? 'tracking' : 'overview'));
  }
  async chooseSectionFromMenu(section: string): Promise<void> {
    if (this.menuOpen()) this.closeTeacherMenu();
    const menu = this.sections.menu(), before = menu?.active();
    await menu?.select(section);
    // The side menu stays in view on a scrolled page; the new section starts from its top.
    const view = this.document.defaultView;
    if (menu && menu.active() !== before && view && view.scrollY > 0) view.scrollTo({ top: 0 });
  }
  private readonly document = inject(DOCUMENT);
  private readonly changeDetector = inject(ChangeDetectorRef);
  // Roadmap O2: product and workspace are kept in the address (see StaffLocationService).
  private readonly staffLocation = inject(StaffLocationService, { optional: true });
  private readonly startPlace: StaffPlace | null = this.staffLocation?.place() ?? null;
  private readonly host = inject(ElementRef, { optional: true }) as ElementRef<HTMLElement> | null;
  private readonly destroyRef = inject(DestroyRef);
  readonly currentYear = new Date().getFullYear();
  /**
   * Alan adı planı (user decision 18.11.2026): teachers sign in on ogretmen.eduivme.com and institution managers on
   * kurum.eduivme.com, so both accounts can stay open in one browser. On those hosts the workspace role is the host's;
   * on any other host (localhost) the role switch stays as before.
   */
  readonly siteRole: StaffWorkspaceRole | null = (() => {
    const site = siteForHost(this.document.defaultView?.location?.hostname);
    return site === 'teacher' || site === 'institution' ? site : null;
  })();
  readonly hasCourseAccess = (access: StaffProductAccess): boolean => access.product === 'course-management';
  selectedProduct: StaffProduct = this.initialProduct();

  private initialProduct(): StaffProduct {
    if (this.startPlace) return this.startPlace.product;
    const product = new URLSearchParams(this.document.defaultView?.location.search ?? '').get('product');
    return product === 'speed-reading' || product === 'course-management' ? product : 'coaching';
  }
  /**
   * Paket J (user decision 14.11.2026): Kurs Yönetimi is a pilot. Its login choice and its "katıl" card are shown only to a page
   * opened for it (?product=course-management, or a course link); the route and the pilot accounts' access are unchanged.
   */
  readonly courseManagementOffered = this.selectedProduct === 'course-management';
  email = '';
  password = '';
  rememberMe = false;
  mfaCode = '';
  mfaRecoveryCode = '';
  mfaChallengeToken: string | null = null;
  mfaSetupToken = '';
  mfaSecret = '';
  mfaOtpAuthUri = '';
  mfaStage: 'none' | 'setup' | 'verify' | 'recovery' = 'none';
  recoveryCodes: string[] = [];
  isSubmitting = false;
  accountSettingsVisible = false;
  notificationsVisible = false;
  /**
   * User decision 24.12.2026: maxöğren is a product of its own beside Koçluk and Hızlı Okuma, shown only to staff with a
   * valid maxöğren package. Until its sales open (or where the service is not released) nobody has one, so nobody sees it.
   */
  readonly learningAccess = signal<'asking' | 'yes' | 'no'>('asking');
  private learningAsked = false;
  private readonly http = inject(HttpClient, { optional: true });
  private readonly learningCheck = effect(() => {
    if (!this.auth.isAuthenticated?.()) { this.learningAsked = false; return; }
    if (!tokenCanTeachLearning(this.auth.getAccessToken?.() ?? '')) { this.refuseLearning(); return; }
    if (this.learningAsked) return;
    this.learningAsked = true;
    this.http?.get<{ required: boolean; planName: string | null }>(`${environment.apiUrl}/learning/v1/teacher/seats`).subscribe({
      next: seats => { if (seats.required && seats.planName) this.learningAccess.set('yes'); else this.refuseLearning(); },
      error: () => this.refuseLearning() });
  });
  private refuseLearning(): void { this.learningAccess.set('no'); this.closeLearning(true); }

  get learningOpen(): boolean { return this.staffLocation?.learning() ?? false; }

  async openLearning(): Promise<void> {
    this.closeTeacherMenu();
    if (this.learningOpen || !await this.canLeaveCoachingWorkspace()) return;
    this.closeTopPanels();
    this.staffLocation?.goLearning();
  }

  private closeLearning(replace = false): void {
    if (!this.learningOpen) return;
    if (this.auth.activeProduct?.() === 'coaching') this.rememberWorkspace(replace, true); else this.staffLocation?.goRoot();
  }

  private closeTopPanels(): void { this.notificationsVisible = false; this.accountSettingsVisible = false; }
  /** Notifications and account settings lie above the section; they close when the user goes on to another one. */
  private lastSection: string | null = null;
  private readonly sectionChange = effect(() => {
    const section = this.sections.menu()?.active() ?? null;
    if (section && this.lastSection && section !== this.lastSection) this.closeTopPanels();
    this.lastSection = section;
  });
  async openCoachingAssignment(id: string): Promise<void> {
    if (this.isTeacherWorkspaceSelected && await this.coachingTeacherWorkspace?.openAssignmentFromNotification(id)) {
      this.notificationsVisible = false;
    }
  }
  async openCoachingMessage(id: string): Promise<void> {
    const opened = this.isTeacherWorkspaceSelected ? await this.coachingTeacherWorkspace?.openMessageFromNotification(id)
      : this.isInstitutionWorkspaceSelected && await this.coachingInstitutionWorkspace?.openMessageFromNotification(id);
    if (opened) this.notificationsVisible = false;
  }
  async openCoachingInvitations(): Promise<void> {
    if (this.isTeacherWorkspaceSelected && await this.coachingTeacherWorkspace?.openInvitationsFromNotification()) this.notificationsVisible = false;
  }
  async openCoachingWeekly(target: WeeklyDestination): Promise<void> {
    if (this.isTeacherWorkspaceSelected && await this.coachingTeacherWorkspace?.openWeeklyFromNotification(target)) this.notificationsVisible = false;
  }
  errorMessage = '';
  switchError = '';
  private readonly selectedWorkspaceRoles: Partial<Record<StaffProduct, StaffWorkspaceRole>> =
    this.startPlace?.role ? { [this.startPlace.product]: this.startPlace.role } : {};
  private readonly addressSync = effect(() => {
    const product = this.auth.activeProduct?.();
    if (product && this.auth.isAuthenticated?.()) this.rememberWorkspace(true);
  });

  constructor() {
    this.staffLocation?.pops.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(place => void this.followHistory(place));
  }

  /** The teacher and institution workspaces both get the phone menu. */
  get hasPhoneMenu(): boolean { return this.learningOpen || this.isTeacherWorkspaceSelected || this.isInstitutionWorkspaceSelected; }

  ngAfterViewInit(): void {
    // Roadmap O2: table cells carry their column name so rows can be shown as cards on the phone.
    const root = this.host?.nativeElement;
    if (!root || typeof MutationObserver === 'undefined') return;
    let queued = false;
    const observer = new MutationObserver(() => {
      if (queued) return; queued = true;
      queueMicrotask(() => { queued = false; labelTableCells(root); });
    });
    observer.observe(root, { childList: true, subtree: true });
    this.destroyRef.onDestroy(() => observer.disconnect());
  }

  private rememberWorkspace(replace = false, leaveLearning = false): void {
    const product = this.auth.activeProduct?.();
    if (!this.staffLocation || !product || this.staffLocation.learning() && !leaveLearning) return;
    const current = this.staffLocation.place();
    // Only the Coaching workspaces keep their place in the address; other products stay on the portal root.
    if (product !== 'coaching') { if (current) this.staffLocation.goRoot(); return; }
    const role = this.activeWorkspaceRole;
    if (current?.product === product && current.role === role) return;
    this.staffLocation.go({ product, role, section: null, id: null, week: null }, replace);
  }

  private async followHistory(place: StaffPlace | null): Promise<void> {
    if (!this.staffLocation) return;
    if (this.staffLocation.poppedLearning) {
      if (this.learningOpen) return;
      if (this.learningAccess() !== 'no' && await this.canLeaveCoachingWorkspace()) { this.closeTopPanels(); this.staffLocation.learning.set(true); return; }
      // Unsaved work (or no package) keeps the user on the open section; its address comes back.
      const menu = this.sections.menu();
      if (menu) this.staffLocation.go({ product: 'coaching', role: menu.role, section: menu.active(), id: null, week: null }, true); else this.staffLocation.goRoot();
      return;
    }
    this.staffLocation.learning.set(false);
    await this.followAddress(place);
  }

  private async followAddress(place: StaffPlace | null): Promise<void> {
    if (!place || !this.auth.isAuthenticated?.()) return;
    if (place.product !== this.auth.activeProduct()) {
      if (!this.auth.products().some(access => access.product === place.product)) return;
      await this.switchProduct(place.product);
    }
    if (place.role && place.role !== this.activeWorkspaceRole) await this.selectWorkspaceRole(place.role);
  }

  get activeAccess() {
    return this.auth.products().find(access => access.product === this.auth.activeProduct()) ?? null;
  }

  get isInstitutionManager(): boolean {
    return this.activeAccess?.roles.some(role =>
      role === 'InstitutionAdmin' || role === 'InstitutionOwner'
        || this.auth.activeProduct() === 'course-management' && role === 'CourseInstitutionOwner') ?? false;
  }

  get hasTeacherRole(): boolean {
    return this.activeAccess?.roles.some(role => role === 'Teacher'
      || this.auth.activeProduct() === 'course-management' && role === 'CourseTeacher') ?? false;
  }

  get canSwitchWorkspaceRole(): boolean {
    return !this.siteRole && this.hasTeacherRole && this.isInstitutionManager;
  }

  /** On the teacher or institution address: where the account's other workspace opens, or that this address is not its own. */
  get otherSiteNotice(): { text: string; host: string; url: string } | null {
    if (!this.siteRole || !this.activeAccess) return null;
    const other: StaffWorkspaceRole = this.siteRole === 'teacher' ? 'institution' : 'teacher';
    const hasOther = other === 'teacher' ? this.hasTeacherRole : this.isInstitutionManager;
    const url = EDUIVME_SITE_URLS[other] + STAFF_PORTAL_PATH;
    const host = new URL(url).host;
    if (this.activeWorkspaceRole) {
      return hasOther ? { text: other === 'teacher' ? 'Öğretmen görünümü ayrı adreste açılır:' : 'Kurum yöneticisi görünümü ayrı adreste açılır:', host, url } : null;
    }
    const here = this.siteRole === 'teacher' ? 'öğretmenler' : 'kurum yöneticileri';
    return hasOther
      ? { text: `Bu adres ${here} içindir. Hesabınız şu adreste açılır:`, host, url }
      : { text: `Bu adres ${here} içindir. Bu hesapta ${this.currentProductLabel} için uygun bir rol yok.`, host: '', url: '' };
  }

  get activeWorkspaceRole(): StaffWorkspaceRole | null {
    if (this.siteRole) {
      if (this.siteRole === 'teacher') return this.hasTeacherRole ? 'teacher' : null;
      return this.isInstitutionManager ? 'institution' : null;
    }
    const selectedRole = this.selectedWorkspaceRoles[this.auth.activeProduct() ?? 'coaching'];
    if (selectedRole === 'teacher' && this.hasTeacherRole) return selectedRole;
    if (selectedRole === 'institution' && this.isInstitutionManager) return selectedRole;
    if (this.isInstitutionManager) return 'institution';
    return this.hasTeacherRole ? 'teacher' : null;
  }

  get isTeacherWorkspaceSelected(): boolean {
    return !this.learningOpen && this.auth.activeProduct() === 'coaching' && this.activeWorkspaceRole === 'teacher';
  }

  get isInstitutionWorkspaceSelected(): boolean {
    return !this.learningOpen && this.auth.activeProduct() === 'coaching' && this.activeWorkspaceRole === 'institution';
  }

  get isSpeedReadingTeacherWorkspaceSelected(): boolean {
    return !this.learningOpen && this.auth.activeProduct() === 'speed-reading' && this.activeWorkspaceRole === 'teacher';
  }

  get isSpeedReadingInstitutionWorkspaceSelected(): boolean {
    return !this.learningOpen && this.auth.activeProduct() === 'speed-reading' && this.activeWorkspaceRole === 'institution';
  }

  async selectWorkspaceRole(role: StaffWorkspaceRole): Promise<void> {
    if (role === 'teacher' && !this.hasTeacherRole) return;
    if (role === 'institution' && !this.isInstitutionManager) return;
    if (role !== this.activeWorkspaceRole && !await this.canLeaveCoachingWorkspace()) return;
    const product = this.auth.activeProduct();
    if (product) this.selectedWorkspaceRoles[product] = role;
    this.rememberWorkspace();
  }

  get currentProductLabel(): string {
    return this.learningOpen ? 'maxöğren' : this.productLabel(this.auth.activeProduct());
  }

  productLabel(product: StaffProduct | null): string {
    if (product === 'course-management') return 'Kurs Yönetimi';
    return product === 'speed-reading' ? 'Hızlı Okuma' : 'Koçluk';
  }

  roleLabel(roles: string[]): string {
    if (roles.some(role => role === 'InstitutionAdmin' || role === 'InstitutionOwner' || role === 'CourseInstitutionOwner')) {
      return 'Kurum yöneticisi';
    }
    return roles.some(role => role === 'Teacher' || role === 'CourseTeacher') ? 'Öğretmen' : 'Personel';
  }

  async submitLogin(): Promise<void> {
    if (this.isSubmitting) return;
    this.isSubmitting = true;
    this.errorMessage = '';
    try {
      // User decision 23.11.2026: no product choice; the service opens the product with a role for this address.
      // A link into a product (startPlace) asks for that product first; maxkampüs (pilot page) keeps its own sign-in.
      const pilotCourse = this.courseManagementOffered && this.selectedProduct === 'course-management';
      const result = await this.auth.login(
        pilotCourse ? 'course-management' : null,
        this.email.trim(),
        this.password,
        this.rememberMe,
        this.siteRole,
        this.startPlace?.product ?? (this.courseManagementOffered ? this.selectedProduct : null)
      );
      this.selectedProduct = result.product;
      if (result.requiresMfa) {
        this.password = '';
        if (!result.mfaChallengeToken) {
          this.errorMessage = 'İki adımlı doğrulama başlatılamadı. Lütfen yeniden giriş yapın.';
          return;
        }

        this.mfaChallengeToken = result.mfaChallengeToken;
        if (result.mfaEnrollmentRequired) {
          const setup = await this.auth.startMfaSetup(this.mfaChallengeToken, this.selectedProduct);
          this.mfaSecret = setup.secret;
          this.mfaOtpAuthUri = setup.otpAuthUri;
          this.mfaSetupToken = setup.setupToken;
          this.mfaStage = 'setup';
        } else {
          this.mfaStage = 'verify';
        }
      }
    } catch (error) {
      this.errorMessage = this.getErrorMessage(error);
    } finally {
      this.isSubmitting = false;
      this.changeDetector.markForCheck();
    }
  }

  async submitMfa(): Promise<void> {
    if (this.isSubmitting || !this.mfaChallengeToken || this.mfaCode.trim().length !== 6) return;
    this.isSubmitting = true;
    this.errorMessage = '';
    try {
      if (this.mfaStage === 'setup') {
        this.recoveryCodes = await this.auth.enableMfa(
          this.selectedProduct,
          this.mfaChallengeToken,
          this.mfaSetupToken,
          this.mfaCode.trim()
        );
        this.mfaCode = '';
        this.mfaStage = 'recovery';
      } else {
        await this.auth.verifyMfa(this.selectedProduct, this.mfaChallengeToken, this.mfaCode.trim());
        this.clearMfaState();
      }
    } catch (error) {
      this.errorMessage = this.getErrorMessage(error);
    } finally {
      this.isSubmitting = false;
      this.changeDetector.markForCheck();
    }
  }

  cancelMfa(): void {
    this.clearMfaState();
    this.errorMessage = '';
  }

  async submitRecoveryCode(): Promise<void> {
    if (this.isSubmitting || !this.mfaChallengeToken || !this.mfaRecoveryCode.trim()) return;
    this.isSubmitting = true;
    this.errorMessage = '';
    try {
      await this.auth.verifyMfa(
        this.selectedProduct,
        this.mfaChallengeToken,
        null,
        this.mfaRecoveryCode.trim()
      );
      this.clearMfaState();
    } catch (error) {
      this.errorMessage = this.getErrorMessage(error);
    } finally {
      this.isSubmitting = false;
      this.changeDetector.markForCheck();
    }
  }

  finishMfaEnrollment(): void {
    this.clearMfaState();
  }

  async switchProduct(product: StaffProduct): Promise<void> {
    if (product === this.auth.activeProduct()) return;
    if (!await this.canLeaveCoachingWorkspace()) return;
    this.switchError = '';
    try {
      await this.auth.switchProduct(product);
      this.rememberWorkspace();
    } catch (error) {
      const message = this.getErrorMessage(error);
      const code = error instanceof HttpErrorResponse
        ? (error.error as { code?: string } | null)?.code
        : undefined;
      this.switchError = code === 'Auth.MfaRequired' || message.toLocaleLowerCase('tr').includes('iki adımlı')
        ? 'Bu kurum hesabı için yeniden giriş yapıp iki adımlı doğrulamayı tamamlayın. Açık oturumunuz korunuyor.'
        : message;
      this.changeDetector.markForCheck();
    }
  }

  async logout(): Promise<void> {
    if (!await this.canLeaveCoachingWorkspace()) return;
    await this.auth.logout();
    this.learningAccess.set('asking');
    this.closeTopPanels();
    this.email = '';
    this.password = '';
    this.rememberMe = false;
  }

  private getErrorMessage(error: unknown): string {
    if (error instanceof HttpErrorResponse) {
      const payload = error.error as { description?: string; message?: string; detail?: string } | null;
      return payload?.description ?? payload?.message ?? payload?.detail
        ?? 'İşlem tamamlanamadı. Bilgilerinizi kontrol edip tekrar deneyin.';
    }
    return error instanceof Error
      ? error.message
      : 'İşlem tamamlanamadı. Bilgilerinizi kontrol edip tekrar deneyin.';
  }

  private clearMfaState(): void {
    this.mfaChallengeToken = null;
    this.mfaSetupToken = '';
    this.mfaSecret = '';
    this.mfaOtpAuthUri = '';
    this.mfaCode = '';
    this.mfaRecoveryCode = '';
    this.recoveryCodes = [];
    this.mfaStage = 'none';
  }
}
