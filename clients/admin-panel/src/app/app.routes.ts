import { Routes } from '@angular/router';
import { authGuard, coachingPortalGuard, coachingRoleGuard, managementShellGuard } from './core/auth/auth.guard';
import { eduivmeHomeHost } from './features/public/eduivme-home.guard';
import { studentOnboardingGuard } from './features/coaching-portal/onboarding/onboarding.guard';

export const routes: Routes = [
    // Auth Routes
    {
        path: 'auth',
        loadChildren: () => import('./features/auth/auth.routes').then(m => m.AUTH_ROUTES)
    },

    // Dashboard Routes (Protected by AuthGuard)
    {
        path: 'dashboard',
        // F4: authGuard first (no session → login), then the management role check.
        canActivate: [authGuard, managementShellGuard],
        loadComponent: () => import('./features/dashboard/layout/dashboard-layout/dashboard-layout').then(m => m.DashboardLayoutComponent),
        children: [
            {
                path: '',
                loadChildren: () => import('./features/dashboard/dashboard.routes').then(m => m.DASHBOARD_ROUTES)
            }
        ]
    },

    // Public Koçluk CMS and plan catalog. Coaching administration remains in the dashboard.
    {
        path: 'coaching',
        loadComponent: () => import('./features/coaching-cms/layout/coaching-public-cms-layout.component').then(m => m.CoachingPublicCmsLayoutComponent),
        children: [
            { path: '', loadComponent: () => import('./features/coaching-cms/pages/coaching-public-home.component').then(m => m.CoachingPublicHomeComponent) },
            { path: 'faq', loadComponent: () => import('./features/coaching-cms/pages/coaching-public-faq.component').then(m => m.CoachingPublicFaqComponent) },
            { path: 'pages/sikca-sorulan-sorular', redirectTo: '/coaching/faq', pathMatch: 'full' },
            { path: 'pages/:slug', loadComponent: () => import('./features/coaching-cms/pages/coaching-public-page.component').then(m => m.CoachingPublicPageComponent) },
            // 28.11.2026: the shared contact form of the four sites.
            { path: 'iletisim', loadComponent: () => import('./features/coaching-cms/pages/coaching-public-forms.component').then(m => m.CoachingPublicContactComponent) },
            { path: 'blog', loadComponent: () => import('./features/coaching-cms/pages/coaching-public-blog.component').then(m => m.CoachingPublicBlogComponent) },
            { path: 'blog/:slug', loadComponent: () => import('./features/coaching-cms/pages/coaching-public-blog-post.component').then(m => m.CoachingPublicBlogPostComponent) },
            {
                path: 'newsletter',
                children: [
                    { path: '', pathMatch: 'full', loadComponent: () => import('./features/coaching-cms/pages/coaching-public-forms.component').then(m => m.CoachingNewsletterSignupComponent) },
                    { path: 'confirm', data: { action: 'confirm' }, loadComponent: () => import('./features/coaching-cms/pages/coaching-public-forms.component').then(m => m.CoachingNewsletterResultComponent) },
                    { path: 'unsubscribe', data: { action: 'unsubscribe' }, loadComponent: () => import('./features/coaching-cms/pages/coaching-public-forms.component').then(m => m.CoachingNewsletterResultComponent) },
                ]
            }
        ]
    },

    // One public legal content source shared by Coaching and Speed Reading.
    {
        path: 'legal/:slug',
        loadComponent: () => import('./features/public/legal-page.component').then(m => m.PlatformLegalPageComponent)
    },

    // Student Coaching workspace. Teacher/institution management lives in the staff portal.
    // Paket C (#3): the student's first-login wizard, full screen outside the portal shell.
    {
        path: 'coaching-portal/welcome',
        canActivate: [authGuard, coachingPortalGuard, coachingRoleGuard],
        data: { coachingRoles: ['Student'] },
        loadComponent: () => import('./features/coaching-portal/onboarding/student-onboarding.component').then(m => m.StudentOnboardingComponent)
    },
    {
        path: 'coaching-portal',
        canActivate: [authGuard, coachingPortalGuard],
        canActivateChild: [studentOnboardingGuard],
        loadComponent: () => import('./features/coaching-portal/layout/coaching-portal-layout.component').then(m => m.CoachingPortalLayoutComponent),
        children: [
            {
                path: '',
                loadChildren: () => import('./features/coaching-portal/coaching-portal.routes').then(m => m.COACHING_PORTAL_ROUTES)
            }
        ]
    },

    // Alan adı planı (18.11.2026): an account opened on another group's address is told where it signs in.
    {
        path: 'other-site',
        canActivate: [authGuard],
        loadComponent: () => import('./features/auth/other-site.component').then(m => m.OtherSiteComponent)
    },

    // Redesign 18.11.2026: eduivme.com (and www.) shows the parent brand's own page; other hosts keep the redirect.
    {
        path: '',
        pathMatch: 'full',
        canMatch: [eduivmeHomeHost],
        loadComponent: () => import('./features/public/eduivme-home.component').then(m => m.EduivmeHomeComponent)
    },
    // eduivme.com/urunler/{slug}: a product's page on the parent brand's site (19.11.2026).
    {
        path: 'urunler/:slug',
        canMatch: [eduivmeHomeHost],
        loadComponent: () => import('./features/public/eduivme/eduivme-product-page.component').then(m => m.EduivmeProductPageComponent)
    },

    // 28.11.2026: eduivme.com's contact page and the newsletter's confirmation pages (the shared forms of the four sites).
    {
        path: 'iletisim',
        canMatch: [eduivmeHomeHost],
        loadComponent: () => import('./features/public/eduivme/eduivme-forms-pages.component').then(m => m.EduivmeContactPageComponent)
    },
    {
        path: 'bulten/onay',
        canMatch: [eduivmeHomeHost],
        data: { mode: 'confirm' },
        loadComponent: () => import('./features/public/eduivme/eduivme-forms-pages.component').then(m => m.EduivmeNewsletterPageComponent)
    },
    {
        path: 'bulten/ayril',
        canMatch: [eduivmeHomeHost],
        data: { mode: 'leave' },
        loadComponent: () => import('./features/public/eduivme/eduivme-forms-pages.component').then(m => m.EduivmeNewsletterPageComponent)
    },

    // Default Redirect
    {
        path: '',
        redirectTo: 'dashboard',
        pathMatch: 'full'
    },

    // Unknown address: its own page (no server-side redirect to /dashboard, which the Coaching site does not serve).
    {
        path: '**',
        loadComponent: () => import('./features/not-found/not-found.component').then(m => m.NotFoundComponent)
    }
];
