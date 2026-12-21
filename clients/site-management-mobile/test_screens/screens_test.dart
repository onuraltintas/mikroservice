// Screens rendered with sample data, light and dark, as PNG files for a visual check (15.12.2026, mobil Faz 6).
// Not part of `flutter test`: run `flutter test test_screens --update-goldens` on Windows; the PNGs land in
// test_screens/goldens/ (git-ignored). Fonts come from Windows (Segoe UI) and the Flutter SDK (Material icons).
// ignore_for_file: invalid_use_of_visible_for_testing_member, invalid_use_of_protected_member
import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_localizations/flutter_localizations.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:site_management_mobile/app/router.dart';
import 'package:site_management_mobile/app/theme.dart';
import 'package:site_management_mobile/core/api.dart';
import 'package:site_management_mobile/core/session.dart';

import 'fixtures.dart';

class _Fake implements HttpClientAdapter {
  @override
  Future<ResponseBody> fetch(RequestOptions o, Stream<Uint8List>? body, Future<void>? cancel) async {
    final data = answer(o.path, o.queryParameters);
    if (data == null) return ResponseBody.fromString('{"message":"yok"}', 404, headers: {Headers.contentTypeHeader: ['application/json']});
    return ResponseBody.fromString(jsonEncode(data), 200, headers: {Headers.contentTypeHeader: ['application/json']});
  }

  @override
  void close({bool force = false}) {}
}

Future<void> _font(String family, List<String> files) async {
  final loader = FontLoader(family);
  for (final f in files) {
    if (File(f).existsSync()) loader.addFont(Future.value(ByteData.sublistView(File(f).readAsBytesSync())));
  }
  await loader.load();
}

Future<void> _shot(WidgetTester t, String name, List<int> roles, String path, Brightness b, {double textScale = 1, String? tapTooltip}) async {
  t.view.physicalSize = const Size(1170, 2532);
  t.view.devicePixelRatio = 3;
  final dio = Dio(BaseOptions(baseUrl: 'https://test'))..httpClientAdapter = _Fake();
  final api = Api.forTesting(dio)..token = 't'..propertyId = 's1';
  final container = ProviderContainer(overrides: [apiProvider.overrideWithValue(api)]);
  container.read(sessionProvider.notifier).state = SessionState(ready: true, token: 't',
      profile: const {'fullName': 'Ayşe Yılmaz', 'isProfileCompleted': true}, sites: [SiteRef('s1', 'Çınar Sitesi', roles, 48)], siteId: 's1');
  final router = container.read(routerProvider);
  await t.pumpWidget(UncontrolledProviderScope(container: container, child: MaterialApp.router(
    debugShowCheckedModeBanner: false, theme: buildTheme(b, googleFonts: false), themeMode: ThemeMode.light,
    locale: const Locale('tr', 'TR'), supportedLocales: const [Locale('tr', 'TR')], localizationsDelegates: GlobalMaterialLocalizations.delegates,
    routerConfig: router,
    builder: (context, child) => MediaQuery(data: MediaQuery.of(context).copyWith(textScaler: TextScaler.linear(textScale)), child: child!))));
  router.go(path);
  for (var i = 0; i < 30; i++) { await t.pump(const Duration(milliseconds: 100)); }
  if (tapTooltip != null) {
    await t.tap(find.byTooltip(tapTooltip));
    for (var i = 0; i < 15; i++) { await t.pump(const Duration(milliseconds: 100)); }
  }
  await t.runAsync(() => Future.delayed(const Duration(milliseconds: 50)));
  for (var i = 0; i < 10; i++) { await t.pump(const Duration(milliseconds: 100)); }
  await expectLater(find.byType(MaterialApp), matchesGoldenFile('goldens/$name-${b == Brightness.dark ? 'koyu' : 'acik'}.png'));
  await t.pumpWidget(const SizedBox());
  container.dispose();
  t.view.reset();
}

void main() {
  setUpAll(() async {
    await initializeDateFormatting('tr_TR');
    TestWidgetsFlutterBinding.ensureInitialized();
    const w = r'C:\Windows\Fonts\';
    await _font('Inter', ['${w}segoeui.ttf', '${w}segoeuib.ttf', '${w}seguisb.ttf']);
    await _font('Jakarta', ['${w}segoeuib.ttf', '${w}seguisb.ttf']);
    await _font('MaterialIcons', [r'C:\src\flutter\bin\cache\artifacts\material_fonts\MaterialIcons-Regular.otf']);
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger.setMockMethodCallHandler(const MethodChannel('plugins.flutter.io/path_provider'), (_) async => null);
  });

  const screens = <(String, List<int>, String)>[
    ('01-sakin-ana', [Role.tenant], '/'),
    ('02-odemelerim', [Role.tenant], '/odemeler'),
    ('03-talep', [Role.tenant], '/talepler/t1'),
    ('04-yonetici-ana', [Role.manager], '/'),
    ('05-borclular', [Role.manager], '/borclular'),
    ('06-daire', [Role.manager], '/daire/u1'),
    ('07-borclandirma', [Role.manager], '/borclandirma'),
    ('08-giderler', [Role.manager], '/giderler'),
    ('09-rapor-gelir-gider', [Role.auditor], '/raporlar/gelir-gider'),
    ('10-daha-fazla', [Role.manager], '/daha-fazla'),
    ('11-talepler', [Role.manager], '/talepler'),
    ('12-uyeler', [Role.manager], '/uyeler'),
    ('13-borclular-hatirlat', [Role.manager], '/borclular?hatirlat=1'),
    ('30-tahsilat', [Role.manager], '/tahsilat'),
    ('31-tahsilat-sheet', [Role.manager], '/tahsilat?daire=u1'),
    ('32-havaleler', [Role.manager], '/havaleler'),
    ('33-mesaj', [Role.manager], '/mesaj'),
    ('34-hesap', [Role.manager], '/hesap'),
    ('35-raporlar', [Role.manager], '/raporlar'),
    ('36-mevzuat', [Role.tenant], '/mevzuat'),
    ('37-mevzuat-arama', [Role.tenant], '/mevzuat?madde=vekalet'),
    ('38-mevzuat-madde', [Role.manager], '/mevzuat?madde=31'),
  ];
  // Large text (phone setting 140 %): nothing may overflow or be cut.
  for (final (name, roles, path) in const <(String, List<int>, String)>[('20-buyuk-yazi-sakin', [Role.tenant], '/'), ('21-buyuk-yazi-borclular', [Role.manager], '/borclular'),
      ('22-buyuk-yazi-daire', [Role.manager], '/daire/u1'), ('23-buyuk-yazi-yonetici-ana', [Role.manager], '/')]) {
    testWidgets('$name', (t) => _shot(t, name, roles, path, Brightness.light, textScale: 1.4));
  }
  for (final scale in [1.0, 1.4]) {
    testWidgets('14-borc-dosyalari $scale', (t) => _shot(t, scale == 1 ? '14-borc-dosyalari' : '24-buyuk-yazi-borc-dosyalari', [Role.manager], '/borclular', Brightness.light,
        textScale: scale, tapTooltip: 'Borç dosyaları (Excel)'));
  }
  for (final (name, roles, path) in screens) {
    for (final b in Brightness.values) {
      testWidgets('$name ${b.name}', (t) => _shot(t, name, roles, path, b));
    }
  }
}
