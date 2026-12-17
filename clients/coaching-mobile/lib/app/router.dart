import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:url_launcher/url_launcher.dart';

import '../core/config.dart';
import '../core/session.dart';
import '../core/update.dart';
import '../features/assignments/assignment_screen.dart';
import '../features/assignments/assignments_screen.dart';
import '../features/auth/auth_screens.dart';
import '../features/exams/exam_form.dart';
import '../features/exams/exams_screen.dart';
import '../features/goal/goal_screen.dart';
import '../features/me/me_screen.dart';
import '../features/messages/messages_screen.dart';
import '../features/messages/thread_screen.dart';
import '../features/notices/notices_screen.dart';
import '../features/parent/announcements_screen.dart';
import '../features/parent/child_screen.dart';
import '../features/parent/children_screen.dart';
import '../features/parent/fees_screen.dart';
import '../features/plan/plan_screen.dart';
import '../features/plan/task_sheet.dart';
import '../features/preferences/preferences_screen.dart';
import '../features/sessions/sessions_screen.dart';
import '../features/today/today_screen.dart';
import '../ui/widgets.dart';
import 'shell.dart';

const _guestPaths = {'/giris', '/sifremi-unuttum'};
const _studentSubPaths = ['/odevler/', '/denemeler', '/hedef', '/seanslar'];
const _parentSubPaths = ['/cocuklarim/', '/ucretler'];

bool _isStudentOnlyRoute(String path) => path == '/plan/gorev' || _studentSubPaths.any(path.startsWith);

Widget _tabScreen(NavTab tab) => switch (tab.path) {
      '/bugun' => const TodayScreen(),
      '/plan' => const PlanScreen(),
      '/odevler' => const AssignmentsScreen(),
      '/cocuklarim' => const ChildrenScreen(),
      '/duyurular' => const AnnouncementsScreen(),
      '/ben' => const MeScreen(),
      '/mesajlar' => const MessagesScreen(),
      _ => throw ArgumentError(tab.path),
    };

/// Where a user should be when opening [path]; null means stay.
String? redirectFor(SessionState session, String path, {bool updateRequired = false}) {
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
      final role = session.account?.role;
      final tabs = tabsFor(role);
      if (tabs.any((t) => t.path == path)) return null;
      if (path == '/bildirim-tercihleri' || path == '/bildirimler' || path.startsWith('/mesajlar/')) return null;
      if (role == UserRole.student && _isStudentOnlyRoute(path)) return null;
      if (role == UserRole.parent && _parentSubPaths.any(path.startsWith)) return null;
      return tabs.first.path;
  }
}

class _Changes extends ChangeNotifier {
  _Changes(Ref ref) {
    ref.listen(sessionProvider, (_, _) => notifyListeners());
    ref.listen(updateRequiredProvider, (_, _) => notifyListeners());
  }
}

final routerProvider = Provider<GoRouter>((ref) {
  final changes = _Changes(ref);
  final router = GoRouter(
      initialLocation: '/acilis', refreshListenable: changes,
      redirect: (_, state) => redirectFor(ref.read(sessionProvider), state.uri.path, updateRequired: ref.read(updateRequiredProvider).valueOrNull ?? false),
      routes: [
        GoRoute(path: '/acilis', builder: (_, _) => const Scaffold(body: Center(child: BrandMark(size: 88)))),
        GoRoute(path: '/baglanti-yok', builder: (_, _) => Scaffold(body: SafeArea(child: StateMessage(
            icon: Icons.wifi_off_rounded, title: 'maxkoç’a ulaşılamadı', text: 'İnternet bağlantını kontrol et. Oturumun açık kalıyor, yeniden giriş yapman gerekmez.',
            action: 'Tekrar dene', onAction: () => ref.read(sessionProvider.notifier).start())))),
        GoRoute(path: '/guncelle', builder: (_, _) => Scaffold(body: SafeArea(child: StateMessage(
            icon: Icons.system_update_rounded, title: 'Uygulamayı güncelle', text: 'Bu sürüm artık kullanılmıyor. Devam etmek için yeni sürümü mağazadan yükle.',
            action: 'Mağazayı aç', onAction: () => launchUrl(Uri.parse(AppConfig.storeUrl), mode: LaunchMode.externalApplication))))),
        GoRoute(path: '/giris', builder: (_, _) => const SignInScreen()),
        GoRoute(path: '/sifremi-unuttum', builder: (_, _) => const ForgotPasswordScreen()),
        GoRoute(
          path: '/plan/gorev',
          builder: (_, state) => TaskDetailScreen(
            planId: state.uri.queryParameters['plan'] ?? '',
            taskId: state.uri.queryParameters['task'] ?? '',
          ),
        ),
        GoRoute(path: '/odevler/:id', builder: (_, state) => AssignmentScreen(id: state.pathParameters['id']!)),
        GoRoute(path: '/denemeler', builder: (_, _) => const ExamsScreen()),
        GoRoute(path: '/denemeler/yeni', builder: (_, _) => const ExamFormScreen()),
        GoRoute(path: '/denemeler/:id', builder: (_, state) => ExamFormScreen(id: state.pathParameters['id'])),
        GoRoute(path: '/hedef', builder: (_, _) => const GoalScreen()),
        GoRoute(path: '/seanslar', builder: (_, _) => const SessionsScreen()),
        GoRoute(path: '/cocuklarim/:id', builder: (_, state) => ChildScreen(id: state.pathParameters['id']!)),
        GoRoute(path: '/ucretler', builder: (_, _) => const FeesScreen()),
        GoRoute(path: '/mesajlar/:id', builder: (_, state) => ThreadScreen(id: state.pathParameters['id']!)),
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
