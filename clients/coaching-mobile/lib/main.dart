import 'package:flutter/material.dart';
import 'package:flutter_localizations/flutter_localizations.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'app/router.dart';
import 'app/theme.dart';
import 'core/api.dart';
import 'core/app_check.dart';
import 'core/prefs.dart';
import 'core/session.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  await AppCheck.init();
  runApp(ProviderScope(overrides: [apiProvider.overrideWithValue(Api())], child: const MaxkocApp()));
}

class MaxkocApp extends ConsumerStatefulWidget {
  const MaxkocApp({super.key});
  @override
  ConsumerState<MaxkocApp> createState() => _MaxkocAppState();
}

class _MaxkocAppState extends ConsumerState<MaxkocApp> {
  @override
  void initState() {
    super.initState();
    // Providers may not change while the first frame is built.
    Future.microtask(() {
      ref.read(themeModeProvider.notifier).load();
      ref.read(sessionProvider.notifier).start();
    });
  }

  @override
  Widget build(BuildContext context) => MaterialApp.router(
      title: 'maxkoç', debugShowCheckedModeBanner: false,
      theme: buildTheme(Brightness.light), darkTheme: buildTheme(Brightness.dark), themeMode: ref.watch(themeModeProvider),
      locale: const Locale('tr', 'TR'), supportedLocales: const [Locale('tr', 'TR')], localizationsDelegates: GlobalMaterialLocalizations.delegates,
      routerConfig: ref.watch(routerProvider));
}
