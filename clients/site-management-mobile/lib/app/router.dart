import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../core/prefs.dart';
import '../core/session.dart';
import '../features/auth/auth_screens.dart';
import '../features/manage/admin_screens.dart';
import '../features/manage/daily_screens.dart';
import '../features/manage/manage_screens.dart';
import '../features/manage/payables_screens.dart';
import '../features/meetings/meeting_screens.dart';
import '../features/me/me_screens.dart';
import '../features/onboarding/onboarding_screens.dart';
import '../features/public/pay_link_screen.dart';
import '../features/reports/report_screens.dart';
import '../features/resident/resident_screens.dart';
import '../features/staff/staff_screens.dart';
import '../features/resident/ticket_screens.dart';
import '../features/legislation/legislation_screen.dart';
import 'shell.dart';
import 'theme.dart';

const _guest = ['/giris', '/kayit', '/sifremi-unuttum', '/tanitim'];

/// Pages anyone opens from a link, signed in or not: e-mail verification, password reset, a personal payment link.
const _open = ['/eposta-dogrula', '/sifre-yenile', '/o/', '/davet/'];

/// Signed-in pages any role may open (the rest are checked against the role below).
const _anyRole = ['/', '/katil', '/hesap', '/bildirimler', '/duyurular', '/talepler', '/odeme', '/daha-fazla', '/faturalar'];

/// Where a user in this session state should be sent when opening [uri]; null means stay.
/// While the session loads the app waits on the splash, remembering the address (a deep link) in `to`.
String? redirectFor(SessionState s, Uri uri, {bool introSeen = true}) {
  final loc = uri.path;
  if (!s.ready) return loc == '/acilis' ? null : '/acilis?to=${Uri.encodeComponent(uri.toString())}';
  if (loc == '/acilis') {
    final to = uri.queryParameters['to'];
    return to == null || to.startsWith('/acilis') ? '/' : to;
  }
  if (_open.any(loc.startsWith)) return null;
  final guest = _guest.any(loc.startsWith);
  if (!s.signedIn) {
    if (!introSeen && loc != '/tanitim') return '/tanitim';
    return guest ? null : '/giris';
  }
  if (guest) return '/';
  if (!s.profileDone) return loc == '/profil-tamamla' ? null : '/profil-tamamla';
  if (loc == '/profil-tamamla') return '/';
  if (s.sites.isEmpty) return loc == '/katil' || loc == '/hesap' ? null : '/katil';
  if (_anyRole.any((p) => p == '/' ? loc == '/' : loc.startsWith(p))) return null;
  const board = ['/havaleler', '/tahsilat', '/borclular', '/daire', '/giderler', '/odenecekler', '/borclandirma', '/daireler'];
  if (board.any(loc.startsWith) && !s.isBoard) return '/';
  const manager = ['/mesaj', '/uyeler', '/ayarlar'];
  if (manager.any(loc.startsWith) && !s.isManager) return '/';
  if (loc.startsWith('/raporlar') && !s.isOversight) return '/';
  if (loc.startsWith('/genel-kurul/') || loc == '/genel-kurul') { if (!s.isOversight) return '/'; }
  const staffish = ['/ziyaretciler', '/kargolar', '/rezervasyonlar'];
  if (staffish.any(loc.startsWith) && !(s.isStaff || s.isBoard || s.isResident)) return '/';
  if (loc.startsWith('/bakim') && !(s.isStaff || s.isBoard)) return '/';
  return null;
}

/// Lets go_router re-run redirects whenever the session changes.
class _SessionListenable extends ChangeNotifier {
  _SessionListenable(Ref ref) {
    ref.listen(sessionProvider, (_, __) => notifyListeners());
    ref.listen(prefsProvider, (_, __) => notifyListeners());
  }
}

