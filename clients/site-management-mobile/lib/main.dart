import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'core/auth/session_provider.dart';
import 'core/theme/sm_theme.dart';
import 'features/auth/forgot_password_screen.dart';
import 'features/auth/invite_accept_screen.dart';
import 'features/auth/login_screen.dart';
import 'features/auth/register_screen.dart';
import 'features/onboarding/join_property_screen.dart';
import 'features/onboarding/profile_onboarding_screen.dart';
import 'features/shell/main_shell_screen.dart';

void main() {
  runApp(const ProviderScope(child: SiteManagementMobileApp()));
}

GoRouter createSmRouter({String initialLocation = '/login'}) => GoRouter(
      initialLocation: initialLocation,
      routes: [
        GoRoute(path: '/login', builder: (_, __) => const LoginScreen()),
        GoRoute(
          path: '/register',
          builder: (_, state) => RegisterScreen(inviteToken: state.uri.queryParameters['invite']),
        ),
        GoRoute(path: '/forgot-password', builder: (_, __) => const ForgotPasswordScreen()),
        GoRoute(
          path: '/invite/:token',
          builder: (_, state) => InviteAcceptScreen(token: state.pathParameters['token'] ?? ''),
        ),
        GoRoute(path: '/onboarding', builder: (_, __) => const ProfileOnboardingScreen()),
        GoRoute(path: '/onboarding/join', builder: (_, __) => const JoinPropertyScreen()),
        GoRoute(path: '/app', builder: (_, __) => const MainShellScreen()),
      ],
    );

class SiteManagementMobileApp extends ConsumerStatefulWidget {
  const SiteManagementMobileApp({super.key, this.initialLocation = '/login'});
  final String initialLocation;

  @override
  ConsumerState<SiteManagementMobileApp> createState() => _SiteManagementMobileAppState();
}

class _SiteManagementMobileAppState extends ConsumerState<SiteManagementMobileApp> {
  late final GoRouter _router = createSmRouter(initialLocation: widget.initialLocation);

  @override
  void dispose() {
    _router.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final themeMode = ref.watch(themeModeProvider);
    return MaterialApp.router(
      title: 'Site Yönetimi',
      debugShowCheckedModeBanner: false,
      theme: SmTheme.light(),
      darkTheme: SmTheme.dark(),
      themeMode: themeMode,
      routerConfig: _router,
    );
  }
}
