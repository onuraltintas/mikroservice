import { Routes } from '@angular/router';
import { permissionGuard } from '../../core/auth/auth.guard';
import { ADMIN_PERMISSIONS } from '../../core/auth/permissions';

/** The editors (decision 09.12.2026): whoever holds a content role, or the prompt permission itself. */
export const AI_PROMPT_PERMISSIONS = [ADMIN_PERMISSIONS.aiManage, ADMIN_PERMISSIONS.aiPrompts, ADMIN_PERMISSIONS.contentAuthor,
  ADMIN_PERMISSIONS.contentReview, ADMIN_PERMISSIONS.contentPublish];

/**
 * ADR-005: "Yapay Zekâ" under /dashboard/yapay-zeka. Providers, models, routing and usage are the system admin's;
 * prompts are open to the editors as well. ai-service decides each action again.
 */
export const AI_ROUTES: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'kullanim-alanlari' },
  { path: 'kullanim-alanlari', canActivate: [permissionGuard], data: { permissions: AI_PROMPT_PERMISSIONS }, loadComponent: () => import('./ai-uses.page').then(m => m.AiUsesPage) },
  { path: 'modeller', canActivate: [permissionGuard], data: { permission: ADMIN_PERMISSIONS.aiManage, role: 'SystemAdmin' }, loadComponent: () => import('./ai-models.page').then(m => m.AiModelsPage) },
  { path: 'konusmalar', canActivate: [permissionGuard], data: { permissions: AI_PROMPT_PERMISSIONS }, loadComponent: () => import('./ai-conversations.page').then(m => m.AiConversationsPage) },
  { path: 'isler', canActivate: [permissionGuard], data: { permission: ADMIN_PERMISSIONS.aiManage, role: 'SystemAdmin' }, loadComponent: () => import('./ai-jobs.page').then(m => m.AiJobsPage) },
  { path: 'kullanim', canActivate: [permissionGuard], data: { permission: ADMIN_PERMISSIONS.aiManage, role: 'SystemAdmin' }, loadComponent: () => import('./ai-usage.page').then(m => m.AiUsagePage) }
];
