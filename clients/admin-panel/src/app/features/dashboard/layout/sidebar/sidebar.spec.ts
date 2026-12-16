import { signal } from '@angular/core';
import { provideRouter } from '@angular/router';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '../../../../core/auth/auth.service';
import { ADMIN_PERMISSIONS } from '../../../../core/auth/permissions';
import { ToasterService } from '../../../../core/services/toaster.service';
import { LayoutService } from '../../services/layout.service';
import { MENU_GROUPS, SidebarComponent } from './sidebar';
import { IDENTITY_ROUTES } from '../../../identity/identity.routes';

describe('SidebarComponent', () => {
  it('offers curriculum management only to global content managers', () => {
    const profile = signal({roles:['SystemAdmin'],permissions:[ADMIN_PERMISSIONS.coachingView,ADMIN_PERMISSIONS.coachingContentManage] as string[]});
    TestBed.configureTestingModule({imports:[SidebarComponent],providers:[
      {provide:AuthService,useValue:{userProfile:profile,hasPermission:(p:string)=>profile().permissions.includes(p)}},
      {provide:ToasterService,useValue:{confirm:vi.fn()}},
      {provide:LayoutService,useValue:{isSidebarCollapsed:signal(false),toggleSidebar:vi.fn()}}
    ]});
    const component=TestBed.createComponent(SidebarComponent).componentInstance;
    const visible=()=>component.menuItems().some(x=>x.children?.some((child:{route?:string})=>child.route==='/dashboard/coaching/curriculum'));
    expect(visible()).toBe(true);
    profile.set({roles:['InstitutionAdmin'],permissions:[ADMIN_PERMISSIONS.coachingView,ADMIN_PERMISSIONS.coachingContentManage]});expect(visible()).toBe(false);
    profile.set({roles:['SystemAdmin'],permissions:[ADMIN_PERMISSIONS.coachingView]});expect(visible()).toBe(false);
  });
  afterEach(() => TestBed.resetTestingModule());

  // Coaching audit K3 (31.10.2026): the old parent–student page had no gateway route; parents link through the parent panel.
  it('gives every menu item and sub-item an icon (a missing icon rendered the text "undefined")', () => {
    const profile = signal({ roles: ['SystemAdmin'], permissions: Object.values(ADMIN_PERMISSIONS) as string[] });
    TestBed.configureTestingModule({ imports: [SidebarComponent], providers: [
      { provide: AuthService, useValue: { userProfile: profile, hasPermission: () => true } },
      { provide: ToasterService, useValue: { confirm: vi.fn() } },
      { provide: LayoutService, useValue: { isSidebarCollapsed: signal(false), toggleSidebar: vi.fn() } }
    ] });
    const component = TestBed.createComponent(SidebarComponent).componentInstance;
    const items = component.menuItems().flatMap(menu => [menu, ...(menu.children ?? [])]) as { label: string; icon?: string }[];
    expect(items.some(item => item.label === 'Aboneler')).toBe(true);
    expect(items.filter(item => !item.icon?.startsWith('<svg')).map(item => item.label)).toEqual([]);
  });

  it('no longer offers the removed parent–student relationships page', () => {
    const profile = signal({ roles: ['SystemAdmin'], permissions: Object.values(ADMIN_PERMISSIONS) as string[] });
    TestBed.configureTestingModule({ imports: [SidebarComponent], providers: [
      { provide: AuthService, useValue: { userProfile: profile, hasPermission: () => true } },
      { provide: ToasterService, useValue: { confirm: vi.fn() } },
      { provide: LayoutService, useValue: { isSidebarCollapsed: signal(false), toggleSidebar: vi.fn() } }
    ] });
    const component = TestBed.createComponent(SidebarComponent).componentInstance;
    const routes = component.menuItems().flatMap(menu => (menu.children ?? []).map((child: { route?: string }) => child.route));
    expect(routes).not.toContain('/dashboard/identity/parent-student-relationships');
    const children = IDENTITY_ROUTES.flatMap(route => route.children ?? [route]);
    expect(children.some(route => route.path === 'parent-student-relationships')).toBe(false);
  });

  it('shows the shared coaching catalog only to a permitted global admin', () => {
    const profile = signal<{ roles: string[]; permissions: string[] }>({ roles: ['SystemAdmin'], permissions: [ADMIN_PERMISSIONS.coachingView] });
    TestBed.configureTestingModule({
      imports: [SidebarComponent],
      providers: [
        { provide: AuthService, useValue: { userProfile: profile, hasPermission: (permission: string) => profile().permissions.includes(permission) } },
        { provide: ToasterService, useValue: { confirm: vi.fn() } },
        { provide: LayoutService, useValue: { isSidebarCollapsed: signal(false), toggleSidebar: vi.fn() } }
      ]
    });
    const component = TestBed.createComponent(SidebarComponent).componentInstance;
    const hasCatalog = () => component.menuItems().some(menu => menu.children?.some((child: { route?: string }) => child.route === '/dashboard/coaching/catalog'));
    expect(hasCatalog()).toBe(true);
    profile.set({ roles: ['InstitutionAdmin'], permissions: [ADMIN_PERMISSIONS.coachingView] });
    expect(hasCatalog()).toBe(false);
    profile.set({ roles: ['SystemAdmin'], permissions: [] });
    expect(hasCatalog()).toBe(false);
  });

  it('shows shared legal pages to SystemAdmins with the legal-management permission', () => {
    const profile = signal<{ roles: string[]; permissions: string[] }>({
      roles: ['SystemAdmin'],
      permissions: [ADMIN_PERMISSIONS.usersView, ADMIN_PERMISSIONS.privacyManage]
    });
    TestBed.configureTestingModule({
      imports: [SidebarComponent],
      providers: [
        { provide: AuthService, useValue: { userProfile: profile, hasPermission: (permission: string) => profile().permissions.includes(permission) } },
        { provide: ToasterService, useValue: { confirm: vi.fn() } },
        { provide: LayoutService, useValue: { isSidebarCollapsed: signal(false), toggleSidebar: vi.fn() } }
      ]
    });

    const component = TestBed.createComponent(SidebarComponent).componentInstance;
    const userMenu = component.menuItems().find(item => item.label === 'Kullanıcı işlemleri');

    expect(userMenu?.children?.some((item: { route?: string }) => item.route === '/dashboard/identity/legal-pages')).toBe(true);
  });

  it('keeps shared legal pages hidden without the legal-management permission', () => {
    const profile = signal<{ roles: string[]; permissions: string[] }>({ roles: ['SystemAdmin'], permissions: [ADMIN_PERMISSIONS.usersView] });
    TestBed.configureTestingModule({
      imports: [SidebarComponent],
      providers: [
        { provide: AuthService, useValue: { userProfile: profile, hasPermission: (permission: string) => profile().permissions.includes(permission) } },
        { provide: ToasterService, useValue: { confirm: vi.fn() } },
        { provide: LayoutService, useValue: { isSidebarCollapsed: signal(false), toggleSidebar: vi.fn() } }
      ]
    });

    const component = TestBed.createComponent(SidebarComponent).componentInstance;
    const userMenu = component.menuItems().find(item => item.label === 'Kullanıcı işlemleri');

    expect(userMenu?.children?.some((item: { route?: string }) => item.route === '/dashboard/identity/legal-pages')).toBe(false);
  });

  it('groups the menu under headings, with clear names and no "Site:" prefixes', () => {
    const profile = signal({ roles: ['SystemAdmin'], permissions: Object.values(ADMIN_PERMISSIONS) as string[] });
    TestBed.configureTestingModule({ imports: [SidebarComponent], providers: [
      { provide: AuthService, useValue: { userProfile: profile, hasPermission: () => true } },
      { provide: ToasterService, useValue: { confirm: vi.fn() } },
      { provide: LayoutService, useValue: { isSidebarCollapsed: signal(false), toggleSidebar: vi.fn() } }, provideRouter([])
    ] });
    const fixture = TestBed.createComponent(SidebarComponent);
    const menu = fixture.componentInstance.menuItems() as { label: string; heading?: string; children?: { label: string; route?: string }[] }[];
    expect(menu.map(item => item.label)).toEqual(MENU_GROUPS.flatMap(group => group.labels));
    expect(menu.filter(item => item.heading).map(item => `${item.heading}: ${item.label}`)).toEqual([
      'Ürünler: Koçluk', 'İçerik: Müfredat', 'Web siteleri: Kurumsal site', 'Hesaplar ve ödeme: Kullanıcı işlemleri', 'Sistem: Destek ve bildirim']);
    const children = (label: string) => menu.find(item => item.label === label)?.children?.map(child => child.label) ?? [];
    expect(children('Kurs Yönetimi')).toEqual(['Genel bakış ve kurumlar', 'Panel duyuruları']);
    expect(children('maxkampüs sitesi')).toEqual(['Ana sayfa', 'Özellikler ve adımlar', 'Müşteri yorumları', 'Sık sorulanlar', 'Blog', 'Sayfalar',
      'Fiyat sayfası', 'Menüler', 'Görseller']);
    expect(children('Müfredat')).toEqual(['Dersler, konular ve kazanımlar', 'Kazanım onay kuyruğu', 'Toplu aktarım', 'Değişiklik geçmişi',
      'Puan tahmini verileri', 'Okul ve program katalogları']);
    expect(children('Koçluk').some(label => /müfredat|kazanım|katalog|puan/i.test(label))).toBe(false);
    expect(menu.flatMap(item => [item.label, ...children(item.label)]).filter(label => label.startsWith('Site:'))).toEqual([]);
    fixture.detectChanges();
    expect([...(fixture.nativeElement as HTMLElement).querySelectorAll('h2.menu-group-heading')].map(h => h.textContent?.trim()))
      .toEqual(['Ürünler', 'İçerik', 'Web siteleri', 'Hesaplar ve ödeme', 'Sistem']);
  });

  // 16.12.2026: both pages were missing from the menu, because their routes were not in the permission list by route.
  it('shows the push and SMS settings to a SystemAdmin with the template permission only', () => {
    const profile = signal({ roles: ['SystemAdmin'], permissions: [ADMIN_PERMISSIONS.notificationTemplates] as string[] });
    TestBed.configureTestingModule({ imports: [SidebarComponent], providers: [
      { provide: AuthService, useValue: { userProfile: profile, hasPermission: (p: string) => profile().permissions.includes(p) } },
      { provide: ToasterService, useValue: { confirm: vi.fn() } },
      { provide: LayoutService, useValue: { isSidebarCollapsed: signal(false), toggleSidebar: vi.fn() } }
    ] });
    const component = TestBed.createComponent(SidebarComponent).componentInstance;
    const routes = () => component.menuItems().flatMap(menu => (menu.children ?? []).map((child: { route?: string }) => child.route));
    expect(routes()).toEqual(expect.arrayContaining(['/dashboard/notifications/push', '/dashboard/notifications/sms']));
    profile.set({ roles: ['SystemAdmin'], permissions: [ADMIN_PERMISSIONS.supportView] });
    expect(routes()).not.toContain('/dashboard/notifications/push');
    profile.set({ roles: ['Editor'], permissions: [ADMIN_PERMISSIONS.notificationTemplates] });
    expect(routes()).not.toContain('/dashboard/notifications/push');
  });

  it('shows only the groups that have something for the user (no empty headings)', () => {
    const profile = signal({ roles: ['Editor'], permissions: [ADMIN_PERMISSIONS.contentAuthor] as string[] });
    TestBed.configureTestingModule({ imports: [SidebarComponent], providers: [
      { provide: AuthService, useValue: { userProfile: profile, hasPermission: (p: string) => profile().permissions.includes(p) } },
      { provide: ToasterService, useValue: { confirm: vi.fn() } },
      { provide: LayoutService, useValue: { isSidebarCollapsed: signal(false), toggleSidebar: vi.fn() } }
    ] });
    const menu = TestBed.createComponent(SidebarComponent).componentInstance.menuItems() as { label: string; heading?: string }[];
    expect(menu.map(item => item.heading ? `${item.heading}: ${item.label}` : item.label)).toEqual(['Ana sayfa', 'İçerik: İçerik Stüdyosu', 'Yapay Zekâ']);
  });
});
