import { Component, computed, inject, signal, effect, PLATFORM_ID, HostListener, ChangeDetectionStrategy } from '@angular/core';
import { CommonModule, isPlatformBrowser } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { IdentityService, UserDto, UserProfileDto } from '../../../../core/services/identity.service';
import { ToasterService } from '../../../../core/services/toaster.service';
import { CreateUserModalComponent } from '../../components/create-user-modal/create-user-modal';
import { EditUserModalComponent } from '../../components/edit-user-modal/edit-user-modal';
import { ChangePasswordModalComponent } from '../../components/change-password-modal/change-password-modal';
import { UserDetailsModalComponent } from '../../components/user-details-modal/user-details-modal';
import { RoleManagementModalComponent } from '../../components/role-management-modal/role-management-modal';
import { AuthService, hasRequiredAccess } from '../../../../core/auth/auth.service';
import { ADMIN_PERMISSIONS } from '../../../../core/auth/permissions';
import { getAdminErrorMessage } from '../../../../core/auth/admin-error-message';
import { productRoleLabel, roleName, userProductRoles } from '../../../../core/services/user-product-roles';

@Component({
  selector: 'app-user-list',
  standalone: true,
  imports: [CommonModule, FormsModule, CreateUserModalComponent, EditUserModalComponent, ChangePasswordModalComponent, UserDetailsModalComponent, RoleManagementModalComponent],
  templateUrl: './user-list.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./user-list.scss']
})
export class UserListComponent {
  readonly userProductRoles = userProductRoles;
  readonly productRoleLabel = productRoleLabel;
  private identityService = inject(IdentityService);
  private toaster = inject(ToasterService);
  private platformId = inject(PLATFORM_ID);
  private authService = inject(AuthService);
  private router = inject(Router);
  private can = (permission: string) => computed(() =>
    hasRequiredAccess(this.authService.userProfile(), permission, 'SystemAdmin'));
  canCreate = this.can(ADMIN_PERMISSIONS.usersCreate);
  canEdit = this.can(ADMIN_PERMISSIONS.usersEdit);
  canDelete = this.can(ADMIN_PERMISSIONS.usersDelete);
  canErase = this.can(ADMIN_PERMISSIONS.privacyManage);
  canChangePassword = this.can(ADMIN_PERMISSIONS.usersChangePassword);
  canActivate = this.can(ADMIN_PERMISSIONS.usersActivate);
  canConfirmEmail = this.can(ADMIN_PERMISSIONS.usersConfirmEmail);

  // State
  users = signal<UserDto[]>([]);
  totalCount = signal(0);
  loading = signal(false);

  // Filters
  currentPage = signal(1);
  pageSize = signal(10);
  searchTerm = signal('');
  selectedRole = signal<string>('');
  selectedStatus = signal<boolean | null>(null);
  /** Erased accounts keep an empty row; the list shows them only when asked. */
  showErased = signal(false);

  showCreateModal = signal(false);
  showEditModal = signal(false);
  showPasswordModal = signal(false);
  showDetailsModal = signal(false);
  showRoleModal = signal(false);
  userToEdit = signal<UserProfileDto | null>(null);
  userForPasswordChange = signal<UserDto | null>(null);
  userForRoleManagement = signal<UserDto | null>(null);
  selectedUserId = signal<string | null>(null);
  openMenuId = signal<string | null>(null);

  constructor() {
    // Only fetch data in browser (SSR has no token)
    if (isPlatformBrowser(this.platformId)) {
      this.loadRoles();
      effect(() => {
        this.loadUsers();
      });
    }
  }



  statuses: { value: boolean | null | 'erased'; label: string }[] = [
    { value: null, label: 'Durum: Tümü' },
    { value: true, label: 'Aktif' },
    { value: false, label: 'Pasif' },
    { value: 'erased', label: 'Silinmiş hesaplar' }
  ];

  // Filter Options
  private defaultRoles = [
    { value: 'Student', label: 'Öğrenci' },
    { value: 'Teacher', label: 'Öğretmen' },
    { value: 'InstitutionAdmin', label: 'Kurum yöneticisi' },
    { value: 'InstitutionOwner', label: 'Kurum sahibi' },
    { value: 'Parent', label: 'Veli' },
    { value: 'Editor', label: 'Editör' },
    { value: 'SystemAdmin', label: 'Sistem yöneticisi' }
  ];

  roleOptions = signal<{ value: string, label: string }[]>([
    { value: '', label: 'Tüm roller' },
    ...this.defaultRoles
  ]);

