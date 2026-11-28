import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../core/session.dart';
import '../features/auth/auth_screens.dart';
import '../features/manage/manage_screens.dart';
import '../features/me/me_screens.dart';
import '../features/onboarding/onboarding_screens.dart';
import '../features/resident/resident_screens.dart';
import 'shell.dart';
import 'theme.dart';

const _guest = ['/giris', '/kayit', '/sifremi-unuttum'];

/// Where a user in this session state should be sent when opening [uri]; null means stay.
/// While the session loads the app waits on the splash, remembering the address (a deep link) in `to`.
String? redirectFor(SessionState s, Uri uri) {
  final loc = uri.path;
  if (!s.ready) return loc == '/acilis' ? null : '/acilis?to=${Uri.encodeComponent(uri.toString())}';
  if (loc == '/acilis') {
    final to = uri.queryParameters['to'];
    return to == null || to.startsWith('/acilis') ? '/' : to;
  }
  final guest = _guest.any(loc.startsWith);
  if (loc.startsWith('/davet/')) return null;
  if (!s.signedIn) return guest ? null : '/giris';
  if (guest) return '/';
  if (!s.profileDone) return loc == '/profil-tamamla' ? null : '/profil-tamamla';
  if (loc == '/profil-tamamla') return '/';
  if (s.sites.isEmpty) return loc == '/katil' || loc == '/hesap' ? null : '/katil';
  if (loc == '/' || loc == '/katil' || loc == '/hesap' || loc == '/bildirimler' || loc == '/duyurular' || loc == '/talepler' || loc.startsWith('/odeme')) return null;
  const board = ['/havaleler', '/tahsilat'];
  if (board.any(loc.startsWith) && !s.isBoard) return '/';
  if (loc.startsWith('/mesaj') && !s.isManager) return '/';
  if (loc.startsWith('/raporlar') && !s.isOversight) return '/';
  return null;
}

/// Lets go_router re-run redirects whenever the session changes.
class _SessionListenable extends ChangeNotifier {
  _SessionListenable(Ref ref) { ref.listen(sessionProvider, (_, __) => notifyListeners()); }
}

final routerProvider = Provider<GoRouter>((ref) {
  final listen = _SessionListenable(ref);
  ref.onDispose(listen.dispose);
  return GoRouter(
    initialLocation: '/acilis',
    refreshListenable: listen,
    redirect: (_, st) => redirectFor(ref.read(sessionProvider), st.uri),
    routes: [
      GoRoute(path: '/acilis', builder: (_, __) => const SplashScreen()),
      GoRoute(path: '/giris', builder: (_, st) => LoginScreen(invite: st.uri.queryParameters['invite'])),
      GoRoute(path: '/kayit', builder: (_, st) => RegisterScreen(invite: st.uri.queryParameters['invite'])),
      GoRoute(path: '/sifremi-unuttum', builder: (_, __) => const ForgotScreen()),
      GoRoute(path: '/davet/:token', builder: (_, st) => InviteScreen(token: st.pathParameters['token']!)),
      GoRoute(path: '/profil-tamamla', builder: (_, __) => const CompleteProfileScreen()),
      GoRoute(path: '/katil', builder: (_, __) => const JoinScreen()),
      GoRoute(path: '/odeme-sonuc', builder: (_, st) => PaymentResultScreen(intentId: st.uri.queryParameters['odeme'] ?? '')),
      GoRoute(path: '/duyurular', builder: (_, __) => const AnnouncementsScreen()),
      GoRoute(path: '/mesaj', builder: (_, __) => const BroadcastScreen()),
      GoRoute(path: '/raporlar', builder: (_, __) => const ReportsScreen()),
      ShellRoute(
        builder: (_, st, child) => AppShell(location: st.uri.path, child: child),
        routes: [
          GoRoute(path: '/', builder: (_, __) => const HomeScreen()),
          GoRoute(path: '/odemeler', builder: (_, __) => const PaymentsScreen()),
          GoRoute(path: '/talepler', builder: (_, __) => const TicketsScreen()),
          GoRoute(path: '/havaleler', builder: (_, __) => const NoticesScreen()),
          GoRoute(path: '/tahsilat', builder: (_, __) => const CollectScreen()),
          GoRoute(path: '/bildirimler', builder: (_, __) => const InboxScreen()),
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
