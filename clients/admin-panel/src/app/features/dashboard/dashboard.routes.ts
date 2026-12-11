import { Routes } from '@angular/router';
import { permissionGuard } from '../../core/auth/auth.guard';
import { ADMIN_PERMISSIONS } from '../../core/auth/permissions';

export const DASHBOARD_ROUTES: Routes = [
    // eduivme sitesi (19.11.2026): every word of eduivme.com, kept in site-service; the system admin only.
    { path: 'eduivme', pathMatch: 'full', redirectTo: 'eduivme/home' },
    {
        path: 'eduivme/:view',
        canActivate: [permissionGuard],
        data: { role: 'SystemAdmin' },
        loadComponent: () => import('../eduivme-site/eduivme-site-admin.component').then(m => m.EduivmeSiteAdminComponent)
    },
    // "Abonelik ve Ödeme" (billing service, stage 1): one section for every product; the system admin only.
    {
        path: 'billing/overview',
        canActivate: [permissionGuard],
        data: { role: 'SystemAdmin' },
        loadComponent: () => import('../billing/billing-overview').then(m => m.BillingOverviewComponent)
    },
    {
        path: 'billing/orders',
        canActivate: [permissionGuard],
        data: { role: 'SystemAdmin' },
        loadComponent: () => import('../billing/billing-orders').then(m => m.BillingOrdersComponent)
    },
    {
        path: 'billing/statements',
        canActivate: [permissionGuard],
        data: { role: 'SystemAdmin' },
        loadComponent: () => import('../billing/billing-statements').then(m => m.BillingStatementsComponent)
    },
    {
        path: 'billing/withdrawals',
        canActivate: [permissionGuard],
        data: { role: 'SystemAdmin' },
        loadComponent: () => import('../billing/billing-withdrawals').then(m => m.BillingWithdrawalsComponent)
    },
    {
        path: 'billing/coupons',
        canActivate: [permissionGuard],
        data: { role: 'SystemAdmin' },
        loadComponent: () => import('../billing/billing-coupons').then(m => m.BillingCouponsComponent)
    },
    {
        path: 'billing/subscriptions',
        canActivate: [permissionGuard],
        data: { role: 'SystemAdmin' },
        loadComponent: () => import('../billing/billing-subscriptions').then(m => m.BillingSubscriptionsComponent)
    },
    {
        path: 'billing/products',
        canActivate: [permissionGuard],
        data: { role: 'SystemAdmin' },
        loadComponent: () => import('../billing/billing-products').then(m => m.BillingProductsComponent)
    },
    {
        path: 'billing/plans',
        canActivate: [permissionGuard],
        data: { role: 'SystemAdmin' },
        loadComponent: () => import('../billing/billing-plans').then(m => m.BillingPlansComponent)
    },
    {
        path: 'billing/settings',
        canActivate: [permissionGuard],
        data: { role: 'SystemAdmin' },
        loadComponent: () => import('../billing/billing-settings').then(m => m.BillingSettingsComponent)
    },
    // maxkampüs (Kurs Yönetimi), 19.11.2026: the product moved to maxkampus.com; its institutions, site, contact messages
    // and newsletter are managed under one menu. The old address leads to the overview.
    { path: 'course-management', pathMatch: 'full', redirectTo: 'maxkampus/overview' },
    { path: 'maxkampus', pathMatch: 'full', redirectTo: 'maxkampus/overview' },
    {
        path: 'maxkampus/overview',
        canActivate: [permissionGuard],
        data: { role: 'SystemAdmin' },
        loadComponent: () => import('../course-management/course-management-admin.component').then(m => m.CourseManagementAdminComponent)
    },
    { path: 'maxkampus/site', pathMatch: 'full', redirectTo: 'maxkampus/site/home' },
    {
        path: 'maxkampus/site/:view',
        canActivate: [permissionGuard],
        data: { role: 'SystemAdmin', site: 'maxkampus' },
        loadComponent: () => import('../eduivme-site/eduivme-site-admin.component').then(m => m.EduivmeSiteAdminComponent)
    },
    // 11.12.2026: maxogren.eduivme.com's home page (the same editor, site maxogren).
    { path: 'maxogren/site', pathMatch: 'full', redirectTo: 'maxogren/site/home' },
    {
        path: 'maxogren/site/:view',
        canActivate: [permissionGuard],
        data: { role: 'SystemAdmin', site: 'maxogren' },
        loadComponent: () => import('../eduivme-site/eduivme-site-admin.component').then(m => m.EduivmeSiteAdminComponent)
    },
    // 28.11.2026: the four sites' contact messages, newsletter addresses and newsletters are one screen with a site picker.
    { path: 'maxkampus/messages', redirectTo: 'forms/maxkampus/messages', pathMatch: 'full' },
    { path: 'maxkampus/subscribers', redirectTo: 'forms/maxkampus/subscribers', pathMatch: 'full' },
    {
        path: 'forms/:tab',
        canActivate: [permissionGuard],
        data: { role: 'SystemAdmin' },
        loadComponent: () => import('../site-forms/site-forms-admin.component').then(m => m.SiteFormsAdminComponent)
    },
    {
        path: 'forms/:site/:tab',
        canActivate: [permissionGuard],
        data: { role: 'SystemAdmin' },
        loadComponent: () => import('../site-forms/site-forms-admin.component').then(m => m.SiteFormsAdminComponent)
    },
    {
        path: 'site-management',
        canActivate: [permissionGuard],
        data: { role: 'SystemAdmin' },
        loadComponent: () => import('../site-management/site-management-admin.component').then(m => m.SiteManagementAdminComponent)
    },
    {
        // ADR-002 F1: İçerik Stüdyosu (questions, their review and publishing); each page checks the content roles.
        path: 'icerik',
        loadChildren: () => import('../content-studio/content-studio.routes').then(m => m.CONTENT_STUDIO_ROUTES)
    },
    {
        // ADR-005: Yapay Zekâ (providers, models, uses and prompts, usage and cost); each page checks its own permission.
        path: 'yapay-zeka',
        loadChildren: () => import('../ai/ai.routes').then(m => m.AI_ROUTES)
    },
    {
        // ADR-003 A4 (09.12.2026): the curriculum's change history and bulk import of the lesson–unit–topic tree.
        path: 'coaching/curriculum-history',
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.coachingContentManage, role: 'SystemAdmin' },
        loadComponent: () => import('./pages/coaching-curriculum-history').then(m => m.CoachingCurriculumHistoryComponent)
    },
    {
        path: 'coaching/curriculum-import',
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.coachingContentManage, role: 'SystemAdmin' },
        loadComponent: () => import('./pages/coaching-curriculum-import').then(m => m.CoachingCurriculumImportComponent)
    },
    {
        path: 'coaching/curriculum',
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.coachingContentManage, role: 'SystemAdmin' },
        loadComponent: () => import('./pages/coaching-curriculum-manager.component').then(m => m.CoachingCurriculumManagerComponent)
    },
    {
        // Roadmap O5: yearly LGS and YKS score models for the students' estimates.
        path: 'coaching/score-models',
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.coachingContentManage, role: 'SystemAdmin' },
        loadComponent: () => import('./pages/coaching-score-models').then(m => m.CoachingScoreModelsComponent)
    },
    {
        // KM7 (01.11.2026): the topic–outcome link review queue.
        path: 'coaching/outcome-approvals',
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.coachingContentManage, role: 'SystemAdmin' },
        loadComponent: () => import('./pages/coaching-outcome-approvals').then(m => m.CoachingOutcomeApprovalsComponent)
    },
    {
        path: 'coaching/catalog',
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.coachingView, role: 'SystemAdmin' },
        loadComponent: () => import('./pages/coaching-catalog').then(m => m.CoachingCatalogComponent)
    },
      {
        path: 'coaching/finance', canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.coachingView, role: 'SystemAdmin' },
        loadComponent: () => import('./pages/coaching-finance').then(m => m.CoachingAdminFinanceComponent)
      },
    {
        path: '',
        loadComponent: () => import('./pages/dashboard-home/dashboard-home').then(m => m.DashboardHomeComponent),
        pathMatch: 'full'
    },
    {
        path: 'identity/profile',
        loadComponent: () => import('../identity/pages/profile-settings/profile-settings').then(m => m.ProfileSettingsComponent)
    },
    {
        path: 'identity',
        canActivateChild: [permissionGuard],
        loadChildren: () => import('../identity/identity.routes').then(m => m.IDENTITY_ROUTES)
    },
    {
      path: 'coaching/cms',
      canActivate: [permissionGuard],
      data: { permission: ADMIN_PERMISSIONS.coachingContentManage },
      loadComponent: () => import('./pages/coaching-cms').then(m => m.CoachingCmsComponent)
    },
    {
        path: 'coaching/assignments/new',
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.coachingManage },
        loadComponent: () => import('./pages/coaching-assignment-create').then(m => m.CoachingAssignmentCreateComponent)
    },
    {
        path: 'coaching/assignments',
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.coachingView },
        loadComponent: () => import('./pages/coaching-assignments').then(m => m.CoachingAssignmentsComponent)
    },
    {
        path: 'speed-reading/institutions/:institutionId',
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.institutionsManage },
        loadComponent: () => import('./pages/speed-reading-institution-roster').then(m => m.SpeedReadingInstitutionRosterComponent)
    },
    {
        path: 'speed-reading/analytics',
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.speedReadingPlatformAnalytics, defaultTab: 'platform' },
        loadComponent: () => import('./pages/speed-reading-analytics').then(m => m.SpeedReadingAnalyticsComponent)
    },
    {
        path: 'speed-reading/progress',
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.speedReadingProgressView, defaultTab: 'progress' },
        loadComponent: () => import('./pages/speed-reading-analytics').then(m => m.SpeedReadingAnalyticsComponent)
    },
    {
      path: 'speed-reading/content-configuration',
      canActivate: [permissionGuard],
      data: { permission: ADMIN_PERMISSIONS.speedReadingSettingsManage },
      loadComponent: () => import('./pages/speed-reading-content-configuration').then(m => m.SpeedReadingContentConfigurationComponent)
    },
    {
      path: 'speed-reading/program-progression',
      canActivate: [permissionGuard],
      data: { permission: ADMIN_PERMISSIONS.speedReadingSettingsManage },
      loadComponent: () => import('./pages/speed-reading-program-progression').then(m => m.SpeedReadingProgramProgressionComponent)
    },
    {
      path: 'speed-reading/visualization-scenes',
      canActivate: [permissionGuard],
      data: { permission: ADMIN_PERMISSIONS.speedReadingContentManage },
      loadComponent: () => import('./pages/speed-reading-visualization-scenes').then(m => m.SpeedReadingVisualizationScenesComponent)
    },
    {
      path: 'speed-reading/language-content',
      canActivate: [permissionGuard],
      data: { permission: ADMIN_PERMISSIONS.speedReadingContentManage },
      loadComponent: () => import('./pages/speed-reading-language-content').then(m => m.SpeedReadingLanguageContentComponent)
    },
    {
      path: 'speed-reading/reports',
      canActivate: [permissionGuard],
      data: { permission: ADMIN_PERMISSIONS.speedReadingReportView },
      loadComponent: () => import('./pages/speed-reading-reports').then(m => m.SpeedReadingReportsComponent)
    },
    {
      path: 'speed-reading/communications',
      canActivate: [permissionGuard],
      data: { permissions: [ADMIN_PERMISSIONS.speedReadingContentManage, ADMIN_PERMISSIONS.speedReadingCommunicationsManage] },
      loadComponent: () => import('./pages/speed-reading-communications').then(m => m.SpeedReadingCommunicationsComponent)
    },
    {
      path: 'speed-reading/teacher-analytics',
      canActivate: [permissionGuard],
      data: { permission: ADMIN_PERMISSIONS.speedReadingReportView, defaultTab: 'teacher' },
      loadComponent: () => import('./pages/speed-reading-analytics').then(m => m.SpeedReadingAnalyticsComponent)
    },
    {
      path: 'speed-reading/catalog',
      canActivate: [permissionGuard],
      data: { permission: ADMIN_PERMISSIONS.speedReadingContentManage, defaultTab: 'content' },
      loadComponent: () => import('./pages/speed-reading-catalog').then(m => m.SpeedReadingCatalogComponent)
    },
    {
      path: 'speed-reading/programs',
      canActivate: [permissionGuard],
      data: { permission: ADMIN_PERMISSIONS.speedReadingProgramManage, defaultTab: 'programs' },
      loadComponent: () => import('./pages/speed-reading-catalog').then(m => m.SpeedReadingCatalogComponent)
    },
    {
      path: 'speed-reading/achievements',
      canActivate: [permissionGuard],
      data: { permission: ADMIN_PERMISSIONS.speedReadingGamificationManage, defaultTab: 'achievements' },
      loadComponent: () => import('./pages/speed-reading-catalog').then(m => m.SpeedReadingCatalogComponent)
    },
    {
        path: 'speed-reading',
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.speedReadingView },
        loadComponent: () => import('./pages/speed-reading-overview').then(m => m.SpeedReadingOverviewComponent)
    },
    {
        path: 'coaching/assignments/:id/edit',
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.coachingManage },
        loadComponent: () => import('./pages/coaching-assignment-edit').then(m => m.CoachingAssignmentEditComponent)
    },
    {
        path: 'coaching/assignments/:id',
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.coachingView },
        loadComponent: () => import('./pages/coaching-assignment-detail').then(m => m.CoachingAssignmentDetailComponent)
    },
    ...(['session', 'exam', 'goal'] as const).map(resource => ({
        path: `coaching/operations/new/${resource}`,
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.coachingManage, resource },
        loadComponent: () => import('./pages/coaching-resource-create').then(m => m.CoachingResourceCreateComponent)
    })),
    ...(['session', 'exam', 'goal'] as const).map(resource => ({
        path: `coaching/operations/${resource}/:id/edit`,
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.coachingManage, resource },
        loadComponent: () => import('./pages/coaching-resource-edit').then(m => m.CoachingResourceEditComponent)
    })),
    ...(['session', 'exam'] as const).map(resource => ({
        path: `coaching/operations/${resource}/:id`,
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.coachingView, resource },
        loadComponent: () => import('./pages/coaching-resource-detail').then(m => m.CoachingResourceDetailComponent)
    })),
    {
        path: 'coaching/operations',
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.coachingView },
        loadComponent: () => import('./pages/coaching-operational').then(m => m.CoachingOperationalComponent)
    },
    ...(['students', 'teachers'] as const).flatMap(kind => [
        {
            path: `coaching/${kind}/:id`,
            canActivate: [permissionGuard],
            data: { permission: ADMIN_PERMISSIONS.coachingView, kind },
            loadComponent: () => import('./pages/coaching-people').then(m => m.CoachingPeopleComponent)
        },
        {
            path: `coaching/${kind}`,
            canActivate: [permissionGuard],
            data: { permission: ADMIN_PERMISSIONS.coachingView, kind },
            loadComponent: () => import('./pages/coaching-people').then(m => m.CoachingPeopleComponent)
        }
    ]),
    {
        path: 'coaching',
        canActivate: [permissionGuard],
        data: { permission: ADMIN_PERMISSIONS.coachingView },
        loadComponent: () => import('./pages/coaching-overview').then(m => m.CoachingOverviewComponent)
    },
    {
        path: 'notifications',
        loadChildren: () => import('../notifications/notifications.routes').then(m => m.NOTIFICATION_ROUTES)
    },
    {
        path: 'settings/admin-audit',
        canActivate: [permissionGuard],
        loadComponent: () => import('../settings/pages/admin-audit/admin-audit.component').then(m => m.AdminAuditComponent),
        data: { title: 'Yönetici Denetim Kayıtları', permission: ADMIN_PERMISSIONS.operationsView, role: 'SystemAdmin' }
    },
    {
        path: 'settings/logs',
        canActivate: [permissionGuard],
        loadComponent: () => import('../settings/pages/logs/logs.component').then(m => m.SystemLogsComponent),
        data: { title: 'System Logs', permission: ADMIN_PERMISSIONS.operationsView }
    },
    {
        path: 'settings/log-retention',
        canActivate: [permissionGuard],
        loadComponent: () => import('../settings/pages/log-retention/log-retention.component').then(m => m.LogRetentionComponent),
        data: { title: 'Log Saklama Ayarları', permission: ADMIN_PERMISSIONS.operationsView }
    },
    {
        path: 'settings/configurations',
        canActivate: [permissionGuard],
        loadComponent: () => import('../settings/pages/configurations/configurations.component').then(m => m.ConfigurationsComponent),
        data: { title: 'Sistem ayarları', permission: ADMIN_PERMISSIONS.operationsView }
    }
];
