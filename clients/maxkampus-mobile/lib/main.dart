import 'package:flutter/material.dart';
import 'package:flutter_localizations/flutter_localizations.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'app/router.dart';
import 'app/theme.dart';
import 'core/api.dart';
import 'core/app_check.dart';
import 'core/prefs.dart';
import 'core/push.dart';
import 'core/session.dart';
import 'core/view.dart';
import 'features/messages/unread.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  await AppCheck.init();
  runApp(ProviderScope(overrides: [apiProvider.overrideWithValue(Api())], child: const MaxkampusApp()));
}

class MaxkampusApp extends ConsumerStatefulWidget {
  const MaxkampusApp({super.key});
  @override
  ConsumerState<MaxkampusApp> createState() => _MaxkampusAppState();
}

class _MaxkampusAppState extends ConsumerState<MaxkampusApp> with WidgetsBindingObserver {
  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    // Providers may not change while the first frame is built.
    Future.microtask(() {
      ref.read(themeModeProvider.notifier).load();
      ref.read(pushProvider).start();
      ref.read(sessionProvider.notifier).start();
    });
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    super.dispose();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state != AppLifecycleState.resumed) return;
    ref.read(staffProvider.notifier).refresh();
    ref.read(unreadProvider.notifier).refresh();
    ref.read(pushProvider).register();
  }

  @override
  Widget build(BuildContext context) => MaterialApp.router(
      scaffoldMessengerKey: messengerKey, title: 'maxkampüs', debugShowCheckedModeBanner: false,
      theme: buildTheme(Brightness.light), darkTheme: buildTheme(Brightness.dark), themeMode: ref.watch(themeModeProvider),
      locale: const Locale('tr', 'TR'), supportedLocales: const [Locale('tr', 'TR')], localizationsDelegates: GlobalMaterialLocalizations.delegates,
      routerConfig: ref.watch(routerProvider));
}
