import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:coaching_mobile/app/theme.dart';
import 'package:coaching_mobile/core/api.dart';
import 'package:coaching_mobile/core/session.dart';
import 'package:coaching_mobile/core/update.dart';
import 'package:coaching_mobile/main.dart';
import 'package:coaching_mobile/ui/widgets.dart';
import 'package:cookie_jar/cookie_jar.dart';
import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';

const _baseUrl = 'https://maxkoc.com';

String _makeJwt(Map<String, dynamic> claims) {
  String encode(Map<String, dynamic> value) => base64Url.encode(utf8.encode(jsonEncode(value))).replaceAll('=', '');
  return '${encode({'alg': 'none', 'typ': 'JWT'})}.${encode(claims)}.sig';
}

typedef _AdapterHandler = FutureOr<ResponseBody> Function(RequestOptions options);

class _FakeAdapter implements HttpClientAdapter {
  final Map<String, _AdapterHandler> _handlers = {};

  void respondJson(String path, Object? body, {int status = 200, List<String>? setCookies}) {
    _handlers[path] = (_) => ResponseBody.fromString(
          jsonEncode(body),
          status,
          headers: {
            Headers.contentTypeHeader: [Headers.jsonContentType],
            if (setCookies != null) HttpHeaders.setCookieHeader: setCookies,
          },
        );
  }

  @override
  Future<ResponseBody> fetch(RequestOptions options, Stream<Uint8List>? requestStream, Future<void>? cancelFuture) async {
    final handler = _handlers[options.path];
    if (handler != null) return await handler(options);
    return ResponseBody.fromString(
      jsonEncode({'message': 'Unexpected path: ${options.path}'}),
      404,
      headers: {Headers.contentTypeHeader: [Headers.jsonContentType]},
    );
  }

  @override
  void close({bool force = false}) {}
}

({Api api, _FakeAdapter adapter, CookieJar cookies}) _createApi() {
  final adapter = _FakeAdapter();
  final dio = Dio(BaseOptions(baseUrl: _baseUrl))..httpClientAdapter = adapter;
  final cookies = CookieJar();
  final api = Api(dio: dio, cookies: cookies, appToken: () async => 'app-check-token');
  return (api: api, adapter: adapter, cookies: cookies);
}

void _setViewport(WidgetTester tester, {Size size = const Size(412, 915), double textScale = 1.0}) {
  tester.view.physicalSize = size;
  tester.view.devicePixelRatio = 1.0;
  tester.platformDispatcher.textScaleFactorTestValue = textScale;
  addTearDown(() {
    tester.view.resetPhysicalSize();
    tester.view.resetDevicePixelRatio();
    tester.platformDispatcher.clearTextScaleFactorTestValue();
  });
}

Future<void> _pumpApp(WidgetTester tester, Api api, {bool updateRequired = false, ThemeMode? storedTheme}) async {
  FlutterSecureStorage.setMockInitialValues({
    if (storedTheme != null) 'theme': storedTheme.name,
  });
  await tester.pumpWidget(ProviderScope(
    overrides: [
      apiProvider.overrideWithValue(api),
      updateRequiredProvider.overrideWith((ref) async => updateRequired),
    ],
    child: const MaxkocApp(),
  ));
  await tester.pumpAndSettle();
}

Future<void> _submitSignIn(WidgetTester tester, {String email = 'ali@example.com', String password = 'secret'}) async {
  await tester.enterText(find.widgetWithText(TextField, 'E-posta'), email);
  await tester.enterText(find.widgetWithText(TextField, 'Şifre'), password);
  final button = find.widgetWithText(FilledButton, 'Giriş yap');
  await tester.ensureVisible(button);
  await tester.tap(button);
  await tester.pumpAndSettle();
}

