
import 'package:cookie_jar/cookie_jar.dart';
import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:maxkampus_mobile/core/api.dart';
import 'package:maxkampus_mobile/core/update.dart';
import 'package:maxkampus_mobile/core/view.dart';
import 'package:maxkampus_mobile/features/guardian/guardian_api.dart';
import 'package:maxkampus_mobile/core/session.dart';
import 'package:maxkampus_mobile/features/preferences/preferences_screen.dart';
import 'package:maxkampus_mobile/main.dart';

import 'helpers.dart';

const _role = 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role';
const _teacher = {'id': 'w-1', 'name': 'Işık Kurs', 'type': 'Institution', 'role': 'Teacher', 'isReadOnly': false};
const _owner = {'id': 'w-2', 'name': 'Umut Akademi', 'type': 'Institution', 'role': 'Owner', 'isReadOnly': true};

Future<FakeAdapter> _open(WidgetTester tester, {Object role = 'CourseTeacher', Object? workspaces = const [_teacher], bool offline = false,
    Size size = const Size(412, 915), double textScale = 1}) async {
  tester.view.physicalSize = size;
  tester.view.devicePixelRatio = 1;
  tester.platformDispatcher.textScaleFactorTestValue = textScale;
  addTearDown(() { tester.view.reset(); tester.platformDispatcher.clearTextScaleFactorTestValue(); });
  FlutterSecureStorage.setMockInitialValues({});
  final server = FakeAdapter(), cookies = CookieJar();
  final api = Api(dio: Dio(BaseOptions(baseUrl: baseUrl))..httpClientAdapter = server, cookies: cookies, appToken: () async => null);
  server
    ..respondJson(Api.refreshPath, {'accessToken': makeJwt({'sub': 'u-1', 'given_name': 'Deniz', 'family_name': 'Ak', 'email': 'deniz@example.com', _role: role})})
    ..respondJson(Api.revokePath, {})
    ..respondJson('${GuardianApi.base}/children', <dynamic>[])
    ..respondJson('${GuardianApi.base}/conversations', <dynamic>[])
    ..respondJson(PreferencesScreen.path, {'data': [
      {'category': 'A', 'label': 'Kurum duyuruları', 'audience': ['Guardian'], 'inApp': true, 'email': true, 'pushAvailable': false, 'push': true},
      {'category': 'B', 'label': 'Teslim edilen ödevler', 'audience': ['Staff'], 'inApp': true, 'email': false, 'pushAvailable': true, 'push': true},
    ]});
  offline ? server.failConnection(StaffController.path) : server.respondJson(StaffController.path, workspaces);
  await cookies.saveFromResponse(Uri.parse('$baseUrl${Api.refreshPath}'), [Cookie(Api.refreshCookie, 'r-1')..path = Api.authBase]);
  await tester.pumpWidget(ProviderScope(overrides: [
    apiProvider.overrideWithValue(api), updateRequiredProvider.overrideWith((ref) async => false),
  ], child: const MaxkampusApp()));
  await tester.pumpAndSettle();
  return server;
}

Finder _tab(String label) => find.descendant(of: find.byType(NavigationBar), matching: find.text(label));

