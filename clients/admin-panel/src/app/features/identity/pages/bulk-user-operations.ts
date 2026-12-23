import { saveCsvAsXlsx, spreadsheetAsCsvFile } from '../../../shared/spreadsheet';
import { CommonModule, isPlatformBrowser } from '@angular/common';
import { Component, PLATFORM_ID, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import { AuthService } from '../../../core/auth/auth.service';
import { ADMIN_PERMISSIONS } from '../../../core/auth/permissions';
import {
  BulkUserOperationResult,
  IdentityService,
  UserDto
} from '../../../core/services/identity.service';
import { ToasterService } from '../../../core/services/toaster.service';
import { getAdminErrorMessage } from '../../../core/auth/admin-error-message';
import { productRoleLabel, RoleProduct, userProductRoles } from '../../../core/services/user-product-roles';

const MAX_IMPORT_BYTES = 5 * 1024 * 1024;

@Component({
  selector: 'app-bulk-user-operations',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <section class="space-y-6" aria-labelledby="bulk-users-title">
      <header>
        <p class="text-sm font-medium text-(--ui-brand-text)">Kimlik yönetimi</p>
        <h1 id="bulk-users-title" class="mt-1 text-2xl font-bold text-(--ui-text)">Toplu kullanıcı işlemleri</h1>
        <p class="mt-2 max-w-3xl text-sm text-(--ui-text-muted)">Kullanıcıları Excel dosyasıyla güvenli biçimde içe veya dışa aktarın; seçili kullanıcılara tek seferde rol atayın.</p>
      </header>

      @if (error()) {
        <div role="alert" class="rounded-lg border border-(--ui-danger-soft) bg-(--ui-danger-soft) p-4 text-sm text-(--ui-danger)">{{ error() }}</div>
      }

      <div class="grid grid-cols-1 gap-6 xl:grid-cols-2">
        @if (canImport()) {
          <section class="data-card space-y-4" aria-labelledby="bulk-import-title">
            <div><h2 id="bulk-import-title" class="text-lg font-semibold text-(--ui-text)">Excel içe aktar</h2><p class="muted">Her satır yeni bir kullanıcı daveti oluşturur. Parola panelde tutulmaz.</p></div>
            <div class="flex flex-wrap gap-3">
              <button type="button" class="secondary" (click)="downloadTemplate()" [disabled]="busy()">Şablonu indir</button>
              <label class="secondary cursor-pointer">Excel dosyası seç<input #fileInput type="file" accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" class="sr-only" (change)="selectFile($event)" /></label>
              @if (selectedFile()) { <span class="muted self-center">{{ selectedFile()?.name }}</span> }
            </div>
            <p class="text-xs text-(--ui-text-muted)">UTF-8, en fazla 5 MB ve 1.000 satır. Sütunlar: firstName, lastName, email, phoneNumber, role.</p>
            <button type="button" class="primary" (click)="importUsers()" [disabled]="busy() || !selectedFile()">{{ importing() ? 'İçe aktarılıyor…' : 'Kullanıcıları içe aktar' }}</button>
            @if (importResult(); as result) { <div class="result-card"><strong>İçe aktarma sonucu</strong><p class="muted">Başarılı: {{ result.succeeded }}, Başarısız: {{ result.failed }}</p><ul class="error-list">@for (item of result.errors; track item) { <li>{{ item }}</li> }</ul></div> }
          </section>
        }

        @if (canView()) {
          <section class="data-card space-y-4" aria-labelledby="bulk-export-title">
            <div><h2 id="bulk-export-title" class="text-lg font-semibold text-(--ui-text)">Excel dışa aktar</h2><p class="muted">Yetkiniz dahilindeki kullanıcı alanları UTF-8 CSV olarak indirilir.</p></div>
            <div class="grid grid-cols-1 gap-3 sm:grid-cols-3">
              <label>Arama<input [(ngModel)]="exportSearch" name="exportSearch" maxlength="100" placeholder="Ad veya e-posta" /></label>
              <label>Rol<select [(ngModel)]="exportRole" name="exportRole"><option value="">Tüm roller</option>@for (role of roles(); track role) { <option [value]="role">{{ role }}</option> }</select></label>
              <label>Durum<select [(ngModel)]="exportStatus" name="exportStatus"><option value="">Tümü</option><option value="true">Aktif</option><option value="false">Pasif</option></select></label>
            </div>
            <button type="button" class="primary" (click)="exportUsers()" [disabled]="busy()">{{ exporting() ? 'Dışa aktarılıyor…' : 'Excel indir' }}</button>
          </section>
        }
      </div>

      @if (canEdit()) {
        <section class="data-card space-y-4" aria-labelledby="bulk-role-title">
          <div><h2 id="bulk-role-title" class="text-lg font-semibold text-(--ui-text)">Toplu rol ataması</h2><p class="muted">İşlem yalnızca seçilen servisin rollerini değiştirir; diğer servisin rolleri korunur. Rol ataması sunucuda MFA ve SystemAdmin politikalarıyla doğrulanır. Liste seçimleri en fazla 100 kullanıcıyla sınırlıdır.</p></div>
          <label>Rolün ekleneceği servis<select [(ngModel)]="assignmentProduct" [disabled]="busy()"><option value="">Servis seçin</option><option value="coaching">Koçluk</option><option value="speed-reading">Hızlı Okuma</option></select></label>
          <form (ngSubmit)="loadUsers()" class="grid grid-cols-1 gap-3 md:grid-cols-[minmax(0,1fr)_minmax(0,14rem)_auto] md:items-end">
            <label>Arama<input [(ngModel)]="userSearch" name="userSearch" maxlength="100" placeholder="Ad veya e-posta" /></label>
            <label>Rol<select [(ngModel)]="userRoleFilter" name="userRoleFilter"><option value="">Tüm roller</option>@for (role of roles(); track role) { <option [value]="role">{{ role }}</option> }</select></label>
            <button type="submit" class="secondary" [disabled]="loadingUsers()">{{ loadingUsers() ? 'Yükleniyor…' : 'Kullanıcıları yükle' }}</button>
          </form>
          <div class="flex flex-wrap items-center gap-3 text-sm"><button type="button" class="secondary" (click)="toggleAll()" [disabled]="users().length === 0">{{ allSelected() ? 'Tümünü kaldır' : 'Tümünü seç' }}</button><span class="muted">{{ selectedUserIds().length }} kullanıcı seçildi</span></div>
          <div class="overflow-x-auto"><table class="data-table"><thead><tr><th><span class="sr-only">Seç</span></th><th>E-posta</th><th>Ad soyad</th><th>Roller</th></tr></thead><tbody>@for (user of users(); track user.userId) { <tr><td><input type="checkbox" [checked]="isSelected(user.userId)" (change)="toggleUser(user.userId)" [attr.aria-label]="user.email + ' seç'" /></td><td>{{ user.email }}</td><td>{{ user.fullName }}</td><td>@for (assignment of userProductRoles(user); track assignment.role + ':' + assignment.product) { <span class="block">{{ productRoleLabel(assignment) }}</span> } @empty { Rol atanmadı }</td></tr> } @empty { <tr><td colspan="4" class="empty">Kullanıcı listesi boş.</td></tr> }</tbody></table></div>
          <div class="grid grid-cols-1 gap-3 md:grid-cols-[minmax(0,14rem)_auto_auto] md:items-end"><label>Atanacak rol<select [(ngModel)]="assignmentRole" name="assignmentRole" [disabled]="busy()"><option value="">Rol seçin</option>@for (role of serviceRoles(); track role) { <option [value]="role">{{ role }}</option> }</select></label><label class="check"><input type="checkbox" [(ngModel)]="removeExistingRoles" name="removeExistingRoles" [disabled]="busy()" /> Seçilen servisin mevcut rollerini kaldır</label><button type="button" class="primary" (click)="assignRole()" [disabled]="busy() || selectedUserIds().length === 0 || !assignmentRole || !assignmentProduct">{{ assigning() ? 'Atanıyor…' : 'Seçili kullanıcılara ata' }}</button></div>
          @if (assignmentResult(); as result) { <div class="result-card"><strong>Rol atama sonucu</strong><p class="muted">Başarılı: {{ result.succeeded }}, Başarısız: {{ result.failed }}</p><ul class="error-list">@for (item of result.errors; track item) { <li>{{ item }}</li> }</ul></div> }
        </section>
      }
    </section>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`
    .data-card, .result-card { border: 1px solid var(--ui-border); border-radius: .75rem; background: var(--ui-surface); padding: 1rem; }
    .result-card { background: var(--ui-surface-muted); }
    .muted { font-size: .875rem; color: var(--ui-text-muted); }
    label { display: grid; gap: .35rem; font-size: .875rem; font-weight: 500; color: var(--ui-text); }
    input:not([type="checkbox"]):not([type="file"]), select { width: 100%; border: 1px solid var(--ui-border-strong); border-radius: .5rem; padding: .5rem .75rem; background: transparent; font-weight: 400; }
    .primary, .secondary { border-radius: .5rem; padding: .55rem .85rem; font-size: .875rem; font-weight: 600; }
    .primary { background: var(--ui-brand); color: var(--ui-brand-contrast); } .primary:disabled, .secondary:disabled { opacity: .5; }
    .secondary { border: 1px solid var(--ui-border-strong); color: var(--ui-text); background: var(--ui-surface); }
    .check { display: flex; align-items: center; gap: .5rem; white-space: nowrap; } .check input { width: 1rem; height: 1rem; }
    .data-table { width: 100%; text-align: left; font-size: .875rem; } .data-table th { border-bottom: 1px solid var(--ui-border); padding: .5rem .75rem; font-size: .75rem; color: var(--ui-text-muted); } .data-table td { border-bottom: 1px solid var(--ui-border); padding: .5rem .75rem; }
    .empty { padding: 1.25rem 0; text-align: center; color: var(--ui-text-muted); } .error-list { margin-top: .5rem; max-height: 10rem; overflow-y: auto; color: var(--ui-danger); font-size: .8rem; }
  `]
})
export class BulkUserOperationsComponent {
  readonly productRoleLabel = productRoleLabel;
  readonly userProductRoles = userProductRoles;
  readonly serviceRoles = computed(() => this.roles().filter(role => role !== 'SystemAdmin'));
  private readonly identityService = inject(IdentityService);
  private readonly authService = inject(AuthService);
  private readonly toaster = inject(ToasterService);
  private readonly platformId = inject(PLATFORM_ID);