final routerProvider = Provider<GoRouter>((ref) {
  final listen = _SessionListenable(ref);
  ref.onDispose(listen.dispose);
  return GoRouter(
    initialLocation: '/acilis',
    refreshListenable: listen,
    redirect: (_, st) => redirectFor(ref.read(sessionProvider), st.uri, introSeen: ref.read(prefsProvider).introSeen),
    routes: [
      GoRoute(path: '/acilis', builder: (_, __) => const SplashScreen()),
      GoRoute(path: '/tanitim', builder: (_, __) => const IntroScreen()),
      GoRoute(path: '/eposta-dogrula', builder: (_, st) => ConfirmEmailScreen(
          userId: st.uri.queryParameters['userId'] ?? '', token: st.uri.queryParameters['token'] ?? '')),
      GoRoute(path: '/sifre-yenile', builder: (_, st) => ResetPasswordScreen(
          email: st.uri.queryParameters['email'] ?? '', token: st.uri.queryParameters['token'] ?? '')),
      GoRoute(path: '/o/:token', builder: (_, st) => PayLinkScreen(token: st.pathParameters['token']!, intentId: st.uri.queryParameters['odeme'])),
      GoRoute(path: '/giris', builder: (_, st) => LoginScreen(invite: st.uri.queryParameters['invite'])),
      GoRoute(path: '/kayit', builder: (_, st) => RegisterScreen(invite: st.uri.queryParameters['invite'])),
      GoRoute(path: '/sifremi-unuttum', builder: (_, __) => const ForgotScreen()),
      GoRoute(path: '/davet/:token', builder: (_, st) => InviteScreen(token: st.pathParameters['token']!)),
      GoRoute(path: '/profil-tamamla', builder: (_, __) => const CompleteProfileScreen()),
      GoRoute(path: '/katil', builder: (_, __) => const JoinScreen()),
      GoRoute(path: '/odeme-sonuc', builder: (_, st) => PaymentResultScreen(intentId: st.uri.queryParameters['odeme'] ?? '')),
      GoRoute(path: '/mesaj', builder: (_, __) => const BroadcastScreen()),
      GoRoute(path: '/faturalar', builder: (_, __) => const SharedInvoicesScreen()),
      GoRoute(path: '/talepler/:id', builder: (_, st) => TicketDetailScreen(id: st.pathParameters['id']!)),
      GoRoute(path: '/daire/:id', builder: (_, st) => UnitScreen(id: st.pathParameters['id']!)),
      GoRoute(path: '/giderler', builder: (_, __) => const ExpensesScreen()),
      GoRoute(path: '/odenecekler', builder: (_, __) => const PayablesScreen()),
      GoRoute(path: '/genel-kurul', builder: (_, __) => const MeetingsScreen()),
      GoRoute(path: '/genel-kurul/:id', builder: (_, st) => MeetingScreen(id: st.pathParameters['id']!)),
      GoRoute(path: '/genel-kurul-sakin/:id', builder: (_, st) => MeetingResidentScreen(id: st.pathParameters['id']!)),
      GoRoute(path: '/borclandirma', builder: (_, __) => const ChargeScreen()),
      GoRoute(path: '/daireler', builder: (_, __) => const UnitsScreen()),
      GoRoute(path: '/uyeler', builder: (_, __) => const MembersScreen()),
      GoRoute(path: '/ayarlar', builder: (_, __) => const SettingsScreen()),
      GoRoute(path: '/rezervasyonlar', builder: (_, __) => const ReservationsScreen()),
      GoRoute(path: '/bakim', builder: (_, __) => const MaintenanceScreen()),
      GoRoute(path: '/raporlar/:kind', builder: (_, st) => ReportScreen(kind: st.pathParameters['kind']!)),
      ShellRoute(
        builder: (_, st, child) => AppShell(location: st.uri.path, child: child),
        routes: [
          GoRoute(path: '/', builder: (_, __) => const HomeScreen()),
          GoRoute(path: '/odemeler', builder: (_, __) => const PaymentsScreen()),
          GoRoute(path: '/talepler', builder: (_, __) => const TicketsScreen()),
          GoRoute(path: '/havaleler', builder: (_, __) => const NoticesScreen()),
          GoRoute(path: '/tahsilat', builder: (_, st) => CollectScreen(unitId: st.uri.queryParameters['daire'])),
          GoRoute(path: '/borclular', builder: (_, st) => DebtorsScreen(remind: st.uri.queryParameters['hatirlat'] == '1')),
          GoRoute(path: '/ziyaretciler', builder: (_, __) => const VisitorsScreen()),
          GoRoute(path: '/kargolar', builder: (_, __) => const ParcelsScreen()),
          GoRoute(path: '/bildirimler', builder: (_, __) => const InboxScreen()),
          GoRoute(path: '/duyurular', builder: (_, __) => const AnnouncementsScreen()),
          GoRoute(path: '/mevzuat', builder: (_, st) => LegislationScreen(article: st.uri.queryParameters['madde'])),
          GoRoute(path: '/raporlar', builder: (_, __) => const ReportsScreen()),
          GoRoute(path: '/daha-fazla', builder: (_, __) => const MoreScreen()),
          GoRoute(path: '/hesap', builder: (_, __) => const ProfileScreen()),
        ],
      ),
    ],
  );
});

/// The home tab: managers, board members and auditors see the site's numbers; residents see what they owe.
class HomeScreen extends ConsumerWidget {
  const HomeScreen({super.key});
  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final s = ref.watch(sessionProvider);
    return KeyedSubtree(key: ValueKey(s.siteId), child: s.isOversight ? const ManagerHome() : const ResidentHome());
  }
}

class SplashScreen extends StatelessWidget {
  const SplashScreen({super.key});
  @override
  Widget build(BuildContext context) => Scaffold(
        backgroundColor: context.c.brand,
        body: const Center(child: BrandMark(size: 76)),
      );
}
