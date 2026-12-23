import { AdminRoleLabelPipe } from '../../../../shared/components/admin-role-label';
import { Component, inject, computed, signal, ChangeDetectionStrategy } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterModule } from '@angular/router';
import { DomSanitizer } from '@angular/platform-browser';
import { AuthService } from '../../../../core/auth/auth.service';
import { ADMIN_PERMISSIONS } from '../../../../core/auth/permissions';
import { ToasterService } from '../../../../core/services/toaster.service';
import { LayoutService } from '../../services/layout.service';

/**
 * The menu's groups, in order, with the top-level items each holds. An item in no group (a new one) goes to the end
 * without a heading; the template shows a group's heading above its first visible item.
 */
export const MENU_GROUPS: { heading: string; labels: string[] }[] = [
  { heading: '', labels: ['Ana sayfa'] },
  { heading: 'Ürünler', labels: ['Koçluk', 'Hızlı Okuma', 'Kurs Yönetimi', 'OnAl Site Takip'] },
  { heading: 'İçerik', labels: ['Müfredat', 'İçerik Stüdyosu', 'Yapay Zekâ'] },
  { heading: 'Web siteleri', labels: ['Kurumsal site', 'maxkampüs sitesi', 'maxöğren sitesi', 'İletişim ve bülten'] },
  { heading: 'Hesaplar ve ödeme', labels: ['Kullanıcı işlemleri', 'Abonelik ve ödeme'] },
  { heading: 'Sistem', labels: ['Destek ve bildirim', 'Sistem ayarları'] }
];

/** Orders the visible items by group and marks the first item of each group with the group's heading. */
export function groupMenu<T extends { label: string }>(items: T[]): (T & { heading?: string })[] {
  const place = (label: string): [number, number] => {
    const group = MENU_GROUPS.findIndex(g => g.labels.includes(label));
    return group < 0 ? [MENU_GROUPS.length, 0] : [group, MENU_GROUPS[group].labels.indexOf(label)];
  };
  const ordered = [...items].sort((a, b) => { const [ga, ia] = place(a.label); const [gb, ib] = place(b.label); return ga - gb || ia - ib; });
  let last = -1;
  return ordered.map(item => {
    const [group] = place(item.label);
    const heading = group !== last && group < MENU_GROUPS.length ? MENU_GROUPS[group].heading : '';
    last = group;
    return heading ? { ...item, heading } : { ...item };
  });
}

@Component({
  selector: 'app-sidebar',
  standalone: true,
  imports: [AdminRoleLabelPipe, CommonModule, RouterModule],
  templateUrl: './sidebar.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./sidebar.scss']
})
export class SidebarComponent {
  private authService = inject(AuthService);
  private sanitizer = inject(DomSanitizer);
  private toaster = inject(ToasterService);
  layoutService = inject(LayoutService);

  user = this.authService.userProfile; // Signal

  expandedMenus = signal<string[]>([]);

  toggleSubmenu(label: string) {
    if (this.layoutService.isSidebarCollapsed()) {
      this.layoutService.toggleSidebar(); // Auto-expand sidebar if clicked while collapsed
    }

    this.expandedMenus.update(current => {
      if (current.includes(label)) {
        return current.filter(l => l !== label);
      } else {
        return [...current, label];
      }
    });
  }

  isExpanded(label: string) {
    return this.expandedMenus().includes(label);
  }