  readonly canView = computed(() => this.authService.hasPermission(ADMIN_PERMISSIONS.usersView));
  readonly canImport = computed(() => this.authService.hasPermission(ADMIN_PERMISSIONS.usersCreate));
  readonly canEdit = computed(() => this.authService.hasPermission(ADMIN_PERMISSIONS.usersEdit));
  readonly roles = signal<string[]>([]);
  readonly users = signal<UserDto[]>([]);
  readonly selectedUserIds = signal<string[]>([]);
  readonly selectedFile = signal<File | null>(null);
  readonly importResult = signal<BulkUserOperationResult | null>(null);
  readonly assignmentResult = signal<BulkUserOperationResult | null>(null);
  readonly loadingUsers = signal(false);
  readonly importing = signal(false);
  readonly exporting = signal(false);
  readonly assigning = signal(false);
  readonly error = signal('');

  exportSearch = '';
  exportRole = '';
  exportStatus = '';
  userSearch = '';
  userRoleFilter = '';
  assignmentRole = '';
  assignmentProduct: RoleProduct | '' = '';
  removeExistingRoles = false;

  constructor() {
    if (isPlatformBrowser(this.platformId)) {
      this.loadRoles();
      if (this.canEdit()) this.loadUsers();
    }
  }

  busy(): boolean {
    return this.importing() || this.exporting() || this.assigning();
  }