  loadRoles() {
    this.identityService.getAllRoles().subscribe({
      next: (roles) => {
        if (roles && roles.length > 0) {
          const dynamicRoles = roles.map(r => ({ value: r.name, label: roleName(r.name) }));

          const mergedMap = new Map();
          dynamicRoles.forEach(r => mergedMap.set(r.value, r));
          this.defaultRoles.forEach(r => mergedMap.set(r.value, r));

          this.roleOptions.set([{ value: '', label: 'Tüm roller' }, ...Array.from(mergedMap.values())]);
        } else {
          this.roleOptions.set([{ value: '', label: 'Tüm roller' }, ...this.defaultRoles]);
        }
      },
      error: (err) => {
        console.error('Failed to load roles', err);
        this.roleOptions.set([{ value: '', label: 'Tüm roller' }, ...this.defaultRoles]);
      }
    });
  }

  loadUsers() {
    this.loading.set(true);
    this.identityService.getAllUsers(
      this.currentPage(),
      this.pageSize(),
      this.searchTerm(),
      this.selectedRole() || undefined,
      this.selectedStatus() ?? undefined,
      undefined,
      this.showErased()
    ).subscribe({
      next: (res) => {
        this.users.set(res.items);
        this.totalCount.set(res.totalCount);
        this.loading.set(false);
      },
      error: (err) => {
        console.error('Error loading users', err);
        this.loading.set(false);
      }
    });
  }

  onSearch(event: any) {
    this.searchTerm.set(event.target.value);
    this.currentPage.set(1); // Reset to first page on search
  }

  onRoleChange(event: any) {
    this.selectedRole.set(event.target.value);
    this.currentPage.set(1);
  }

  onStatusChange(event: any) {
    const val = event.target.value;
    this.showErased.set(val === 'erased');
    const boolVal = val === 'null' || val === 'erased' ? null : val === 'true';
    this.selectedStatus.set(boolVal);
    this.currentPage.set(1);
  }

  onPageSizeChange(event: any) {
    this.pageSize.set(Number(event.target.value));
    this.currentPage.set(1);
  }

  openCreateModal() {
    this.showCreateModal.set(true);
  }

  onModalClose(saved: boolean) {
    this.showCreateModal.set(false);
    if (saved) {
      this.loadUsers();
    }
  }

  onEditModalClose(saved: boolean) {
    this.showEditModal.set(false);
    this.userToEdit.set(null);
    if (saved) {
      this.loadUsers();
    }
  }

  onPasswordModalClose(_saved: boolean) {
    this.showPasswordModal.set(false);
    this.userForPasswordChange.set(null);
  }

  openPasswordModal(user: UserDto) {
    this.userForPasswordChange.set(user);
    this.showPasswordModal.set(true);
    this.openMenuId.set(null);
  }

  openDetailsModal(userId: string) {
    this.selectedUserId.set(userId);
    this.showDetailsModal.set(true);
    this.openMenuId.set(null);
  }

  onDetailsModalClose() {
    this.showDetailsModal.set(false);
    this.selectedUserId.set(null);
  }

  openRoleModal(user: UserDto) {
    this.userForRoleManagement.set(user);
    this.showRoleModal.set(true);
    this.openMenuId.set(null);
  }

  onRoleModalClose(changed: boolean) {
    this.showRoleModal.set(false);
    this.userForRoleManagement.set(null);
    if (changed) {
      this.loadUsers();
    }
  }

  toggleMenu(userId: string, event: Event) {
    event.stopPropagation();
    if (this.openMenuId() === userId) {
      this.openMenuId.set(null);
    } else {
      this.openMenuId.set(userId);
    }
  }

  @HostListener('document:click')
  closeMenu() {
    this.openMenuId.set(null);
  }

  async deleteUser(userId: string) {
    const confirmed = await this.toaster.confirm(
      'Kullanıcıyı pasif duruma getirmek istediğinize emin misiniz?',
      { title: 'Kullanıcıyı Pasif Yap', confirmText: 'Evet, pasif yap' }
    );

    if (confirmed) {
      this.identityService.deactivateUser(userId).subscribe({
        next: () => {
          this.users.update(users => users.map(u =>
            u.userId === userId ? { ...u, isActive: false } : u
          ));
          this.openMenuId.set(null);
          this.toaster.success('Kullanıcı pasif duruma getirildi');
        },
        error: (err) => {
          console.error('Delete failed', err);
          this.toaster.error(getAdminErrorMessage(err, 'İşlem başarısız oldu', true));
        }
      });
    }
  }