  // Menu visibility follows server-issued permission claims, not role names.
  menuItems = computed(() => {
    const permissions = this.user()?.permissions ?? [];
    const roles = this.user()?.roles ?? [];
    const isSystemAdmin = roles.includes('SystemAdmin');
    const isManager = permissions.some(permission => permission.startsWith('Permissions.'));
    const hasSpeedReadingAccess = [
      ADMIN_PERMISSIONS.speedReadingView,
      ADMIN_PERMISSIONS.speedReadingContentManage,
      ADMIN_PERMISSIONS.speedReadingProgramManage,
      ADMIN_PERMISSIONS.speedReadingProgressView,
      ADMIN_PERMISSIONS.speedReadingReportView,
      ADMIN_PERMISSIONS.speedReadingPlatformAnalytics,
      ADMIN_PERMISSIONS.speedReadingGamificationManage,
      ADMIN_PERMISSIONS.speedReadingSettingsManage,
      ADMIN_PERMISSIONS.speedReadingCommunicationsManage,
      ADMIN_PERMISSIONS.speedReadingSubscriptionManage
    ].some(permission => permissions.includes(permission));
    const items: any[] = [
      {
        label: 'Ana sayfa',
        route: '/dashboard',
        icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="m2.25 12 8.954-8.955c.44-.439 1.152-.439 1.591 0L21.75 12M4.5 9.75v10.125c0 .621.504 1.125 1.125 1.125H9.75v-4.875c0-.621.504-1.125 1.125-1.125h2.25c.621 0 1.125.504 1.125 1.125V21h4.125c.621 0 1.125-.504 1.125-1.125V9.75M8.25 21h8.25" /></svg>'
      }
    ];

    if (isManager) {
      items.push({
        label: 'Kullanıcı işlemleri', // Parent Menu
        icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M15 19.128a9.38 9.38 0 0 0 2.625.372 9.337 9.337 0 0 0 4.121-.952 4.125 4.125 0 0 0-7.533-2.493M15 19.128v-.003c0-1.113-.285-2.16-.786-3.07M15 19.128v.106A12.318 12.318 0 0 1 8.624 21c-2.331 0-4.512-.645-6.374-1.766l-.001-.109a6.375 6.375 0 0 1 11.964-3.07M12 6.375a3.375 3.375 0 1 1-6.75 0 3.375 3.375 0 0 1 6.75 0Zm8.25 2.25a2.625 2.625 0 1 1-5.25 0 2.625 2.625 0 0 1 5.25 0Z" /></svg>',
        children: [
          {
            label: 'Kullanıcılar',
            route: '/dashboard/identity/users',
            permission: ADMIN_PERMISSIONS.usersView,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M15 19.128a9.38 9.38 0 0 0 2.625.372 9.337 9.337 0 0 0 4.121-.952 4.125 4.125 0 0 0-7.533-2.493M15 19.128v-.003c0-1.113-.285-2.16-.786-3.07M15 19.128v.106A12.318 12.318 0 0 1 8.624 21c-2.331 0-4.512-.645-6.374-1.766l-.001-.109a6.375 6.375 0 0 1 11.964-3.07M12 6.375a3.375 3.375 0 1 1-6.75 0 3.375 3.375 0 0 1 6.75 0Zm8.25 2.25a2.625 2.625 0 1 1-5.25 0 2.625 2.625 0 0 1 5.25 0Z" /></svg>'
          },
          {
            label: 'Kayıt kaynakları',
            route: '/dashboard/identity/registration-sources',
            permission: ADMIN_PERMISSIONS.usersView,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3 3v18h18M7.5 15l3-3 3 3 5.25-5.25" /></svg>'
          },
          {
            label: 'Toplu kullanıcı işlemleri',
            route: '/dashboard/identity/bulk-users',
            permission: ADMIN_PERMISSIONS.usersView,
            role: 'SystemAdmin',
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3.75 6.75h16.5M3.75 12h16.5M3.75 17.25h16.5m-10.5-10.5v.008h.008V6.75h-.008Zm0 5.25v.008h.008V12h-.008Zm0 5.25v.008h.008v-.008h-.008Z" /></svg>'
          },
          {
            label: 'Roller',
            route: '/dashboard/identity/roles',
            permission: ADMIN_PERMISSIONS.rolesView,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M16.5 10.5V6.75a4.5 4.5 0 1 0-9 0v3.75m-.75 11.25h10.5a2.25 2.25 0 0 0 2.25-2.25v-6.75a2.25 2.25 0 0 0-2.25-2.25H6.75a2.25 2.25 0 0 0-2.25 2.25v6.75a2.25 2.25 0 0 0 2.25 2.25Z" /></svg>'
          },
          {
            label: 'İzinler',
            route: '/dashboard/identity/permissions',
            permission: ADMIN_PERMISSIONS.permissionView,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M9 12.75 11.25 15 15 9.75M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0Z" /></svg>'
          },
          {
            label: 'Kurumlar',
            route: '/dashboard/identity/institutions',
            permission: ADMIN_PERMISSIONS.institutionsView,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3 21h18M5 21V5l7-3 7 3v16M9 9h1m4 0h1m-6 4h1m4 0h1m-6 4h1m4 0h1" /></svg>'
          },
          {
            label: 'KVKK talepleri',
            route: '/dashboard/identity/privacy-requests',
            permission: ADMIN_PERMISSIONS.privacyView,
            role: 'SystemAdmin',
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M12 3.75 4.5 6.75v5.625c0 4.125 3 7.5 7.5 8.625 4.5-1.125 7.5-4.5 7.5-8.625V6.75L12 3.75Z" /></svg>'
          },
          {
            label: 'Ortak yasal sayfalar',
            route: '/dashboard/identity/legal-pages',
            permission: ADMIN_PERMISSIONS.privacyManage,
            role: 'SystemAdmin',
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M12 6.75V3.75m0 3c-2.485 0-4.5 1.007-4.5 2.25s2.015 2.25 4.5 2.25 4.5-1.007 4.5-2.25-2.015-2.25-4.5-2.25Zm-6.75 4.5c0 1.243 3.022 2.25 6.75 2.25s6.75-1.007 6.75-2.25m-13.5 0v4.5c0 1.243 3.022 2.25 6.75 2.25s6.75-1.007 6.75-2.25v-4.5M3.75 21h16.5" /></svg>'
          }
        ]
      });

      items.push({
        label: 'Destek ve bildirim',
        icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M20.25 8.511c.884.284 1.5 1.128 1.5 2.097v4.286c0 1.136-.847 2.1-1.98 2.193-.34.027-.68.052-1.02.072v3.091l-3-3c-1.354 0-2.694-.055-4.02-.163a2.115 2.115 0 0 1-.825-.242m9.345-8.334a2.126 2.126 0 0 0-.476-.095 48.64 48.64 0 0 0-8.048 0c-1.131.094-1.976 1.057-1.976 2.192v4.286c0 .837.46 1.58 1.155 1.951m9.345-8.334V6.637c0-1.621-1.152-3.026-2.76-3.235A48.455 48.455 0 0 0 11.25 3c-2.115 0-4.198.137-6.24.402-1.608.209-2.76 1.614-2.76 3.235v6.226c0 1.621 1.152 3.026 2.76 3.235.577.075 1.157.14 1.74.194V21l4.155-4.155" /></svg>',
        children: [
          ...(isSystemAdmin ? [{
            label: 'Yönetici denetimi',
            route: '/dashboard/settings/admin-audit',
            permission: ADMIN_PERMISSIONS.operationsView,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M9 12.75 11.25 15 15 9.75m5.25-4.5v6c0 5.25-3.75 9-8.25 10.5C7.5 20.25 3.75 16.5 3.75 11.25v-6L12 2.25l8.25 3Z" /></svg>'
          }] : []),
          {
            label: 'Destek gelen kutusu',
            route: '/dashboard/notifications/support',
            permission: ADMIN_PERMISSIONS.supportView,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3.75 7.5h16.5M3.75 7.5A2.25 2.25 0 0 1 6 5.25h12a2.25 2.25 0 0 1 2.25 2.25m-16.5 0v9A2.25 2.25 0 0 0 6 18.75h12a2.25 2.25 0 0 0 2.25-2.25v-9" /></svg>'
          },
          {
            label: 'E-posta şablonları',
            route: '/dashboard/notifications/email-templates',
            permission: ADMIN_PERMISSIONS.notificationTemplates,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M21.75 6.75v10.5A2.25 2.25 0 0 1 19.5 19.5h-15a2.25 2.25 0 0 1-2.25-2.25V6.75m19.5 0A2.25 2.25 0 0 0 19.5 4.5h-15a2.25 2.25 0 0 0-2.25 2.25m19.5 0-8.69 5.612a2.25 2.25 0 0 1-2.44 0L2.25 6.75" /></svg>'
          },
          ...(isSystemAdmin ? [{
            label: 'Push bildirimleri',
            route: '/dashboard/notifications/push',
            permission: ADMIN_PERMISSIONS.notificationTemplates,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M10.5 1.5H8.25A2.25 2.25 0 0 0 6 3.75v16.5a2.25 2.25 0 0 0 2.25 2.25h7.5A2.25 2.25 0 0 0 18 20.25V3.75a2.25 2.25 0 0 0-2.25-2.25H13.5m-3 0V3h3V1.5m-3 0h3m-3 18.75h3" /></svg>'
          }, {
            label: 'SMS (Netgsm)',
            route: '/dashboard/notifications/sms',
            permission: ADMIN_PERMISSIONS.notificationTemplates,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M8.625 9.75a.375.375 0 1 1-.75 0 .375.375 0 0 1 .75 0Zm0 0H8.25m4.125 0a.375.375 0 1 1-.75 0 .375.375 0 0 1 .75 0Zm0 0H12m4.125 0a.375.375 0 1 1-.75 0 .375.375 0 0 1 .75 0Zm0 0h-.375m-13.5 3.01c0 1.6 1.123 2.994 2.707 3.227 1.087.16 2.185.283 3.293.369V21l4.184-4.183a1.14 1.14 0 0 1 .778-.332 48.294 48.294 0 0 0 5.83-.498c1.585-.233 2.708-1.626 2.708-3.228V6.741c0-1.602-1.123-2.995-2.707-3.228A48.394 48.394 0 0 0 12 3c-2.392 0-4.744.175-7.043.513C3.373 3.746 2.25 5.14 2.25 6.741v6.018Z" /></svg>'
          }] : [])
        ]
      });

      items.push({
        label: 'Koçluk',
        icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M12 6.75c-2.485 0-4.5 1.007-4.5 2.25s2.015 2.25 4.5 2.25 4.5-1.007 4.5-2.25S14.485 6.75 12 6.75Zm0 0V3.75m0 7.5v3m0 3v3m-6.75-7.5c0 1.243 3.022 2.25 6.75 2.25s6.75-1.007 6.75-2.25m-13.5 0v4.5c0 1.243 3.022 2.25 6.75 2.25s6.75-1.007 6.75-2.25v-4.5" /></svg>',
        children: [
          {
              label: 'Koçluk özeti',
              route: '/dashboard/coaching',
              permission: ADMIN_PERMISSIONS.coachingView,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3.75 3v18h18M7.5 15l3-3 2.25 2.25 4.5-6" /></svg>'
            },
          {
            label: 'Ödevler ve teslimler',
            route: '/dashboard/coaching/assignments',
            permission: ADMIN_PERMISSIONS.coachingView,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M9 12.75 11.25 15 15 9.75M5.25 4.5h13.5A2.25 2.25 0 0 1 21 6.75v10.5a2.25 2.25 0 0 1-2.25 2.25H5.25A2.25 2.25 0 0 1 3 17.25V6.75A2.25 2.25 0 0 1 5.25 4.5Z" /></svg>'
          },
          {
            label: 'Yeni ödev oluştur',
            route: '/dashboard/coaching/assignments/new',
            permission: ADMIN_PERMISSIONS.coachingManage,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M12 4.5v15m7.5-7.5h-15" /></svg>'
          },
          {
            label: 'Seanslar, sınavlar ve hedefler',
            route: '/dashboard/coaching/operations',
            permission: ADMIN_PERMISSIONS.coachingView,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3 12h18M12 3v18m6.75-15.75L5.25 18.75" /></svg>'
          },
          {
            label: 'Yeni seans oluştur',
            route: '/dashboard/coaching/operations/new/session',
            permission: ADMIN_PERMISSIONS.coachingManage,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M12 4.5v15m7.5-7.5h-15" /></svg>'
          },
          {
            label: 'Yeni sınav oluştur',
            route: '/dashboard/coaching/operations/new/exam',
            permission: ADMIN_PERMISSIONS.coachingManage,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M12 4.5v15m7.5-7.5h-15" /></svg>'
          },
          {
            label: 'Yeni hedef oluştur',
            route: '/dashboard/coaching/operations/new/goal',
            permission: ADMIN_PERMISSIONS.coachingManage,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M12 4.5v15m7.5-7.5h-15" /></svg>'
          },
          {
            label: 'İçerik yönetimi (CMS)',
            route: '/dashboard/coaching/cms',
            permission: ADMIN_PERMISSIONS.coachingContentManage,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M4.5 6.75h15m-15 5.25h15m-15 5.25h9" /></svg>'
          },
            {
              label: 'Ücret ve tahsilat denetimi', route: '/dashboard/coaching/finance',
              permission: ADMIN_PERMISSIONS.coachingView, role: 'SystemAdmin',
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke="currentColor"><path d="M4 5h16v14H4zM8 9h8M8 13h8" /></svg>'
          }
        ]
      });

      // ADR-003: Müfredat. The curriculum service is shared by Koçluk, the content studio and maxöğren, so it has its own
      // section (the routes stay under /dashboard/coaching for existing links).
      items.push({
        label: 'Müfredat',
        icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M12 6.042A8.967 8.967 0 0 0 6 3.75c-1.052 0-2.062.18-3 .512v14.25A8.987 8.987 0 0 1 6 18c2.305 0 4.408.867 6 2.292m0-14.25a8.966 8.966 0 0 1 6-2.292c1.052 0 2.062.18 3 .512v14.25A8.987 8.987 0 0 0 18 18a8.967 8.967 0 0 0-6 2.292m0-14.25v14.25" /></svg>',
        children: [
          {
            label: 'Dersler, konular ve kazanımlar',
            route: '/dashboard/coaching/curriculum',
            permission: ADMIN_PERMISSIONS.coachingContentManage,
            role: 'SystemAdmin',
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M4.5 6.75h15m-15 5.25h15m-15 5.25h9" /></svg>'
          },
          {
            label: 'Kazanım onay kuyruğu',
            route: '/dashboard/coaching/outcome-approvals',
            permission: ADMIN_PERMISSIONS.coachingContentManage,
            role: 'SystemAdmin',
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M9 12.75 11.25 15 15 9.75M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0Z" /></svg>'
          },
          {
            label: 'Toplu aktarım',
            route: '/dashboard/coaching/curriculum-import',
            permission: ADMIN_PERMISSIONS.coachingContentManage,
            role: 'SystemAdmin',
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3 16.5v2.25A2.25 2.25 0 0 0 5.25 21h13.5A2.25 2.25 0 0 0 21 18.75V16.5m-13.5-9L12 3m0 0 4.5 4.5M12 3v13.5" /></svg>'
          },
          {
            label: 'Değişiklik geçmişi',
            route: '/dashboard/coaching/curriculum-history',
            permission: ADMIN_PERMISSIONS.coachingContentManage,
            role: 'SystemAdmin',
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M12 6v6h4.5m4.5 0a9 9 0 1 1-18 0 9 9 0 0 1 18 0Z" /></svg>'
          },
          {
            label: 'Puan tahmini verileri',
            route: '/dashboard/coaching/score-models',
            permission: ADMIN_PERMISSIONS.coachingContentManage,
            role: 'SystemAdmin',
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3 3v18h18M7 15l4-4 3 3 5-6" /></svg>'
          },
          {
            label: 'Okul ve program katalogları',
            route: '/dashboard/coaching/catalog',
            permission: ADMIN_PERMISSIONS.coachingView,
            role: 'SystemAdmin',
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M4.5 6.75h15m-15 5.25h15m-15 5.25h9" /></svg>'
          }
        ]
      });

      // ADR-002 F1: İçerik Stüdyosu, open to the content roles (author, reviewer, publisher) without the admin role.
      const contentRoles = [ADMIN_PERMISSIONS.contentAuthor, ADMIN_PERMISSIONS.contentReview, ADMIN_PERMISSIONS.contentPublish];
      items.push({
        label: 'İçerik Stüdyosu',
        icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="m16.862 4.487 1.687-1.688a1.875 1.875 0 1 1 2.652 2.652L10.582 16.07a4.5 4.5 0 0 1-1.897 1.13L6 18l.8-2.685a4.5 4.5 0 0 1 1.13-1.897l8.932-8.931Zm0 0L19.5 7.125M18 14v4.75A2.25 2.25 0 0 1 15.75 21H5.25A2.25 2.25 0 0 1 3 18.75V8.25A2.25 2.25 0 0 1 5.25 6H10" /></svg>',
        children: [
          {
            label: 'Sorular', route: '/dashboard/icerik', permissions: contentRoles,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M8.25 6.75h12M8.25 12h12m-12 5.25h12M3.75 6.75h.007v.008H3.75V6.75Zm0 5.25h.007v.008H3.75V12Zm0 5.25h.007v.008H3.75v-.008Z" /></svg>'
          },
          {
            label: 'Yeni soru', route: '/dashboard/icerik/yeni', permissions: [ADMIN_PERMISSIONS.contentAuthor],
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M12 4.5v15m7.5-7.5h-15" /></svg>'
          },
          {
            label: 'Test ve deneme şablonları', route: '/dashboard/icerik/sablonlar', permissions: contentRoles, role: 'SystemAdmin',
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M9 12h3.75M9 15h3.75M9 18h3.75m3 .75H18a2.25 2.25 0 0 0 2.25-2.25V6.108c0-1.135-.845-2.098-1.976-2.192a48.424 48.424 0 0 0-1.123-.08m-5.801 0c-.065.21-.1.433-.1.664 0 .414.336.75.75.75h4.5a.75.75 0 0 0 .75-.75 2.25 2.25 0 0 0-.1-.664m-5.8 0A2.251 2.251 0 0 1 13.5 2.25H15c1.012 0 1.867.668 2.15 1.586m-5.8 0c-.376.023-.75.05-1.124.08C9.095 4.01 8.25 4.973 8.25 6.108V8.25m0 0H4.875c-.621 0-1.125.504-1.125 1.125v11.25c0 .621.504 1.125 1.125 1.125h9.75c.621 0 1.125-.504 1.125-1.125V9.375c0-.621-.504-1.125-1.125-1.125H8.25Z" /></svg>'
          },
          {
            label: 'maxöğren konu paketleri', route: '/dashboard/icerik/konu-paketleri', permissions: [ADMIN_PERMISSIONS.learningManage],
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M12 6.042A8.967 8.967 0 0 0 6 3.75c-1.052 0-2.062.18-3 .512v14.25A8.987 8.987 0 0 1 6 18c2.305 0 4.408.867 6 2.292m0-14.25a8.966 8.966 0 0 1 6-2.292c1.052 0 2.062.18 3 .512v14.25A8.987 8.987 0 0 0 18 18a8.967 8.967 0 0 0-6 2.292m0-14.25v14.25" /></svg>'
          },
          {
            label: 'İçerik kuyruğu', route: '/dashboard/icerik/kuyruk', permissions: [ADMIN_PERMISSIONS.learningManage],
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M12 6.042A8.967 8.967 0 0 0 6 3.75c-1.052 0-2.062.18-3 .512v14.25A8.987 8.987 0 0 1 6 18c2.305 0 4.408.867 6 2.292m0-14.25a8.966 8.966 0 0 1 6-2.292c1.052 0 2.062.18 3 .512v14.25A8.987 8.987 0 0 0 18 18a8.967 8.967 0 0 0-6 2.292m0-14.25v14.25" /></svg>'
          },
          {
            label: "Excel'den soru aktarımı", route: '/dashboard/icerik/ice-aktar', permissions: [ADMIN_PERMISSIONS.contentAuthor],
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3 16.5v2.25A2.25 2.25 0 0 0 5.25 21h13.5A2.25 2.25 0 0 0 21 18.75V16.5m-13.5-9L12 3m0 0 4.5 4.5M12 3v13.5" /></svg>'
          }
        ]
      });

      // ADR-005: Yapay Zekâ. Prompts are open to the editors (the content roles); the rest is the system admin's.
      const aiEditors = [ADMIN_PERMISSIONS.aiManage, ADMIN_PERMISSIONS.aiPrompts, ...contentRoles];
      items.push({
        label: 'Yapay Zekâ',
        icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M9 3v2.25M15 3v2.25M9 18.75V21m6-2.25V21M3 9h2.25M3 15h2.25m13.5-6H21m-2.25 6H21M7.5 5.25h9a2.25 2.25 0 0 1 2.25 2.25v9a2.25 2.25 0 0 1-2.25 2.25h-9a2.25 2.25 0 0 1-2.25-2.25v-9A2.25 2.25 0 0 1 7.5 5.25Zm2.25 4.5h4.5v4.5h-4.5v-4.5Z" /></svg>',
        children: [
          {
            label: 'Kullanım alanları ve istemler', route: '/dashboard/yapay-zeka/kullanim-alanlari', permissions: aiEditors,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M7.5 8.25h9m-9 3.75h6m-9 8.25 3.75-3.75H18a2.25 2.25 0 0 0 2.25-2.25V6A2.25 2.25 0 0 0 18 3.75H6A2.25 2.25 0 0 0 3.75 6v14.25Z" /></svg>'
          },
          {
            label: 'Konuşmalar ve uyarılar', route: '/dashboard/yapay-zeka/konusmalar', permissions: aiEditors,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M12 9v3.75m9-.75a9 9 0 1 1-18 0 9 9 0 0 1 18 0Zm-9 3.75h.008v.008H12v-.008Z" /></svg>'
          },
          {
            label: 'Sağlayıcılar ve modeller', route: '/dashboard/yapay-zeka/modeller', permissions: [ADMIN_PERMISSIONS.aiManage], role: 'SystemAdmin',
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M5.25 14.25h13.5m-13.5 0a3 3 0 0 1-3-3m3 3a3 3 0 0 0-3 3m16.5-3a3 3 0 0 0 3-3m-3 3a3 3 0 0 1 3 3m-19.5-6a3 3 0 0 1 3-3h13.5a3 3 0 0 1 3 3m-19.5 6a3 3 0 0 0 3 3h13.5a3 3 0 0 0 3-3m-3-6h.008v.008h-.008v-.008Zm0 6h.008v.008h-.008v-.008Z" /></svg>'
          },
          {
            label: 'İş kuyruğu', route: '/dashboard/yapay-zeka/isler', permissions: [ADMIN_PERMISSIONS.aiManage], role: 'SystemAdmin',
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3.75 6.75h16.5M3.75 12h16.5M3.75 17.25h10.5" /></svg>'
          },
          {
            label: 'Kullanım ve maliyet', route: '/dashboard/yapay-zeka/kullanim', permissions: [ADMIN_PERMISSIONS.aiManage], role: 'SystemAdmin',
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3 3v18h18M7.5 15v-3m4.5 3V8.25M16.5 15v-5.25" /></svg>'
          }
        ]
      });

      if (hasSpeedReadingAccess) {
        items.push({
          label: 'Hızlı Okuma',
          icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3.75 6.75h16.5M3.75 12h16.5m-16.5 5.25h16.5" /></svg>',
          children: [
            {
              label: 'Servis özeti',
              route: '/dashboard/speed-reading',
              permission: ADMIN_PERMISSIONS.speedReadingView,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3.75 3v18h18M7.5 15l3-3 2.25 2.25 4.5-6" /></svg>'
            },
            {
              label: 'Analitik ve raporlar',
              route: '/dashboard/speed-reading/analytics',
              permission: ADMIN_PERMISSIONS.speedReadingPlatformAnalytics,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3 13.5 8.25 8.25l3.75 3.75L21 3m0 0v6m0-6h-6" /></svg>'
            },
            {
              label: 'Öğretmen analitiği',
              route: '/dashboard/speed-reading/teacher-analytics',
              permission: ADMIN_PERMISSIONS.speedReadingReportView,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M15 19.128a9.38 9.38 0 0 0 2.625.372 9.37 9.37 0 0 0 2.625-.372M15 19.128v-.004a6.75 6.75 0 0 0-6-6.704 6.75 6.75 0 0 0-6 6.704v.004M15 19.128a9.37 9.37 0 0 1-6 0M12 11.25a3 3 0 1 0 0-6 3 3 0 0 0 0 6Z" /></svg>'
            },
            {
              label: 'Öğrenci ilerlemeleri',
              route: '/dashboard/speed-reading/progress',
              permission: ADMIN_PERMISSIONS.speedReadingProgressView,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M4.5 19.5h15m-12-3v-6m4.5 6V6m4.5 10.5V3" /></svg>'
            },
            {
              label: 'Program ilerleme',
              route: '/dashboard/speed-reading/program-progression',
              permission: ADMIN_PERMISSIONS.speedReadingSettingsManage,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke="currentColor"><path d="M5 12h14m-6-6 6 6-6 6" /></svg>'
            },
            {
              label: 'İçerik yapılandırması',
              route: '/dashboard/speed-reading/content-configuration',
              permission: ADMIN_PERMISSIONS.speedReadingSettingsManage,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M10.5 6h9.75M3.75 6h.008v.008H3.75V6Zm0 6h.008v.008H3.75V12Zm0 6h.008v.008H3.75V18ZM6 6h.75M6 12h.75M6 18h.75m4.5-6h9.75m-9.75 6h9.75" /></svg>'
            },
            {
              label: 'Egzersiz ve okuma içeriği',
              route: '/dashboard/speed-reading/catalog',
              permission: ADMIN_PERMISSIONS.speedReadingContentManage,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M4.5 5.25A2.25 2.25 0 0 1 6.75 3h10.5A2.25 2.25 0 0 1 19.5 5.25v13.5A2.25 2.25 0 0 1 17.25 21H6.75A2.25 2.25 0 0 1 4.5 18.75V5.25Z" /><path stroke-linecap="round" stroke-linejoin="round" d="M8.25 7.5h7.5m-7.5 3h7.5m-7.5 3h4.5" /></svg>'
            },
            {
              label: 'Programlar ve öğrenme yolları',
              route: '/dashboard/speed-reading/programs',
              permission: ADMIN_PERMISSIONS.speedReadingProgramManage,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3.75 6.75h16.5M3.75 12h16.5M3.75 17.25h16.5" /></svg>'
            },
            {
              label: 'Görselleştirme sahneleri',
              route: '/dashboard/speed-reading/visualization-scenes',
              permission: ADMIN_PERMISSIONS.speedReadingContentManage,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="m2.25 15.75 3.75-3.75 3 3 4.5-6 5.25 6.75M3.75 19.5h16.5a1.5 1.5 0 0 0 1.5-1.5V6a1.5 1.5 0 0 0-1.5-1.5H3.75A1.5 1.5 0 0 0 2.25 6v12a1.5 1.5 0 0 0 1.5 1.5Z" /></svg>'
            },
            {
              label: 'Soru ve kelime havuzu',
              route: '/dashboard/speed-reading/language-content',
              permission: ADMIN_PERMISSIONS.speedReadingContentManage,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M9.879 7.5h4.242M9.879 12h4.242m-4.242 4.5h4.242M6.75 3.75h10.5A2.25 2.25 0 0 1 19.5 6v12a2.25 2.25 0 0 1-2.25 2.25H6.75A2.25 2.25 0 0 1 4.5 18V6a2.25 2.25 0 0 1 2.25-2.25Z" /></svg>'
            },
            {
              label: 'Başarılar ve rozetler',
              route: '/dashboard/speed-reading/achievements',
              permission: ADMIN_PERMISSIONS.speedReadingGamificationManage,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M16.5 3.75h-9A2.25 2.25 0 0 0 5.25 6v3.75A6.75 6.75 0 0 0 12 16.5a6.75 6.75 0 0 0 6.75-6.75V6a2.25 2.25 0 0 0-2.25-2.25Z" /><path stroke-linecap="round" stroke-linejoin="round" d="M9 20.25h6M12 16.5v3.75" /></svg>'
            },
            {
              label: 'Rapor yönetimi',
              route: '/dashboard/speed-reading/reports',
              permission: ADMIN_PERMISSIONS.speedReadingReportView,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M9 12h3.75M9 15h3.75M9 18h3.75m3.75-12H18m-2.25 3H18m-2.25 3H18M6.75 3.75h10.5A2.25 2.25 0 0 1 19.5 6v12a2.25 2.25 0 0 1-2.25 2.25H6.75A2.25 2.25 0 0 1 4.5 18V6a2.25 2.25 0 0 1 2.25-2.25Z" /></svg>'
            },
            {
              label: 'İletişim ve CMS',
              route: '/dashboard/speed-reading/communications',
              permissions: [ADMIN_PERMISSIONS.speedReadingContentManage, ADMIN_PERMISSIONS.speedReadingCommunicationsManage],
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M8.25 9.75h7.5m-7.5 3h4.5m-9 5.25 1.75-1.75A2.25 2.25 0 0 1 7.09 15.6h9.82a2.25 2.25 0 0 1 2.25 2.25v.4a2.25 2.25 0 0 1-2.25 2.25H7.09a2.25 2.25 0 0 1-1.59-.66L3.75 18Z" /></svg>'
            }
          ]
        });
      }

      // Kurumsal site (19.11.2026): eduivme.com's content, kept in site-service; the system admin only.
      if (isSystemAdmin) {
        items.push({
          label: 'Kurumsal site',
          icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18Zm0 0c2.25-2.4 3.4-5.4 3.4-9S14.25 5.4 12 3m0 18c-2.25-2.4-3.4-5.4-3.4-9S9.75 5.4 12 3M3.6 9h16.8M3.6 15h16.8" /></svg>',
          children: [
            { label: 'Ana sayfa', route: '/dashboard/eduivme/home', role: 'SystemAdmin', roleOnly: true, icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="m2.25 12 8.954-8.955c.44-.439 1.152-.439 1.591 0L21.75 12M4.5 9.75v10.125c0 .621.504 1.125 1.125 1.125H9.75v-4.875c0-.621.504-1.125 1.125-1.125h2.25c.621 0 1.125.504 1.125 1.125V21h4.125c.621 0 1.125-.504 1.125-1.125V9.75" /></svg>' },
            { label: 'Ürünler', route: '/dashboard/eduivme/products', role: 'SystemAdmin', roleOnly: true, icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3.75 6A2.25 2.25 0 0 1 6 3.75h2.25A2.25 2.25 0 0 1 10.5 6v2.25a2.25 2.25 0 0 1-2.25 2.25H6a2.25 2.25 0 0 1-2.25-2.25V6ZM13.5 6a2.25 2.25 0 0 1 2.25-2.25H18A2.25 2.25 0 0 1 20.25 6v2.25A2.25 2.25 0 0 1 18 10.5h-2.25a2.25 2.25 0 0 1-2.25-2.25V6ZM3.75 15.75A2.25 2.25 0 0 1 6 13.5h2.25a2.25 2.25 0 0 1 2.25 2.25V18a2.25 2.25 0 0 1-2.25 2.25H6A2.25 2.25 0 0 1 3.75 18v-2.25ZM13.5 15.75a2.25 2.25 0 0 1 2.25-2.25H18a2.25 2.25 0 0 1 2.25 2.25V18A2.25 2.25 0 0 1 18 20.25h-2.25A2.25 2.25 0 0 1 13.5 18v-2.25Z" /></svg>' },
            { label: 'Ürün sayfaları', route: '/dashboard/eduivme/pages', role: 'SystemAdmin', roleOnly: true, icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M19.5 14.25v-2.625a3.375 3.375 0 0 0-3.375-3.375h-1.5A1.125 1.125 0 0 1 13.5 7.125v-1.5a3.375 3.375 0 0 0-3.375-3.375H8.25m2.25 0H5.625c-.621 0-1.125.504-1.125 1.125v17.25c0 .621.504 1.125 1.125 1.125h12.75c.621 0 1.125-.504 1.125-1.125V11.25a9 9 0 0 0-9-9Z" /></svg>' },
            { label: 'Kimler için', route: '/dashboard/eduivme/audiences', role: 'SystemAdmin', roleOnly: true, icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M15 19.128a9.38 9.38 0 0 0 2.625.372 9.337 9.337 0 0 0 4.121-.952 4.125 4.125 0 0 0-7.533-2.493M15 19.128v-.003c0-1.113-.285-2.16-.786-3.07M15 19.128v.106A12.318 12.318 0 0 1 8.624 21c-2.331 0-4.512-.645-6.374-1.766l-.001-.109a6.375 6.375 0 0 1 11.964-3.07M12 6.375a3.375 3.375 0 1 1-6.75 0 3.375 3.375 0 0 1 6.75 0Zm8.25 2.25a2.625 2.625 0 1 1-5.25 0 2.625 2.625 0 0 1 5.25 0Z" /></svg>' },
            { label: 'Sık sorulanlar', route: '/dashboard/eduivme/faq', role: 'SystemAdmin', roleOnly: true, icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M9.879 7.519c1.171-1.025 3.071-1.025 4.242 0 1.172 1.025 1.172 2.687 0 3.712-.203.179-.43.326-.67.442-.745.361-1.45.999-1.45 1.827v.75M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0Zm-9 5.25h.008v.008H12v-.008Z" /></svg>' },
            { label: 'Görseller', route: '/dashboard/eduivme/media', role: 'SystemAdmin', roleOnly: true, icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="m2.25 15.75 5.159-5.159a2.25 2.25 0 0 1 3.182 0l5.159 5.159m-1.5-1.5 1.409-1.409a2.25 2.25 0 0 1 3.182 0l2.909 2.909m-18 3.75h16.5a1.5 1.5 0 0 0 1.5-1.5V6a1.5 1.5 0 0 0-1.5-1.5H3.75A1.5 1.5 0 0 0 2.25 6v12a1.5 1.5 0 0 0 1.5 1.5Zm10.5-11.25h.008v.008h-.008V8.25Zm.375 0a.375.375 0 1 1-.75 0 .375.375 0 0 1 .75 0Z" /></svg>' }
          ]
        });
      }

      // Kurs Yönetimi (maxkampüs), 19.11.2026: the product (institutions, panel notices) and maxkampus.com's pages;
      // the system admin only.
      if (isSystemAdmin) {
        const site = (label: string, view: string, icon = '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M19.5 14.25v-2.625a3.375 3.375 0 0 0-3.375-3.375h-1.5A1.125 1.125 0 0 1 13.5 7.125v-1.5a3.375 3.375 0 0 0-3.375-3.375H8.25m2.25 0H5.625c-.621 0-1.125.504-1.125 1.125v17.25c0 .621.504 1.125 1.125 1.125h12.75c.621 0 1.125-.504 1.125-1.125V11.25a9 9 0 0 0-9-9Z" /></svg>') => ({ label, icon, route: `/dashboard/maxkampus/site/${view}`, role: 'SystemAdmin', roleOnly: true });
        items.push({
          label: 'Kurs Yönetimi',
          icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M12 21v-8.25M15.75 21v-8.25M8.25 21v-8.25M3 9l9-6 9 6m-1.5 12V10.332A48.36 48.36 0 0 0 12 9.75c-2.551 0-5.056.2-7.5.582V21M3 21h18M12 6.75h.008v.008H12V6.75Z" /></svg>',
          children: [
            { label: 'Genel bakış ve kurumlar', icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3 3v18h18M7.5 15l3-3 3 3 5.25-5.25" /></svg>', route: '/dashboard/maxkampus/overview', role: 'SystemAdmin', roleOnly: true },
            site('Panel duyuruları', 'notices', '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M14.857 17.082a23.848 23.848 0 0 0 5.454-1.31A8.967 8.967 0 0 1 18 9.75V9A6 6 0 0 0 6 9v.75a8.967 8.967 0 0 1-2.312 6.022c1.733.64 3.56 1.085 5.455 1.31m5.714 0a24.255 24.255 0 0 1-5.714 0m5.714 0a3 3 0 1 1-5.714 0" /></svg>')
          ]
        });
        // maxkampus.com's pages (the product's public site).
        items.push({
          label: 'maxkampüs sitesi',
          icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3 8.25V18a2.25 2.25 0 0 0 2.25 2.25h13.5A2.25 2.25 0 0 0 21 18V8.25m-18 0V6a2.25 2.25 0 0 1 2.25-2.25h13.5A2.25 2.25 0 0 1 21 6v2.25m-18 0h18M5.25 6h.008v.008H5.25V6ZM7.5 6h.008v.008H7.5V6Zm2.25 0h.008v.008H9.75V6Z" /></svg>',
          children: [
            site('Ana sayfa', 'home', '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="m2.25 12 8.954-8.955c.44-.439 1.152-.439 1.591 0L21.75 12M4.5 9.75v10.125c0 .621.504 1.125 1.125 1.125H9.75v-4.875c0-.621.504-1.125 1.125-1.125h2.25c.621 0 1.125.504 1.125 1.125V21h4.125c.621 0 1.125-.504 1.125-1.125V9.75M8.25 21h8.25" /></svg>'),
            site('Özellikler ve adımlar', 'features', '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M9.813 15.904 9 18.75l-.813-2.846a4.5 4.5 0 0 0-3.09-3.09L2.25 12l2.846-.813a4.5 4.5 0 0 0 3.09-3.09L9 5.25l.813 2.846a4.5 4.5 0 0 0 3.09 3.09L15.75 12l-2.846.813a4.5 4.5 0 0 0-3.09 3.09Z" /></svg>'),
            site('Müşteri yorumları', 'reviews', '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M7.5 8.25h9m-9 3H12m-9.75 1.51c0 1.6 1.123 2.994 2.707 3.227 1.129.166 2.27.293 3.423.379.35.026.67.21.865.501L12 21l2.755-4.133a1.14 1.14 0 0 1 .865-.501 48.172 48.172 0 0 0 3.423-.379c1.584-.233 2.707-1.626 2.707-3.228V6.741c0-1.602-1.123-2.995-2.707-3.228A48.394 48.394 0 0 0 12 3c-2.392 0-4.744.175-7.043.513C3.373 3.746 2.25 5.14 2.25 6.741v6.018Z" /></svg>'),
            site('Sık sorulanlar', 'faq', '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M9.879 7.519c1.171-1.025 3.071-1.025 4.242 0 1.172 1.025 1.172 2.687 0 3.712-.203.179-.43.326-.67.442-.745.361-1.45.999-1.45 1.827v.75M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0Zm-9 5.25h.008v.008H12v-.008Z" /></svg>'),
            site('Blog', 'blog', '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M12 7.5h1.5m-1.5 3h1.5m-7.5 3h7.5m-7.5 3h7.5m3-9h3.375c.621 0 1.125.504 1.125 1.125V18a2.25 2.25 0 0 1-2.25 2.25M16.5 7.5V18a2.25 2.25 0 0 0 2.25 2.25M16.5 7.5V4.875c0-.621-.504-1.125-1.125-1.125H4.125C3.504 3.75 3 4.254 3 4.875V18a2.25 2.25 0 0 0 2.25 2.25h13.5M6 7.5h3v3H6v-3Z" /></svg>'),
            site('Sayfalar', 'pages', '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M15.75 17.25v3.375c0 .621-.504 1.125-1.125 1.125h-9.75a1.125 1.125 0 0 1-1.125-1.125V7.875c0-.621.504-1.125 1.125-1.125H6.75a9.06 9.06 0 0 1 1.5.124m7.5 10.376h3.375c.621 0 1.125-.504 1.125-1.125V11.25c0-4.46-3.243-8.161-7.5-8.876a9.06 9.06 0 0 0-1.5-.124H9.375c-.621 0-1.125.504-1.125 1.125v3.5m7.5 10.375H9.375a1.125 1.125 0 0 1-1.125-1.125v-9.25m12 6.625v-1.875a3.375 3.375 0 0 0-3.375-3.375h-1.5a1.125 1.125 0 0 1-1.125-1.125v-1.5a3.375 3.375 0 0 0-3.375-3.375H9.75" /></svg>'),
            site('Fiyat sayfası', 'plans', '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M9.568 3H5.25A2.25 2.25 0 0 0 3 5.25v4.318c0 .597.237 1.17.659 1.591l9.581 9.581c.699.699 1.78.872 2.607.33a18.095 18.095 0 0 0 5.223-5.223c.542-.827.369-1.908-.33-2.607L11.16 3.66A2.25 2.25 0 0 0 9.568 3Z M6 6h.008v.008H6V6Z" /></svg>'),
            site('Menüler', 'menus', '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3.75 6.75h16.5M3.75 12h16.5m-16.5 5.25h16.5" /></svg>'),
            site('Görseller', 'media', '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="m2.25 15.75 5.159-5.159a2.25 2.25 0 0 1 3.182 0l5.159 5.159m-1.5-1.5 1.409-1.409a2.25 2.25 0 0 1 3.182 0l2.909 2.909m-18 3.75h16.5a1.5 1.5 0 0 0 1.5-1.5V6a1.5 1.5 0 0 0-1.5-1.5H3.75A1.5 1.5 0 0 0 2.25 6v12a1.5 1.5 0 0 0 1.5 1.5Zm10.5-11.25h.008v.008h-.008V8.25Zm.375 0a.375.375 0 1 1-.75 0 .375.375 0 0 1 .75 0Z" /></svg>')
          ]
        });
      }

      // maxöğren sitesi (11.12.2026): maxogren.eduivme.com's home page, what a visitor sees before signing in.
      if (isSystemAdmin) {
        const page = '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M19.5 14.25v-2.625a3.375 3.375 0 0 0-3.375-3.375h-1.5A1.125 1.125 0 0 1 13.5 7.125v-1.5a3.375 3.375 0 0 0-3.375-3.375H8.25m2.25 0H5.625c-.621 0-1.125.504-1.125 1.125v17.25c0 .621.504 1.125 1.125 1.125h12.75c.621 0 1.125-.504 1.125-1.125V11.25a9 9 0 0 0-9-9Z" /></svg>';
        const view = (label: string, slug: string) => ({ label, icon: page, route: `/dashboard/maxogren/site/${slug}`, role: 'SystemAdmin', roleOnly: true });
        items.push({
          label: 'maxöğren sitesi',
          icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M4.26 10.147a60.438 60.438 0 0 0-.491 6.347A48.62 48.62 0 0 1 12 20.904a48.62 48.62 0 0 1 8.232-4.41 60.46 60.46 0 0 0-.491-6.347m-15.482 0a50.636 50.636 0 0 0-2.658-.813A59.906 59.906 0 0 1 12 3.493a59.903 59.903 0 0 1 10.399 5.84c-.896.248-1.783.52-2.658.814m-15.482 0A50.717 50.717 0 0 1 12 13.489a50.702 50.702 0 0 1 7.74-3.342" /></svg>',
          children: [view('Ana sayfa', 'home'), view('Özellikler ve adımlar', 'features'), view('Kimler için', 'audiences'),
            view('Sık sorulanlar', 'faq'), view('Menüler', 'menus'), view('Görseller', 'media')]
        });
      }

      // İletişim ve bülten (28.11.2026): the four sites' contact messages, newsletter addresses and newsletters; personal
      // data, the system admin only. The page has a site picker.
      if (isSystemAdmin) {
        const mail = '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M21.75 6.75v10.5a2.25 2.25 0 0 1-2.25 2.25h-15a2.25 2.25 0 0 1-2.25-2.25V6.75m19.5 0A2.25 2.25 0 0 0 19.5 4.5h-15a2.25 2.25 0 0 0-2.25 2.25m19.5 0v.243a2.25 2.25 0 0 1-1.07 1.916l-7.5 4.615a2.25 2.25 0 0 1-2.36 0L3.32 8.91a2.25 2.25 0 0 1-1.07-1.916V6.75" /></svg>';
        items.push({
          label: 'İletişim ve bülten',
          icon: mail,
          children: [
            { label: 'Mesajlar', icon: mail, route: '/dashboard/forms/messages', role: 'SystemAdmin', roleOnly: true },
            { label: 'Aboneler', icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M15 19.128a9.38 9.38 0 0 0 2.625.372 9.337 9.337 0 0 0 4.121-.952 4.125 4.125 0 0 0-7.533-2.493M15 19.128v-.003c0-1.113-.285-2.16-.786-3.07M15 19.128v.106A12.318 12.318 0 0 1 8.624 21c-2.331 0-4.512-.645-6.374-1.766l-.001-.109a6.375 6.375 0 0 1 11.964-3.07M12 6.375a3.375 3.375 0 1 1-6.75 0 3.375 3.375 0 0 1 6.75 0Zm8.25 2.25a2.625 2.625 0 1 1-5.25 0 2.625 2.625 0 0 1 5.25 0Z" /></svg>', route: '/dashboard/forms/subscribers', role: 'SystemAdmin', roleOnly: true },
            { label: 'Bültenler', icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M6 12 3.269 3.125A59.769 59.769 0 0 1 21.485 12 59.768 59.768 0 0 1 3.27 20.875L5.999 12Zm0 0h7.5" /></svg>', route: '/dashboard/forms/campaigns', role: 'SystemAdmin', roleOnly: true }
          ]
        });
      }

      // "Abonelik ve ödeme" (billing service): one section for every product. The service authorizes by the
      // SystemAdmin role alone (decision 14.11.2026: no finer permissions), so these items are role-only.
      if (isSystemAdmin) {
        items.push({
          label: 'Abonelik ve ödeme',
          icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M2.25 8.25h19.5M2.25 9h19.5m-16.5 5.25h6m-6 2.25h3m-3.75 3h15a2.25 2.25 0 0 0 2.25-2.25V6.75A2.25 2.25 0 0 0 19.5 4.5h-15a2.25 2.25 0 0 0-2.25 2.25v10.5A2.25 2.25 0 0 0 4.5 19.5Z" /></svg>',
          children: [
            {
              label: 'Genel bakış',
              route: '/dashboard/billing/overview',
              role: 'SystemAdmin',
              roleOnly: true,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3 13.125C3 12.504 3.504 12 4.125 12h2.25c.621 0 1.125.504 1.125 1.125v6.75C7.5 20.496 6.996 21 6.375 21h-2.25A1.125 1.125 0 0 1 3 19.875v-6.75ZM9.75 8.625c0-.621.504-1.125 1.125-1.125h2.25c.621 0 1.125.504 1.125 1.125v11.25c0 .621-.504 1.125-1.125 1.125h-2.25a1.125 1.125 0 0 1-1.125-1.125V8.625ZM16.5 4.125c0-.621.504-1.125 1.125-1.125h2.25C20.496 3 21 3.504 21 4.125v15.75c0 .621-.504 1.125-1.125 1.125h-2.25a1.125 1.125 0 0 1-1.125-1.125V4.125Z" /></svg>'
            },
            {
              label: 'Siparişler ve ödemeler',
              route: '/dashboard/billing/orders',
              role: 'SystemAdmin',
              roleOnly: true,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M9 12h3.75M9 15h3.75M9 18h3.75m3 .75H18a2.25 2.25 0 0 0 2.25-2.25V6.108c0-1.135-.845-2.098-1.976-2.192a48.424 48.424 0 0 0-1.123-.08m-5.801 0c-.065.21-.1.433-.1.664 0 .414.336.75.75.75h4.5a.75.75 0 0 0 .75-.75 2.25 2.25 0 0 0-.1-.664m-5.8 0A2.251 2.251 0 0 1 13.5 2.25H15c1.012 0 1.867.668 2.15 1.586m-5.8 0c-.376.023-.75.05-1.124.08C9.095 4.01 8.25 4.973 8.25 6.108V8.25m0 0H4.875c-.621 0-1.125.504-1.125 1.125v11.25c0 .621.504 1.125 1.125 1.125h9.75c.621 0 1.125-.504 1.125-1.125V9.375c0-.621-.504-1.125-1.125-1.125H8.25Z" /></svg>'
            },
            {
              label: 'Banka ekstresi',
              route: '/dashboard/billing/statements',
              role: 'SystemAdmin',
              roleOnly: true,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M3 16.5v2.25A2.25 2.25 0 0 0 5.25 21h13.5A2.25 2.25 0 0 0 21 18.75V16.5m-13.5-9L12 3m0 0 4.5 4.5M12 3v13.5" /></svg>'
            },
            {
              label: 'Abonelikler',
              route: '/dashboard/billing/subscriptions',
              role: 'SystemAdmin',
              roleOnly: true,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M6.75 3v2.25M17.25 3v2.25M3 18.75V7.5a2.25 2.25 0 0 1 2.25-2.25h13.5A2.25 2.25 0 0 1 21 7.5v11.25m-18 0A2.25 2.25 0 0 0 5.25 21h13.5A2.25 2.25 0 0 0 21 18.75m-18 0v-7.5A2.25 2.25 0 0 1 5.25 9h13.5A2.25 2.25 0 0 1 21 11.25v7.5" /></svg>'
            },
            {
              label: 'Cayma talepleri',
              route: '/dashboard/billing/withdrawals',
              role: 'SystemAdmin',
              roleOnly: true,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M9 15 3 9m0 0 6-6M3 9h12a6 6 0 0 1 0 12h-3" /></svg>'
            },
            {
              label: 'Kuponlar',
              route: '/dashboard/billing/coupons',
              role: 'SystemAdmin',
              roleOnly: true,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M16.5 6v.75m0 3v.75m0 3v.75m0 3V18m-9-5.25h5.25M7.5 15h3M3.375 5.25c-.621 0-1.125.504-1.125 1.125v3.026a2.999 2.999 0 0 1 0 5.198v3.026c0 .621.504 1.125 1.125 1.125h17.25c.621 0 1.125-.504 1.125-1.125v-3.026a2.999 2.999 0 0 1 0-5.198V6.375c0-.621-.504-1.125-1.125-1.125H3.375Z" /></svg>'
            },
            {
              label: 'Ürünler ve haklar',
              route: '/dashboard/billing/products',
              role: 'SystemAdmin',
              roleOnly: true,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="m21 7.5-9-5.25L3 7.5m18 0-9 5.25m9-5.25v9l-9 5.25M3 7.5l9 5.25M3 7.5v9l9 5.25m0-9v9" /></svg>'
            },
            {
              label: 'Planlar',
              route: '/dashboard/billing/plans',
              role: 'SystemAdmin',
              roleOnly: true,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M9.568 3H5.25A2.25 2.25 0 0 0 3 5.25v4.318c0 .597.237 1.17.659 1.591l9.581 9.581c.699.699 1.78.872 2.607.33a18.095 18.095 0 0 0 5.223-5.223c.542-.827.369-1.908-.33-2.607L11.16 3.66A2.25 2.25 0 0 0 9.568 3Z" /><path stroke-linecap="round" stroke-linejoin="round" d="M6 6h.008v.008H6V6Z" /></svg>'
            },
            {
              label: 'Ayarlar',
              route: '/dashboard/billing/settings',
              role: 'SystemAdmin',
              roleOnly: true,
              icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M12 21v-8.25M15.75 21v-8.25M8.25 21v-8.25M3 9l9-6 9 6m-1.5 12V10.332A48.36 48.36 0 0 0 12 9.75c-2.551 0-5.056.2-7.5.582V21M3 21h18M12 6.75h.008v.008H12V6.75Z" /></svg>'
            }
          ]
        });

        items.push({
          label: 'OnAl Site Takip',
          route: '/dashboard/site-management',
          role: 'SystemAdmin',
          roleOnly: true,
          icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M2.25 21h19.5m-18-18v18m10.5-18v18m6-13.5V21M6.75 6.75h.75m-.75 3h.75m-.75 3h.75m3-6h.75m-.75 3h.75m-.75 3h.75M6.75 21v-3.375c0-.621.504-1.125 1.125-1.125h2.25c.621 0 1.125.504 1.125 1.125V21M3 3h12m-.75 4.5H21m-3.75 3.75h.008v.008h-.008v-.008Zm0 3h.008v.008h-.008v-.008Zm0 3h.008v.008h-.008v-.008Z" /></svg>'
        });
      }

      items.push({
        label: 'Sistem ayarları',
        icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M10.343 3.94c.09-.542.56-.94 1.11-.94h1.093c.55 0 1.02.398 1.11.94l.149.894c.07.424.384.764.78.93.398.164.855.142 1.205-.108l.737-.527a1.125 1.125 0 0 1 1.45.12l.773.774c.39.389.44 1.002.12 1.45l-.527.737c-.25.35-.272.806-.107 1.204.165.397.505.71.93.78l.893.15c.543.09.94.56.94 1.109v1.094c0 .55-.397 1.02-.94 1.11l-.893.149c-.425.07-.765.383-.93.78-.165.398-.143.854.107 1.204l.527.738c.32.447.269 1.06-.12 1.45l-.774.773a1.125 1.125 0 0 1-1.449.12l-.738-.527c-.35-.25-.806-.272-1.203-.107-.397.165-.71.505-.781.929l-.149.894c-.09.542-.56.94-1.11.94h-1.094c-.55 0-1.019-.398-1.11-.94l-.148-.894c-.071-.424-.384-.764-.781-.93-.398-.164-.854-.142-1.204.108l-.738.527c-.447.32-1.06.269-1.45-.12l-.773-.774a1.125 1.125 0 0 1-.12-1.45l.527-.737c.25-.35.273-.806.108-1.204-.165-.397-.505-.71-.93-.78l-.894-.15c-.542-.09-.94-.56-.94-1.109v-1.094c0-.55.398-1.02.94-1.11l.894-.149c.424-.07.765-.383.93-.78.165-.398.143-.854-.107-1.204l-.527-.738a1.125 1.125 0 0 1 .12-1.45l.773-.773a1.125 1.125 0 0 1 1.45-.12l.737.527c.35.25.807.272 1.204.107.397-.165.71-.505.78-.929l.15-.894Z" /><path stroke-linecap="round" stroke-linejoin="round" d="M15 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z" /></svg>',
        children: [
          {
            label: 'Sistem kayıtları',
            route: '/dashboard/settings/logs',
            permission: ADMIN_PERMISSIONS.operationsView,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M19.5 14.25v-2.625a3.375 3.375 0 0 0-3.375-3.375h-1.5A1.125 1.125 0 0 1 13.5 7.125v-1.5a3.375 3.375 0 0 0-3.375-3.375H8.25m0 12.75h7.5m-7.5 3H12M10.5 2.25H5.625c-.621 0-1.125.504-1.125 1.125v17.25c0 .621.504 1.125 1.125 1.125h12.75c.621 0 1.125-.504 1.125-1.125V11.25a9 9 0 0 0-9-9Z" /></svg>'
          },
          {
            label: 'Kayıt temizleme',
            route: '/dashboard/settings/log-retention',
            permission: ADMIN_PERMISSIONS.operationsView,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M14.74 9l-.346 9m-4.788 0L9.26 9m9.968-3.21c.342.052.682.107 1.022.166m-1.022-.165L18.16 19.673a2.25 2.25 0 0 1-2.244 2.077H8.084a2.25 2.25 0 0 1-2.244-2.077L4.772 5.79m14.456 0a48.108 48.108 0 0 0-3.478-.397m-12 .562c.34-.059.68-.114 1.022-.165m0 0a48.11 48.11 0 0 1 3.478-.397m7.5 0v-.916c0-1.18-.91-2.164-2.09-2.201a51.964 51.964 0 0 0-3.32 0c-1.18.037-2.09 1.022-2.09 2.201v.916m7.5 0a48.667 48.667 0 0 0-7.5 0" /></svg>'
          },
          {
            label: 'Sistem ayarları',
            route: '/dashboard/settings/configurations',
            permission: ADMIN_PERMISSIONS.operationsView,
            icon: '<svg xmlns="http://www.w3.org/2000/svg" fill="none" viewBox="0 0 24 24" stroke-width="1.5" stroke="currentColor"><path stroke-linecap="round" stroke-linejoin="round" d="M10.343 3.94c.09-.542.56-.94 1.11-.94h1.093c.55 0 1.02.398 1.11.94l.149.894c.07.424.384.764.78.93.398.164.855.142 1.205-.108l.737-.527a1.125 1.125 0 0 1 1.45.12l.773.774c.39.389.44 1.002.12 1.45l-.527.737c-.25.35-.272.806-.107 1.204.165.397.505.71.93.78l.893.15c.543.09.94.56.94 1.109v1.094c0 .55-.397 1.02-.94 1.11l-.893.149c-.425.07-.765.383-.93.78-.165.398-.143.854.107 1.204l.527.738c.32.447.269 1.06-.12 1.45l-.774.773a1.125 1.125 0 0 1-1.449.12l-.738-.527c-.35-.25-.806-.272-1.203-.107-.397.165-.71.505-.781.929l-.149.894c-.09.542-.56.94-1.11.94h-1.094c-.55 0-1.019-.398-1.11-.94l-.148-.894c-.071-.424-.384-.764-.781-.93-.398-.164-.854-.142-1.204.108l-.738.527c-.447.32-1.06.269-1.45-.12l-.773-.774a1.125 1.125 0 0 1-.12-1.45l.527-.737c.25-.35.273-.806.108-1.204-.165-.397-.505-.71-.93-.78l-.894-.15c-.542-.09-.94-.56-.94-1.109v-1.094c0-.55.398-1.02.94-1.11l.894-.149c.424-.07.765-.383.93-.78.165-.398.143-.854-.107-1.204l-.527-.738a1.125 1.125 0 0 1 .12-1.45l.773-.773a1.125 1.125 0 0 1 1.45-.12l.737.527c.35.25.807.272 1.204.107.397-.165.71-.505.78-.929l.15-.894Z" /><path stroke-linecap="round" stroke-linejoin="round" d="M15 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z" /></svg>'
          }
        ]
      });
    }

    const permissionByRoute: Record<string, string> = {
      '/dashboard/identity/users': ADMIN_PERMISSIONS.usersView,
      '/dashboard/identity/bulk-users': ADMIN_PERMISSIONS.usersView,
      '/dashboard/identity/registration-sources': ADMIN_PERMISSIONS.usersView,
      '/dashboard/identity/roles': ADMIN_PERMISSIONS.rolesView,
      '/dashboard/identity/permissions': ADMIN_PERMISSIONS.permissionView,
      '/dashboard/identity/institutions': ADMIN_PERMISSIONS.institutionsView,
      '/dashboard/identity/privacy-requests': ADMIN_PERMISSIONS.privacyView,
      '/dashboard/identity/legal-pages': ADMIN_PERMISSIONS.privacyManage,
      '/dashboard/notifications/support': ADMIN_PERMISSIONS.supportView,
      '/dashboard/notifications/email-templates': ADMIN_PERMISSIONS.notificationTemplates,
        '/dashboard/coaching': ADMIN_PERMISSIONS.coachingView,
      '/dashboard/coaching/assignments': ADMIN_PERMISSIONS.coachingView,
      '/dashboard/coaching/assignments/new': ADMIN_PERMISSIONS.coachingManage,
      '/dashboard/coaching/operations': ADMIN_PERMISSIONS.coachingView,
      '/dashboard/coaching/operations/new/session': ADMIN_PERMISSIONS.coachingManage,
      '/dashboard/coaching/operations/new/exam': ADMIN_PERMISSIONS.coachingManage,
      '/dashboard/coaching/operations/new/goal': ADMIN_PERMISSIONS.coachingManage,
      '/dashboard/coaching/cms': ADMIN_PERMISSIONS.coachingContentManage,
      '/dashboard/coaching/catalog': ADMIN_PERMISSIONS.coachingView,
      '/dashboard/coaching/score-models': ADMIN_PERMISSIONS.coachingContentManage,
      '/dashboard/coaching/outcome-approvals': ADMIN_PERMISSIONS.coachingContentManage,
      '/dashboard/coaching/curriculum': ADMIN_PERMISSIONS.coachingContentManage,
      '/dashboard/coaching/curriculum-import': ADMIN_PERMISSIONS.coachingContentManage,
      '/dashboard/coaching/curriculum-history': ADMIN_PERMISSIONS.coachingContentManage,
      '/dashboard/coaching/finance': ADMIN_PERMISSIONS.coachingView,
      '/dashboard/speed-reading': ADMIN_PERMISSIONS.speedReadingView,
      '/dashboard/speed-reading/analytics': ADMIN_PERMISSIONS.speedReadingPlatformAnalytics,
      '/dashboard/speed-reading/progress': ADMIN_PERMISSIONS.speedReadingProgressView,
      '/dashboard/speed-reading/content-configuration': ADMIN_PERMISSIONS.speedReadingSettingsManage,
      '/dashboard/speed-reading/program-progression': ADMIN_PERMISSIONS.speedReadingSettingsManage,
      '/dashboard/speed-reading/visualization-scenes': ADMIN_PERMISSIONS.speedReadingContentManage,
      '/dashboard/speed-reading/language-content': ADMIN_PERMISSIONS.speedReadingContentManage,
      '/dashboard/speed-reading/reports': ADMIN_PERMISSIONS.speedReadingReportView,
      '/dashboard/speed-reading/communications': ADMIN_PERMISSIONS.speedReadingCommunicationsManage,
      '/dashboard/speed-reading/teacher-analytics': ADMIN_PERMISSIONS.speedReadingReportView,
      '/dashboard/speed-reading/catalog': ADMIN_PERMISSIONS.speedReadingContentManage,
      '/dashboard/speed-reading/programs': ADMIN_PERMISSIONS.speedReadingProgramManage,
      '/dashboard/speed-reading/achievements': ADMIN_PERMISSIONS.speedReadingGamificationManage,
      '/dashboard/settings/admin-audit': ADMIN_PERMISSIONS.operationsView,
      '/dashboard/settings/logs': ADMIN_PERMISSIONS.operationsView,
      '/dashboard/settings/log-retention': ADMIN_PERMISSIONS.operationsView,
      '/dashboard/settings/configurations': ADMIN_PERMISSIONS.operationsView
    };

    // Sanitize icons after filtering by server-issued permissions, then order the menu by group (see MENU_GROUPS).
    const visible = items
      .map(i => ({
        ...i,
         children: i.children?.filter((child: any) =>
           (!child.role || roles.includes(child.role)) &&
           (!child.route || child.roleOnly || child.permissions?.some((permission: string) => this.authService.hasPermission(permission)) || this.authService.hasPermission(permissionByRoute[child.route] ?? child.permission)))
      }))
      .filter(i => !i.children || i.children.length > 0)
      .map(i => ({
      ...i,
      iconHtml: this.sanitizer.bypassSecurityTrustHtml(i.icon ?? ''),
      // Sanitize children icons if they exist
      children: i.children ? i.children.map((c: any) => ({ ...c, iconHtml: this.sanitizer.bypassSecurityTrustHtml(c.icon ?? '') })) : undefined
      }));
    return groupMenu(visible);
  });

  async logout() { // Make async
    const confirmed = await this.toaster.confirm(
      'Oturumunuzu sonlandırmak istediğinize emin misiniz?',
      { title: 'Çıkış yap', confirmText: 'Evet, Çıkış yap', cancelText: 'İptal' }
    );

    if (confirmed) {
      this.authService.logout();
    }
  }
}
