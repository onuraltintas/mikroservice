import { Routes } from '@angular/router';
import { signedInGuard, visitorOnly } from './session';

export const routes: Routes = [
  { path: 'giris', title: 'Giriş · maxöğren', loadComponent: () => import('./pages/login.page').then(m => m.LoginPage) },
  // 11.12.2026: the student opens an account here, as on maxkoç and Hızlı Okuma.
  { path: 'kayit', title: 'Kayıt · maxöğren', loadComponent: () => import('./pages/account.pages').then(m => m.RegisterPage) },
  { path: 'kayit/google', title: 'Kaydını tamamla · maxöğren', loadComponent: () => import('./pages/account.pages').then(m => m.GoogleFinishPage) },
  { path: 'eposta-dogrula', title: 'E-posta doğrulama · maxöğren', loadComponent: () => import('./pages/account.pages').then(m => m.VerifyEmailPage) },
  { path: 'sifremi-unuttum', title: 'Şifremi unuttum · maxöğren', loadComponent: () => import('./pages/account.pages').then(m => m.ForgotPasswordPage) },
  { path: 'sifre-yenile', title: 'Yeni şifre · maxöğren', loadComponent: () => import('./pages/account.pages').then(m => m.ResetPasswordPage) },
  { path: 'yasal/:slug', title: 'Yasal metin · maxöğren', loadComponent: () => import('./pages/account.pages').then(m => m.LegalPageView) },
  // 11.12.2026: the site (site-service, edited in the admin panel) for a visitor; the panel below for a student.
  { path: '', pathMatch: 'full', canMatch: [visitorOnly], title: 'maxöğren', loadComponent: () => import('./pages/landing.page').then(m => m.LandingPage) },
  {
    path: '', canActivate: [signedInGuard], children: [
      { path: '', title: 'Ana sayfa · maxöğren', loadComponent: () => import('./pages/home.page').then(m => m.HomePage) },
      { path: 'derslerim', title: 'Derslerim · maxöğren', loadComponent: () => import('./pages/lessons.page').then(m => m.LessonsPage) },
      { path: 'ders/:id', title: 'Ders · maxöğren', loadComponent: () => import('./pages/lesson.page').then(m => m.LessonPageComponent) },
      { path: 'konu/:id', title: 'Konu · maxöğren', loadComponent: () => import('./pages/topic.page').then(m => m.TopicPageComponent) },
      { path: 'icerik/:id', title: 'İçerik · maxöğren', loadComponent: () => import('./pages/item.page').then(m => m.ItemPage) },
      { path: 'test/:id', title: 'Test · maxöğren', loadComponent: () => import('./pages/test.page').then(m => m.TestPage) },
      { path: 'test/:id/sonuc', title: 'Test sonucu · maxöğren', loadComponent: () => import('./pages/result.page').then(m => m.ResultPage) },
      { path: 'odevlerim', title: 'Ödevlerim · maxöğren', loadComponent: () => import('./pages/assignments.page').then(m => m.AssignmentsPage) },
      { path: 'odev/:id', title: 'Ödev · maxöğren', loadComponent: () => import('./pages/assignment.page').then(m => m.AssignmentPage) },
      { path: 'raporlarim', title: 'Raporlarım · maxöğren', loadComponent: () => import('./pages/reports.page').then(m => m.ReportsPage) },
      { path: 'bildirimler', title: 'Bildirimler · maxöğren', loadComponent: () => import('./pages/notifications.page').then(m => m.NotificationsPage) },
      { path: 'paketlerim', title: 'Paketlerim · maxöğren', loadComponent: () => import('./pages/packages.page').then(m => m.PackagesPage) },
      { path: 'yardimci', title: 'Çalışma yardımcısı · maxöğren', loadComponent: () => import('./pages/tutor.page').then(m => m.TutorPage) },
      { path: 'yardimci/:id', title: 'Çalışma yardımcısı · maxöğren', loadComponent: () => import('./pages/tutor.page').then(m => m.TutorPage) },
      { path: 'profilim', title: 'Profilim · maxöğren', loadComponent: () => import('./pages/profile.page').then(m => m.ProfilePage) },
      { path: 'velim', title: 'Velim · maxöğren', loadComponent: () => import('./pages/parent.page').then(m => m.ParentPage) },
      { path: 'takibimdekiler', title: 'Takibimdekiler · maxöğren', loadComponent: () => import('./pages/saved.page').then(m => m.SavedPage) }
    ]
  },
  { path: '**', redirectTo: '' }
];
