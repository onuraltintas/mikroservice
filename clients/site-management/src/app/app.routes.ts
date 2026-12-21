import { Routes } from '@angular/router';
import { authGuard, guestGuard, profileGuard, roleGuard, siteGuard } from './core/guards';
import { PropertyRole as R } from './core/models';

const M = [R.Manager];
const OVERSIGHT = [R.Manager, R.Board, R.Auditor];
const MB = [R.Manager, R.Board];

export const APP_ROUTES: Routes = [
  {
    path: '',
    loadComponent: () => import('./layout/public-layout.component').then(m => m.PublicLayoutComponent),
    children: [
      { path: '', loadComponent: () => import('./features/public/landing.page').then(m => m.LandingPage), data: { seo: { own: true } } },
      { path: 'fiyatlar', loadComponent: () => import('./features/public/pricing.page').then(m => m.PricingPage), data: { seo: { own: true } } },
      { path: 'iletisim', loadComponent: () => import('./features/public/contact.page').then(m => m.ContactPage), data: { seo: { own: true } } },
      { path: 'yasal/:doc', loadComponent: () => import('./features/public/legal.page').then(m => m.LegalPage), data: { seo: { own: true } } }
    ]
  },
  {
    path: '',
    loadComponent: () => import('./layout/auth-layout.component').then(m => m.AuthLayoutComponent),
    children: [
      { path: 'giris', canActivate: [guestGuard], loadComponent: () => import('./features/auth/login.page').then(m => m.LoginPage), title: 'Giriş — OnAl Site Takip' },
      { path: 'kayit', canActivate: [guestGuard], loadComponent: () => import('./features/auth/register.page').then(m => m.RegisterPage), title: 'Kayıt — OnAl Site Takip' },
      { path: 'sifremi-unuttum', loadComponent: () => import('./features/auth/forgot.page').then(m => m.ForgotPage), title: 'Şifremi unuttum' },
      { path: 'sifre-yenile', loadComponent: () => import('./features/auth/reset.page').then(m => m.ResetPage), title: 'Yeni şifre' },
      { path: 'eposta-dogrula', loadComponent: () => import('./features/auth/confirm.page').then(m => m.ConfirmPage), title: 'E-posta doğrulama' },
      { path: 'davet/:token', loadComponent: () => import('./features/auth/invite.page').then(m => m.InvitePage), title: 'Davet' },
      { path: 'o/:token', loadComponent: () => import('./features/public/pay.page').then(m => m.PayLinkPage), title: 'Ödeme — OnAl Site Takip' },
      { path: 'gk/:token', loadComponent: () => import('./features/public/meeting-call.page').then(m => m.MeetingCallPage), title: 'Genel kurul çağrısı — OnAl Site Takip' }
    ]
  },
  {
    path: 'panel',
    canActivate: [authGuard],
    loadComponent: () => import('./layout/panel-layout.component').then(m => m.PanelLayoutComponent),
    children: [
      { path: 'profil-tamamla', loadComponent: () => import('./features/onboarding/complete-profile.page').then(m => m.CompleteProfilePage), title: 'Profilinizi tamamlayın' },
      { path: 'baslangic', canActivate: [profileGuard], loadComponent: () => import('./features/onboarding/start.page').then(m => m.StartPage), title: 'Başlayalım' },
      { path: 'kurulum', canActivate: [profileGuard], loadComponent: () => import('./features/onboarding/setup.page').then(m => m.SetupPage), title: 'Site kurulumu' },
      { path: 'katil', canActivate: [profileGuard], loadComponent: () => import('./features/onboarding/join.page').then(m => m.JoinPage), title: 'Siteye katıl' },
      { path: 'bildirimler', loadComponent: () => import('./features/me/inbox.page').then(m => m.InboxPage), title: 'Bildirimler' },
      { path: 'profil', canActivate: [profileGuard], loadComponent: () => import('./features/me/profile.page').then(m => m.ProfilePage), title: 'Profil' },
      {
        path: '', canActivate: [profileGuard, siteGuard], children: [
          { path: '', loadComponent: () => import('./features/dashboard/dashboard.page').then(m => m.DashboardPage), title: 'Panel — OnAl Site Takip' },
          { path: 'odemeler', loadComponent: () => import('./features/resident/payments.page').then(m => m.PaymentsPage), title: 'Ödemelerim' },
          { path: 'odeme-sonuc', loadComponent: () => import('./features/resident/payment-result.page').then(m => m.PaymentResultPage), title: 'Ödeme sonucu' },
          { path: 'genel-kurul/:id', loadComponent: () => import('./features/meetings/meeting-resident.page').then(m => m.MeetingResidentPage), title: 'Genel kurul' },
          { path: 'duyurular', loadComponent: () => import('./features/community/announcements.page').then(m => m.AnnouncementsPage), title: 'Duyurular' },
          { path: 'mevzuat', loadComponent: () => import('./features/legislation/legislation.page').then(m => m.LegislationPage), title: 'Mevzuat' },
          { path: 'talepler', loadComponent: () => import('./features/community/tickets.page').then(m => m.TicketsPage), title: 'Talepler' },
          // 15.12.2026 (Faz 5): the gate, parcels, bookings and maintenance.
          { path: 'ziyaretciler', canActivate: [roleGuard], data: { roles: [...MB, R.Staff, R.Owner, R.Tenant] }, loadComponent: () => import('./features/community/life.pages').then(m => m.VisitorsPage), title: 'Ziyaretçiler' },
          { path: 'kargolar', canActivate: [roleGuard], data: { roles: [...MB, R.Staff, R.Owner, R.Tenant] }, loadComponent: () => import('./features/community/life.pages').then(m => m.ParcelsPage), title: 'Kargolar' },
          { path: 'rezervasyonlar', canActivate: [roleGuard], data: { roles: [...MB, R.Staff, R.Owner, R.Tenant] }, loadComponent: () => import('./features/community/life.pages').then(m => m.ReservationsPage), title: 'Rezervasyonlar' },
          { path: 'bakim', canActivate: [roleGuard], data: { roles: [...MB, R.Staff] }, loadComponent: () => import('./features/community/life.pages').then(m => m.MaintenancePage), title: 'Bakım planı' },
          { path: 'raporlar', canActivate: [roleGuard], data: { roles: OVERSIGHT }, loadComponent: () => import('./features/reports/reports.page').then(m => m.ReportsPage), title: 'Raporlar' },
          {
            path: 'yonetim', children: [
              { path: '', pathMatch: 'full', redirectTo: 'borclandirma' },
              { path: 'borclandirma', canActivate: [roleGuard], data: { roles: MB }, loadComponent: () => import('./features/manage/charges.page').then(m => m.ChargesPage), title: 'Borçlandırma' },
              { path: 'tahsilat', canActivate: [roleGuard], data: { roles: MB }, loadComponent: () => import('./features/manage/collections.page').then(m => m.CollectionsPage), title: 'Tahsilat' },
              { path: 'odeme-bildirimleri', canActivate: [roleGuard], data: { roles: MB }, loadComponent: () => import('./features/manage/notices.page').then(m => m.NoticesPage), title: 'Ödeme bildirimleri' },
              { path: 'ekstre', canActivate: [roleGuard], data: { roles: M }, loadComponent: () => import('./features/manage/statements.page').then(m => m.StatementsPage), title: 'Banka ekstresi' },
              { path: 'genel-kurul', canActivate: [roleGuard], data: { roles: OVERSIGHT }, loadComponent: () => import('./features/meetings/meetings.page').then(m => m.MeetingsPage), title: 'Genel kurul' },
              { path: 'genel-kurul/:id', canActivate: [roleGuard], data: { roles: OVERSIGHT }, loadComponent: () => import('./features/meetings/meeting.page').then(m => m.MeetingPage), title: 'Genel kurul' },
              { path: 'giderler', canActivate: [roleGuard], data: { roles: MB }, loadComponent: () => import('./features/manage/expenses.page').then(m => m.ExpensesPage), title: 'Giderler' },
              // 16.12.2026
              { path: 'bakiyeler', canActivate: [roleGuard], data: { roles: MB }, loadComponent: () => import('./features/manage/balances.page').then(m => m.BalancesPage), title: 'Daire bakiyeleri' },
              { path: 'odenecekler', canActivate: [roleGuard], data: { roles: MB }, loadComponent: () => import('./features/manage/payables.page').then(m => m.PayablesPage), title: 'Ödenecekler' },
              { path: 'yapi', canActivate: [roleGuard], data: { roles: [...MB, R.Staff] }, loadComponent: () => import('./features/manage/structure.page').then(m => m.StructurePage), title: 'Daireler ve sakinler' },
              { path: 'uyeler', canActivate: [roleGuard], data: { roles: M }, loadComponent: () => import('./features/manage/members.page').then(m => m.MembersPage), title: 'Üyeler ve davetler' },
              { path: 'mesajlar', canActivate: [roleGuard], data: { roles: M }, loadComponent: () => import('./features/manage/broadcasts.page').then(m => m.BroadcastsPage), title: 'Mesaj gönder' },
              { path: 'ayarlar', canActivate: [roleGuard], data: { roles: M }, loadComponent: () => import('./features/manage/settings.page').then(m => m.SettingsPage), title: 'Site ayarları' }
            ]
          }
        ]
      }
    ]
  },
  // Old addresses
  { path: 'login', redirectTo: 'giris' },
  { path: 'register', redirectTo: 'kayit' },
  { path: 'forgot-password', redirectTo: 'sifremi-unuttum' },
  { path: 'confirm-email', redirectTo: 'eposta-dogrula' },
  { path: 'invite/:token', redirectTo: 'davet/:token' },
  { path: 'portal', redirectTo: 'panel' },
  { path: '**', loadComponent: () => import('./features/public/not-found.page').then(m => m.NotFoundPage), title: 'Sayfa bulunamadı' }
];
