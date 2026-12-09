import { Routes } from '@angular/router';
import { permissionGuard } from '../../core/auth/auth.guard';
import { ADMIN_PERMISSIONS } from '../../core/auth/permissions';

const ANY_CONTENT = [ADMIN_PERMISSIONS.contentAuthor, ADMIN_PERMISSIONS.contentReview, ADMIN_PERMISSIONS.contentPublish];

/** ADR-002 F1–F2: İçerik Stüdyosu under /dashboard/icerik. Anyone with a content role opens it; the server decides each action. */
export const CONTENT_STUDIO_ROUTES: Routes = [
  { path: '', canActivate: [permissionGuard], data: { permissions: ANY_CONTENT }, loadComponent: () => import('./content-items.page').then(m => m.ContentItemsPage) },
  { path: 'yeni', canActivate: [permissionGuard], data: { permissions: [ADMIN_PERMISSIONS.contentAuthor] }, loadComponent: () => import('./content-new.page').then(m => m.ContentNewPage) },
  { path: 'ice-aktar', canActivate: [permissionGuard], data: { permissions: [ADMIN_PERMISSIONS.contentAuthor] }, loadComponent: () => import('./content-import.page').then(m => m.ContentImportPage) },
  { path: 'sablonlar', canActivate: [permissionGuard], data: { permissions: ANY_CONTENT, role: 'SystemAdmin' }, loadComponent: () => import('./content-templates.page').then(m => m.ContentTemplatesPage) },
  // ADR-004 L1.7: maxöğren topic packages, for the editors (Permissions.Learning.Manage).
  { path: 'konu-paketleri', canActivate: [permissionGuard], data: { permissions: [ADMIN_PERMISSIONS.learningManage] }, loadComponent: () => import('./topic-packages.page').then(m => m.TopicPackagesPage) },
  // ADR-004 L4.1–L4.3: students' reports and items offered to the platform.
  { path: 'kuyruk', canActivate: [permissionGuard], data: { permissions: [ADMIN_PERMISSIONS.learningManage] }, loadComponent: () => import('./content-queue.page').then(m => m.ContentQueuePage) },
  { path: ':id/yazdir', canActivate: [permissionGuard], data: { permissions: ANY_CONTENT }, loadComponent: () => import('./content-print.page').then(m => m.ContentPrintPage) },
  { path: ':id', canActivate: [permissionGuard], data: { permissions: ANY_CONTENT }, loadComponent: () => import('./content-editor.page').then(m => m.ContentEditorPage) }
];