void main() {
  testWidgets('a teacher sees the teacher tabs and asks nothing of the guardian pages', (tester) async {
    final server = await _open(tester);
    for (final label in const ['Bugün', 'Ödevler', 'Mesajlar', 'Ben']) { expect(_tab(label), findsOneWidget); }
    expect(_tab('Giderler'), findsNothing);
    expect(find.text('Işık Kurs'), findsOneWidget);
    expect(find.byIcon(Icons.swap_horiz_rounded), findsNothing);
    await tester.tap(_tab('Mesajlar'));
    await tester.pumpAndSettle();
    expect(find.textContaining('henüz eklenmedi'), findsOneWidget);
    expect(server.requests.where((r) => r.path.startsWith(GuardianApi.base)), isEmpty);
    await tester.tap(_tab('Ben'));
    await tester.pumpAndSettle();
    expect(find.text('Öğretmen · Işık Kurs'), findsOneWidget);
    await tester.tap(find.text('Bildirim tercihleri'));
    await tester.pumpAndSettle();
    expect(find.text('Teslim edilen ödevler'), findsOneWidget);
    expect(find.text('Kurum duyuruları'), findsNothing);
  });

  testWidgets('another institution brings its own tabs and the read-only note, and is remembered', (tester) async {
    await _open(tester, role: ['CourseTeacher', 'CourseInstitutionOwner'], workspaces: [_teacher, _owner]);
    expect(find.textContaining('salt okunur'), findsNothing);
    await tester.tap(find.byIcon(Icons.swap_horiz_rounded));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Umut Akademi'));
    await tester.pumpAndSettle();
    for (final label in const ['Özet', 'Ödemeler', 'Giderler', 'Mesajlar', 'Ben']) { expect(_tab(label), findsOneWidget); }
    expect(find.textContaining('Kurum salt okunur'), findsOneWidget);
    expect(await const FlutterSecureStorage().read(key: 'view'), contains('w-2'));
  });

  testWidgets('a guardian who teaches starts on the guardian pages and can switch both ways', (tester) async {
    await _open(tester, role: ['CourseGuardian', 'CourseTeacher']);
    expect(_tab('Öğrenciler'), findsOneWidget);
    await tester.tap(find.byIcon(Icons.swap_horiz_rounded));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Işık Kurs'));
    await tester.pumpAndSettle();
    expect(_tab('Bugün'), findsOneWidget);
    await tester.tap(find.byIcon(Icons.swap_horiz_rounded));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Veli sayfaları'));
    await tester.pumpAndSettle();
    expect(_tab('Öğrenciler'), findsOneWidget);
  });

  testWidgets('a removed teacher loses the pages when the app comes back; a failed check keeps them', (tester) async {
    final server = await _open(tester);
    Future<void> comeBack() async {
      for (final s in const [AppLifecycleState.inactive, AppLifecycleState.hidden, AppLifecycleState.paused, AppLifecycleState.hidden, AppLifecycleState.inactive, AppLifecycleState.resumed]) {
        tester.binding.handleAppLifecycleStateChanged(s);
      }
      await tester.pumpAndSettle();
    }
    server.failConnection(StaffController.path);
    await comeBack();
    expect(_tab('Bugün'), findsOneWidget);
    server.respondJson(StaffController.path, <dynamic>[]);
    await comeBack();
    expect(find.text('Bağlı olduğunuz kurum yok'), findsOneWidget);
    await tester.tap(find.text('Çıkış yap'));
    await tester.pumpAndSettle();
    expect(find.text('maxkampüs girişi'), findsOneWidget);
  });

  testWidgets('institutions that cannot be read can be tried again', (tester) async {
    final server = await _open(tester, offline: true);
    expect(find.text('Kurumunuz yüklenemedi'), findsOneWidget);
    server.respondJson(StaffController.path, [_teacher]);
    await tester.tap(find.text('Tekrar deneyin'));
    await tester.pumpAndSettle();
    expect(_tab('Bugün'), findsOneWidget);
  });

  testWidgets('the owner pages fit a small phone with large text and meet the guidelines', (tester) async {
    await _open(tester, role: ['CourseGuardian', 'CourseInstitutionOwner'], workspaces: [_owner], size: const Size(360, 640), textScale: 2);
    await tester.tap(find.byIcon(Icons.swap_horiz_rounded));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Umut Akademi'));
    await tester.pumpAndSettle();
    expect(tester.takeException(), isNull);
    final handle = tester.ensureSemantics();
    await expectLater(tester, meetsGuideline(androidTapTargetGuideline));
    await expectLater(tester, meetsGuideline(textContrastGuideline));
    handle.dispose();
  });
}