void main() {
  testWidgets('opens sign-in without session; shows wrong password, Google hint, and resend button', (tester) async {
    _setViewport(tester);
    final env = _createApi();
    await _pumpApp(tester, env.api);

    expect(find.text('maxkoç’a giriş yap'), findsOneWidget);

    env.adapter.respondJson(
      Api.loginPath,
      {'code': 'Auth.InvalidCredentials', 'description': 'E-posta veya şifre hatalı.'},
      status: 400,
    );
    await _submitSignIn(tester);
    expect(find.text('E-posta veya şifre hatalı.'), findsOneWidget);
    expect(find.text('Google ile kaydolduysan önce “Şifremi unuttum” ile bir şifre belirle.'), findsOneWidget);

    env.adapter.respondJson(
      Api.loginPath,
      {'code': 'Auth.EmailNotConfirmed', 'description': 'E-posta doğrulanmamış.'},
      status: 400,
    );
    await _submitSignIn(tester);
    expect(find.text('Doğrulama bağlantısını yeniden gönder'), findsOneWidget);
  });

  testWidgets('student sign-in shows student tabs', (tester) async {
    _setViewport(tester);
    final env = _createApi();
    env.adapter.respondJson(Api.loginPath, {
      'accessToken': _makeJwt({'sub': 's-1', 'given_name': 'Ali', 'family_name': 'Yılmaz', 'email': 'ali@example.com', 'role': 'Student'}),
    });
    await _pumpApp(tester, env.api);
    await _submitSignIn(tester);

    for (final label in const ['Bugün', 'Plan', 'Ödevler', 'Mesajlar', 'Ben']) {
      expect(find.descendant(of: find.byType(NavigationBar), matching: find.text(label)), findsOneWidget);
    }
  });

  testWidgets('parent sign-in shows parent tabs', (tester) async {
    _setViewport(tester);
    final env = _createApi();
    env.adapter.respondJson(Api.loginPath, {
      'accessToken': _makeJwt({'sub': 'p-1', 'given_name': 'Ayşe', 'family_name': 'Yılmaz', 'email': 'ayse@example.com', 'role': 'Parent'}),
    });
    await _pumpApp(tester, env.api);
    await _submitSignIn(tester);

    for (final label in const ['Çocuklarım', 'Mesajlar', 'Duyurular', 'Ben']) {
      expect(find.descendant(of: find.byType(NavigationBar), matching: find.text(label)), findsOneWidget);
    }
  });

  testWidgets('MFA answer shows Doğrulama kodu screen', (tester) async {
    _setViewport(tester);
    final env = _createApi();
    env.adapter.respondJson(Api.loginPath, {'requiresMfa': true, 'mfaChallengeToken': 'ch-1'});
    await _pumpApp(tester, env.api);
    await _submitSignIn(tester);

    expect(find.text('Doğrulama kodu'), findsOneWidget);
  });

  testWidgets('forgot password flow ends with E-postanı kontrol et', (tester) async {
    _setViewport(tester);
    final env = _createApi();
    env.adapter.respondJson(Api.forgotPath, {'ok': true});
    await _pumpApp(tester, env.api);

    await tester.tap(find.text('Şifremi unuttum'));
    await tester.pumpAndSettle();

    await tester.enterText(find.widgetWithText(TextField, 'E-posta'), 'ali@example.com');
    await tester.tap(find.text('Bağlantı gönder'));
    await tester.pumpAndSettle();

    expect(find.text('E-postanı kontrol et'), findsOneWidget);
  });

  testWidgets('updateRequired true shows Uygulamayı güncelle', (tester) async {
    _setViewport(tester);
    final env = _createApi();
    await _pumpApp(tester, env.api, updateRequired: true);

    expect(find.text('Uygulamayı güncelle'), findsOneWidget);
  });

  testWidgets('sign out from Ben returns to sign-in', (tester) async {
    _setViewport(tester);
    final env = _createApi();
    env.adapter.respondJson(Api.loginPath, {
      'accessToken': _makeJwt({'sub': 's-1', 'given_name': 'Ali', 'family_name': 'Kaya', 'email': 'ali@example.com', 'role': 'Student'}),
    });
    env.adapter.respondJson('/api/auth/revoke-token', {'ok': true});
    await _pumpApp(tester, env.api);
    await _submitSignIn(tester);

    await tester.tap(find.descendant(of: find.byType(NavigationBar), matching: find.text('Ben')));
    await tester.pumpAndSettle();

    final signOutButton = find.text('Çıkış yap');
    await tester.scrollUntilVisible(signOutButton, 200, scrollable: find.byType(Scrollable).last);
    await tester.ensureVisible(signOutButton);
    await tester.tap(signOutButton);
    await tester.pumpAndSettle();

    await tester.tap(find.descendant(of: find.byType(AlertDialog), matching: find.text('Çıkış yap')));
    await tester.pumpAndSettle();

    expect(find.text('maxkoç’a giriş yap'), findsOneWidget);
  });

  for (final mode in const [ThemeMode.light, ThemeMode.dark]) {
    testWidgets('no overflow at 360x640 with text scale 2.0 (${mode.name})', (tester) async {
      _setViewport(tester, size: const Size(360, 640), textScale: 2.0);
      final env = _createApi();
      env.adapter.respondJson(Api.loginPath, {
        'accessToken': _makeJwt({'sub': 's-1', 'given_name': 'Ali', 'family_name': 'Kaya', 'email': 'ali@example.com', 'role': 'Student'}),
      });
      await _pumpApp(tester, env.api, storedTheme: mode);
      expect(tester.takeException(), isNull);

      await _submitSignIn(tester);
      expect(tester.takeException(), isNull);

      for (final label in const ['Bugün', 'Plan', 'Ödevler', 'Mesajlar', 'Ben']) {
        await tester.tap(find.descendant(of: find.byType(NavigationBar), matching: find.text(label)));
        await tester.pumpAndSettle();
        expect(tester.takeException(), isNull, reason: 'overflow on $label (${mode.name})');
      }
    });

    testWidgets('meets contrast and tap target guidelines on sign-in and Ben (${mode.name})', (tester) async {
      _setViewport(tester);
      final semantics = tester.ensureSemantics();

      final env = _createApi();
      env.adapter.respondJson(Api.loginPath, {
        'accessToken': _makeJwt({'sub': 's-1', 'given_name': 'Ali', 'family_name': 'Kaya', 'email': 'ali@example.com', 'role': 'Student'}),
      });
      await _pumpApp(tester, env.api, storedTheme: mode);

      await expectLater(tester, meetsGuideline(textContrastGuideline));
      await expectLater(tester, meetsGuideline(androidTapTargetGuideline));

      await _submitSignIn(tester);
      await tester.tap(find.descendant(of: find.byType(NavigationBar), matching: find.text('Ben')));
      await tester.pumpAndSettle();

      await expectLater(tester, meetsGuideline(textContrastGuideline));
      await expectLater(tester, meetsGuideline(androidTapTargetGuideline));
      semantics.dispose();
    });
  }

  testWidgets('Loader shows error with Tekrar dene, recovers on retry, and shows empty widget', (tester) async {
    var attempts = 0;
    await tester.pumpWidget(MaterialApp(
      theme: buildTheme(Brightness.light),
      home: Scaffold(
        body: Loader<List<String>>(
          load: () async {
            attempts++;
            if (attempts == 1) throw const ApiError('Veriler alınamadı.', status: 500);
            return ['Görev 1'];
          },
          builder: (_, items) => ListView(children: [for (final item in items) Text(item)]),
        ),
      ),
    ));
    await tester.pumpAndSettle();

    expect(find.text('Veriler alınamadı.'), findsOneWidget);
    expect(find.text('Tekrar dene'), findsOneWidget);

    await tester.tap(find.text('Tekrar dene'));
    await tester.pumpAndSettle();

    expect(find.text('Görev 1'), findsOneWidget);

    await tester.pumpWidget(MaterialApp(
      theme: buildTheme(Brightness.light),
      home: Scaffold(
        body: Loader<List<String>>(
          key: const ValueKey('empty-loader'),
          load: () async => [],
          isEmpty: (items) => items.isEmpty,
          empty: const Center(child: Text('Henüz kayıt yok')),
          builder: (_, items) => ListView(),
        ),
      ),
    ));
    await tester.pumpAndSettle();

    expect(find.text('Henüz kayıt yok'), findsOneWidget);
  });
}
