import { Routes } from '@angular/router';

export const APP_ROUTES: Routes = [
  {
    path: '',
    loadComponent: () => import('./features/public/landing.component').then(m => m.LandingComponent)
  },
  {
    path: 'login',
    loadComponent: () => import('./features/auth/login.component').then(m => m.LoginComponent)
  },
  {
    path: 'register',
    loadComponent: () => import('./features/auth/register.component').then(m => m.RegisterComponent)
  },
  {
    path: 'forgot-password',
    loadComponent: () => import('./features/auth/forgot-password.component').then(m => m.ForgotPasswordComponent)
  },
  {
    path: 'confirm-email',
    loadComponent: () => import('./features/auth/confirm-email.component').then(m => m.ConfirmEmailComponent)
  },
  {
    path: 'invite/:token',
    loadComponent: () => import('./features/auth/invite-accept.component').then(m => m.InviteAcceptComponent)
  },
  {
    path: 'setup',
    loadComponent: () => import('./features/setup/setup-wizard.component').then(m => m.SetupWizardComponent)
  },
  {
    path: 'onboarding/profile',
    loadComponent: () => import('./features/onboarding/profile-onboarding.component').then(m => m.ProfileOnboardingComponent)
  },
  {
    path: 'onboarding/join',
    loadComponent: () => import('./features/onboarding/join-property.component').then(m => m.JoinPropertyComponent)
  },
  {
    path: 'portal',
    loadComponent: () => import('./features/portal/portal-shell.component').then(m => m.PortalShellComponent)
  },
  {
    path: 'portal/members',
    loadComponent: () => import('./features/members/members-roles.component').then(m => m.MembersRolesComponent)
  },
  {
    path: 'portal/finance',
    loadComponent: () => import('./features/finance/finance-workspace.component').then(m => m.FinanceWorkspaceComponent)
  },
  {
    path: 'portal/reports',
    loadComponent: () => import('./features/reports/reports-audit.component').then(m => m.ReportsAuditComponent)
  },
  {
    path: 'portal/residence',
    loadComponent: () => import('./features/residence/residence-hub.component').then(m => m.ResidenceHubComponent)
  },
  { path: '**', redirectTo: '' }
];