  allSelected(): boolean {
    const users = this.users();
    return users.length > 0 && users.every(user => this.isSelected(user.userId));
  }

  loadRoles(): void {
    this.identityService.getRoles().subscribe({
      next: roles => this.roles.set(roles.filter(role => role.trim().length > 0)),
      error: () => this.error.set('Roller yüklenemedi. Sayfayı yenileyip yeniden deneyin.')
    });
  }

  loadUsers(): void {
    this.loadingUsers.set(true);
    this.assignmentResult.set(null);
    this.identityService.getAllUsers(1, 100, this.userSearch.trim(), this.userRoleFilter || undefined).pipe(
      finalize(() => this.loadingUsers.set(false))
    ).subscribe({
      next: page => {
        this.users.set(page.items);
        this.selectedUserIds.set([]);
      },
      error: () => this.error.set('Kullanıcılar yüklenemedi. Sayfayı yenileyip yeniden deneyin.')
    });
  }

  async selectFile(event: Event): Promise<void> {
    const file = (event.target as HTMLInputElement).files?.[0] ?? null;
    if (!file) return;
    if (!file.name.toLowerCase().endsWith('.xlsx') || file.size > MAX_IMPORT_BYTES) {
      this.selectedFile.set(null);
      this.error.set('Yalnızca 5 MB boyutuna kadar Excel (.xlsx) dosyası seçilebilir.');
      return;
    }
    this.error.set('');
    this.importResult.set(null);
    // 07.12.2026: the identity service still reads CSV; the Excel file is converted in the browser.
    try { this.selectedFile.set(await spreadsheetAsCsvFile(file, ',', true)); }
    catch { this.selectedFile.set(null); this.error.set('Excel dosyası okunamadı.'); }
  }

