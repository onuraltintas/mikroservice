import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:url_launcher/url_launcher.dart';

import '../core/config.dart';
import '../core/session.dart';
import '../core/update.dart';
import '../features/auth/auth_screens.dart';
import '../features/home/coming_screen.dart';
import '../features/me/me_screen.dart';
import '../ui/widgets.dart';
import 'shell.dart';

const _guestPaths = {'/giris', '/sifremi-unuttum'};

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
      final tabs = tabsFor(session.account?.role);
      return tabs.any((t) => t.path == path) ? null : tabs.first.path;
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
        ShellRoute(builder: (_, state, child) => AppShell(path: state.uri.path, child: child), routes: [
          for (final tab in allTabs) GoRoute(path: tab.path, pageBuilder: (_, state) => NoTransitionPage(key: state.pageKey,
              child: tab.path == '/ben' ? const MeScreen() : ComingScreen(icon: tab.icon, title: tab.label))),
        ]),
      ]);
  ref.onDispose(() { router.dispose(); changes.dispose(); });
  return router;
});
