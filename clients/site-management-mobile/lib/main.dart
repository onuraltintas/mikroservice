import 'dart:async';

import 'package:app_links/app_links.dart';
import 'package:flutter/material.dart';
import 'package:flutter_localizations/flutter_localizations.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:intl/date_symbol_data_local.dart';

import 'app/links.dart';
import 'app/router.dart';
import 'app/theme.dart';
import 'core/api.dart';
import 'core/prefs.dart';
import 'core/push.dart';
import 'core/session.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  await initializeDateFormatting('tr_TR');
  await Push.init();
  final api = await Api.create();
  runApp(ProviderScope(overrides: [apiProvider.overrideWithValue(api)], child: const SiteTakipApp()));
}

class SiteTakipApp extends ConsumerStatefulWidget {
  const SiteTakipApp({super.key});
  @override
  ConsumerState<SiteTakipApp> createState() => _SiteTakipAppState();
}

class _SiteTakipAppState extends ConsumerState<SiteTakipApp> {
  StreamSubscription<Uri>? _links;
  bool _pushRegistered = false;

  @override
  void initState() {
    super.initState();
    ref.read(prefsProvider.notifier).load();
    ref.read(sessionProvider.notifier).bootstrap();
    _links = AppLinks().uriLinkStream.listen(_open, onError: (_) {});
  }

  @override
  void dispose() {
    _links?.cancel();
    super.dispose();
  }

  Future<void> _open(Uri uri) async {
    final to = mobileRoute(uri.toString());
    if (to == null) return;
    // 15.12.2026: a due reminder names its site; with several sites the app switches to it first.
    final site = uri.queryParameters['site'];
    final session = ref.read(sessionProvider);
    if (site != null && site != session.siteId && session.sites.any((s) => s.id == site)) {
      await ref.read(sessionProvider.notifier).select(site);
    }
    ref.read(routerProvider).go(to);
  }

  @override
  Widget build(BuildContext context) {
    ref.listen(sessionProvider, (prev, next) {
      if (next.signedIn && next.sites.isNotEmpty && !_pushRegistered) {
        _pushRegistered = true;
        Push.register(ref.read(apiProvider), (link) => _open(Uri.parse(link)));
      }
      if (!next.signedIn) _pushRegistered = false;
    });
    return MaterialApp.router(
      title: 'OnAl Site Takip',
      debugShowCheckedModeBanner: false,
      theme: buildTheme(Brightness.light),
      darkTheme: buildTheme(Brightness.dark),
      themeMode: ref.watch(prefsProvider).theme,
      locale: const Locale('tr', 'TR'),
      supportedLocales: const [Locale('tr', 'TR')],
      localizationsDelegates: GlobalMaterialLocalizations.delegates,
      routerConfig: ref.watch(routerProvider),
    );
  }
}