  async activateUser(userId: string) {
    const confirmed = await this.toaster.confirm(
      'Kullanıcıyı tekrar aktif hale getirmek istediğinize emin misiniz?',
      { title: 'Kullanıcıyı Aktif Yap', confirmText: 'Evet, aktif yap' }
    );

    if (confirmed) {
      this.identityService.activateUser(userId).subscribe({
        next: () => {
          this.users.update(users => users.map(u =>
            u.userId === userId ? { ...u, isActive: true } : u
          ));
          this.openMenuId.set(null);
          this.toaster.success('Kullanıcı aktif hale getirildi');
        },
        error: (err) => {
          console.error('Activate failed', err);
          this.toaster.error(getAdminErrorMessage(err, 'İşlem başarısız oldu', true));
        }
      });
    }
  }

  async confirmUserEmail(userId: string) {
    const confirmed = await this.toaster.confirm(
      'Kullanıcının e-postasını manuel olarak doğrulamak istediğinize emin misiniz?',
      { title: 'E-postayı doğrula', confirmText: 'Evet, doğrula' }
    );

    if (confirmed) {
      this.identityService.confirmEmail(userId).subscribe({
        next: () => {
          this.users.update(users => users.map(u =>
            u.userId === userId ? { ...u, emailConfirmed: true } : u
          ));
          this.openMenuId.set(null);
          this.toaster.success('E-posta doğrulandı.');
        },
        error: (err) => {
          console.error('Email confirmation failed', err);
          this.toaster.error(getAdminErrorMessage(err, 'İşlem başarısız oldu', true));
        }
      });
    }
  }

  /**
   * 16.11.2026: "Kalıcı Sil" removed the account row only and left the user's records in every other service behind.
   * It now opens an erasure request; the erasure itself is started on the "Veri talepleri" page once every service
   * has reported what it holds.
   */
  async eraseUser(user: UserDto) {
    this.openMenuId.set(null);
    const reason = await this.toaster.prompt(
      `${user.fullName || user.email} hesabı ve bu kullanıcıya ait veriler (çalışma planları, sınavlar, okuma kayıtları, `
      + 'bildirimler, bağlantılar) bütün ürünlerden silinir. Onaylanmış ödeme kayıtları yasal süre boyunca saklanır. '
      + 'Bu işlem geri alınamaz. Gerekçeyi yazın:',
      '',
      { title: 'Hesabı ve verilerini sil', confirmText: 'Silme talebini aç', placeholder: 'Gerekçe', multiline: true }
    );
    const trimmed = reason?.trim() ?? '';
    if (reason === null) return;
    if (trimmed.length < 3) {
      this.toaster.error('Gerekçe yazılmadan silme talebi açılamaz.');
      return;
    }

    this.identityService.openErasureForUser(user.userId, trimmed).subscribe({
      next: () => {
        this.toaster.success(
          'Silme talebi açıldı. Servislerin değerlendirmesi bitince "Veri talepleri" sayfasından silmeyi başlatın.',
          { duration: 10000 }
        );
        void this.router.navigate(['/dashboard/identity/privacy-requests']);
      },
      error: (err) => this.toaster.error(getAdminErrorMessage(err, 'Silme talebi açılamadı', true))
    });
  }

  editUser(user: UserDto) {
    this.openMenuId.set(null);
    this.identityService.getUserById(user.userId).subscribe({
      next: profile => {
        this.userToEdit.set(profile);
        this.showEditModal.set(true);
      },
      error: () => this.toaster.error('Kullanıcı profili yüklenemedi. Sayfayı yenileyip yeniden deneyin.')
    });
  }

  changePage(page: number) {
    if (page < 1 || page > this.totalPages) return;
    this.currentPage.set(page);
  }

  get totalPages() {
    return Math.ceil(this.totalCount() / this.pageSize());
  }

  // Helper for pagination array
  get pagesArray() {
    const total = this.totalPages;
    const current = this.currentPage();
    const delta = 2; // Show 2 pages around current

    // Simple logic for now, could be smarter
    let pages = [];
    for (let i = 1; i <= total; i++) {
      if (i === 1 || i === total || (i >= current - delta && i <= current + delta)) {
        pages.push(i);
      } else if (pages[pages.length - 1] !== '...') {
        pages.push('...');
      }
    }
    return pages;
  }
}