  downloadTemplate(): void {
    this.identityService.getBulkUserImportTemplate().subscribe({
      next: blob => void saveCsvAsXlsx(blob, 'kullanici-aktarim-sablonu.xlsx', 'Kullanıcılar'),
      error: () => this.error.set('Excel şablonu indirilemedi.')
    });
  }

  async importUsers(): Promise<void> {
    const file = this.selectedFile();
    if (!file || this.busy()) return;
    if (!await this.toaster.confirm('Excel dosyasındaki kullanıcılar oluşturulsun mu?', { title: 'Toplu içe aktarma' })) return;

    this.importing.set(true);
    this.error.set('');
    this.identityService.importUsers(file).pipe(finalize(() => this.importing.set(false))).subscribe({
      next: result => {
        this.importResult.set(result);
        this.selectedFile.set(null);
        this.toaster.success(`İçe aktarma tamamlandı: ${result.succeeded} başarılı, ${result.failed} başarısız.`);
      },
      error: err => this.error.set(getAdminErrorMessage(err, 'Kullanıcılar içe aktarılamadı; Excel dosyasını ve yetkinizi kontrol edin.', true))
    });
  }

  exportUsers(): void {
    if (this.busy()) return;
    const isActive = this.exportStatus === '' ? undefined : this.exportStatus === 'true';
    this.exporting.set(true);
    this.identityService.exportUsers(this.exportSearch.trim(), this.exportRole, isActive).pipe(
      finalize(() => this.exporting.set(false))
    ).subscribe({
      next: blob => void saveCsvAsXlsx(blob, `kullanicilar-${new Date().toISOString().slice(0, 10)}.xlsx`, 'Kullanıcılar'),
      error: err => this.error.set(getAdminErrorMessage(err, 'Kullanıcılar dışa aktarılamadı; yetkinizi kontrol edin.'))
    });
  }

  toggleUser(userId: string): void {
    this.selectedUserIds.update(ids => ids.includes(userId) ? ids.filter(id => id !== userId) : [...ids, userId]);
  }

  toggleAll(): void {
    this.selectedUserIds.set(this.allSelected() ? [] : this.users().map(user => user.userId));
  }

  isSelected(userId: string): boolean {
    return this.selectedUserIds().includes(userId);
  }

  async assignRole(): Promise<void> {
    const userIds = this.selectedUserIds();
    const product = this.assignmentProduct;
    const role = this.assignmentRole;
    const removeExisting = this.removeExistingRoles;
    if (!role || role === 'SystemAdmin' || !product || userIds.length === 0 || this.busy()) return;
    const label = productRoleLabel({ role, product });
    if (!await this.toaster.confirm(`${userIds.length} kullanıcı için ${label} rolü uygulansın mı?${removeExisting ? ' Yalnızca bu servisin mevcut rolleri kaldırılacak.' : ''}`, { title: 'Toplu rol ataması' })) return;
    if (this.busy()) return;

    this.assigning.set(true);
    this.error.set('');
    this.identityService.assignBulkRole(userIds, role, removeExisting, product).pipe(
      finalize(() => this.assigning.set(false))
    ).subscribe({
      next: result => {
        this.loadUsers();
        this.assignmentResult.set(result);
        this.toaster.success(`Rol ataması tamamlandı: ${result.succeeded} başarılı, ${result.failed} başarısız.`);
      },
      error: err => this.error.set(getAdminErrorMessage(err, 'Toplu rol ataması yapılamadı; yetkinizi ve seçilen rolü kontrol edin.', true))
    });
  }

  private download(blob: Blob, filename: string): void {
    if (!isPlatformBrowser(this.platformId)) return;
    const url = URL.createObjectURL(blob);
    const anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = filename;
    anchor.click();
    window.setTimeout(() => URL.revokeObjectURL(url), 0);
  }
}
