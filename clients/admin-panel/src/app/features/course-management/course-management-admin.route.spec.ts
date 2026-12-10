import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '../../core/auth/auth.service';
import { permissionGuard } from '../../core/auth/auth.guard';
import { ToasterService } from '../../core/services/toaster.service';
import { LayoutService } from '../dashboard/services/layout.service';
import { DASHBOARD_ROUTES } from '../dashboard/dashboard.routes';
import { SidebarComponent } from '../dashboard/layout/sidebar/sidebar';

describe('Course Management admin entry points', () => {
  afterEach(() => TestBed.resetTestingModule());

  it('requires the SystemAdmin role and loads the admin screens lazily', () => {
    for (const path of ['maxkampus/overview', 'maxkampus/site/:view', 'forms/:tab', 'forms/:site/:tab']) {
      const route = DASHBOARD_ROUTES.find(candidate => candidate.path === path);
      expect(route?.canActivate).toContain(permissionGuard);
      expect(route?.data?.['role']).toBe('SystemAdmin');
      expect(route?.loadComponent).toBeTypeOf('function');
    }
    expect(DASHBOARD_ROUTES.find(candidate => candidate.path === 'maxkampus/site/:view')?.data?.['site']).toBe('maxkampus');
    expect(DASHBOARD_ROUTES.find(candidate => candidate.path === 'course-management')?.redirectTo).toBe('maxkampus/overview');
    // 28.11.2026: the old maxkampüs inbox addresses lead to the shared İletişim ve bülten screen.
    expect(DASHBOARD_ROUTES.find(candidate => candidate.path === 'maxkampus/messages')?.redirectTo).toBe('forms/maxkampus/messages');
  });

  it('shows the maxkampüs menu to the system admin only', () => {
    const profile = signal<{ roles: string[]; permissions: string[] }>({ roles: ['InstitutionAdmin'], permissions: [] });
    TestBed.configureTestingModule({
      imports: [SidebarComponent],
      providers: [
        { provide: AuthService, useValue: { userProfile: profile, hasPermission: () => false } },
        { provide: ToasterService, useValue: { confirm: vi.fn() } },
        { provide: LayoutService, useValue: { isSidebarCollapsed: signal(false), toggleSidebar: vi.fn() } }
      ]
    });

    const component = TestBed.createComponent(SidebarComponent).componentInstance;
    // 10.12.2026: the product (overview, panel notices) and maxkampus.com's pages are two menus.
    const menu = () => component.menuItems().find(item => item.label === 'Kurs Yönetimi');
    const site = () => component.menuItems().find(item => item.label === 'maxkampüs sitesi');

    expect(menu()).toBeUndefined();
    expect(site()).toBeUndefined();
    // The administrative menus sit under the management permissions every admin has.
    profile.set({ roles: ['InstitutionAdmin'], permissions: ['Permissions.Users.View'] });
    expect(menu()).toBeUndefined();
    profile.set({ roles: ['SystemAdmin'], permissions: ['Permissions.Users.View'] });
    const routes = menu()?.children?.map((child: { route?: string }) => child.route) ?? [];
    expect(routes).toEqual(['/dashboard/maxkampus/overview', '/dashboard/maxkampus/site/notices']);
    expect(site()?.children?.map((child: { route?: string }) => child.route)).toContain('/dashboard/maxkampus/site/blog');
    // 28.11.2026: contact messages and the newsletter of all four sites moved to İletişim ve bülten.
    expect(routes).not.toContain('/dashboard/maxkampus/messages');
    const forms = component.menuItems().find(item => item.label === 'İletişim ve bülten');
    expect(forms?.children?.map((child: { route?: string }) => child.route))
      .toEqual(['/dashboard/forms/messages', '/dashboard/forms/subscribers', '/dashboard/forms/campaigns']);
  });
});
