import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:url_launcher/url_launcher.dart';

import '../core/config.dart';
import '../core/dates.dart';
import '../core/session.dart';
import '../core/update.dart';
import '../core/view.dart';
import '../features/auth/auth_screens.dart';
import '../features/finance/expenses_screen.dart';
import '../features/finance/payments_screen.dart';
import '../features/finance/summary_screen.dart';
import '../features/guardian/announcements_screen.dart';
import '../features/guardian/child_screen.dart';
import '../features/guardian/children_screen.dart';
import '../features/me/me_screen.dart';
import '../features/messages/messages_screen.dart';
import '../features/messages/thread_screen.dart';
import '../features/notices/notices_screen.dart';
import '../features/preferences/preferences_screen.dart';
import '../features/staff/homework_list_screen.dart';
import '../features/staff/homework_screen.dart';
import '../features/staff/lesson_screen.dart';
import '../features/staff/pay_screen.dart';
import '../features/staff/today_screen.dart';
import '../features/staff/workspace_screens.dart';
import '../ui/widgets.dart';
import 'shell.dart';

const _guestPaths = {'/giris', '/sifremi-unuttum'};
const _guardianSubPaths = ['/cocuklar/', '/mesajlar/'];
const _staffSubPaths = ['/ders/', '/odev/', '/mesajlar/'];

Widget _tabScreen(NavTab tab) => switch (tab.path) {
      '/cocuklar' => const ChildrenScreen(),
      '/mesajlar' => const MessagesScreen(),
      '/duyurular' => const AnnouncementsScreen(),
      '/ben' => const MeScreen(),
      '/bugun' => const TodayScreen(),
      '/odevler' => const HomeworkListScreen(),
      '/ozet' => const SummaryScreen(),
      '/odemeler' => const PaymentsScreen(),
      '/giderler' => const ExpensesScreen(),
      _ => throw ArgumentError(tab.path),
    };

/// Where a user should be when opening [path]; null means stay.
String? redirectFor(SessionState session, ViewState view, String path, {bool updateRequired = false}) {
  String? to(String target) => path == target ? null : target;
  if (updateRequired) return to('/guncelle');
  switch (session.status) {
    case SessionStatus.starting:
      return to('/acilis');
    case SessionStatus.unreachable:
      return to('/baglanti-yok');
    case SessionStatus.signedOut:
      return _guestPaths.contains(path) ? null : '/giris';
    case SessionStatus.signedIn:
      if (view.status == ViewStatus.loading) return to('/acilis');
      if (view.status != ViewStatus.ready) return to('/kurum-yok');
      final tabs = tabsOf(view.view);
      if (tabs.any((t) => t.path == path) || path == '/bildirim-tercihleri' || path == '/bildirimler') return null;
      if (view.isGuardian && _guardianSubPaths.any(path.startsWith)) return null;
      if (path == '/hakedis' && view.workspace?.seesPay == true) return null;
      if (!view.isGuardian && _staffSubPaths.any(path.startsWith)) return null;
      return tabs.first.path;
  }
}

class _Changes extends ChangeNotifier {
  _Changes(Ref ref) {
    ref.listen(sessionProvider, (_, _) => notifyListeners());
    ref.listen(viewProvider, (_, _) => notifyListeners());
    ref.listen(updateRequiredProvider, (_, _) => notifyListeners());
  }
}

final routerProvider = Provider<GoRouter>((ref) {
  final changes = _Changes(ref);
  final router = GoRouter(
      initialLocation: '/acilis', refreshListenable: changes,
      redirect: (_, state) => redirectFor(ref.read(sessionProvider), ref.read(viewProvider), state.uri.path, updateRequired: ref.read(updateRequiredProvider).valueOrNull ?? false),
      routes: [
        GoRoute(path: '/acilis', builder: (_, _) => const Scaffold(body: Center(child: BrandMark(size: 88)))),
        GoRoute(path: '/baglanti-yok', builder: (_, _) => Scaffold(body: SafeArea(child: StateMessage(
            icon: Icons.wifi_off_rounded, title: 'maxkampüs’e ulaşılamadı', text: 'İnternet bağlantınızı kontrol edin. Oturumunuz açık kalıyor, yeniden giriş yapmanız gerekmez.',
            action: 'Tekrar deneyin', onAction: () => ref.read(sessionProvider.notifier).start())))),
        GoRoute(path: '/guncelle', builder: (_, _) => Scaffold(body: SafeArea(child: StateMessage(
            icon: Icons.system_update_rounded, title: 'Uygulamayı güncelleyin', text: 'Bu sürüm artık kullanılmıyor. Devam etmek için yeni sürümü mağazadan yükleyin.',
            action: 'Mağazayı aç', onAction: () => launchUrl(Uri.parse(AppConfig.storeUrl), mode: LaunchMode.externalApplication))))),
        GoRoute(path: '/kurum-yok', builder: (_, _) => const NoWorkspaceScreen()),
        GoRoute(path: '/giris', builder: (_, _) => const SignInScreen()),
        GoRoute(path: '/sifremi-unuttum', builder: (_, _) => const ForgotPasswordScreen()),
        GoRoute(path: '/cocuklar/:id', builder: (_, state) => ChildScreen(id: state.pathParameters['id']!)),
        GoRoute(path: '/mesajlar/:id', builder: (_, state) => ThreadScreen(id: state.pathParameters['id']!)),
        GoRoute(path: '/ders/:id', builder: (_, state) => LessonScreen(id: state.pathParameters['id']!,
            day: DateTime.tryParse('${state.uri.queryParameters['gun']}T00:00:00Z') ?? today())),
        GoRoute(path: '/odev/:id', builder: (_, state) => HomeworkScreen(id: state.pathParameters['id']!)),
        GoRoute(path: '/hakedis', builder: (_, _) => const PayScreen()),
        GoRoute(path: '/bildirimler', builder: (_, _) => const NoticesScreen()),
        GoRoute(path: '/bildirim-tercihleri', builder: (_, _) => const PreferencesScreen()),
        ShellRoute(builder: (_, state, child) => AppShell(path: state.uri.path, child: child), routes: [
          for (final tab in allTabs)
            GoRoute(
              path: tab.path,
              pageBuilder: (_, state) => NoTransitionPage(key: state.pageKey, child: _tabScreen(tab)),
            ),
        ]),
      ]);
  ref.onDispose(() { router.dispose(); changes.dispose(); });
  return router;
});
