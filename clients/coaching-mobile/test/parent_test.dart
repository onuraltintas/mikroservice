import 'dart:async';

import 'package:coaching_mobile/app/router.dart';
import 'package:coaching_mobile/core/api.dart';
import 'package:coaching_mobile/core/cache.dart';
import 'package:coaching_mobile/core/dates.dart';
import 'package:coaching_mobile/core/session.dart';
import 'package:coaching_mobile/core/update.dart';
import 'package:coaching_mobile/features/parent/parent_api.dart';
import 'package:coaching_mobile/features/preferences/preferences_screen.dart';
import 'package:coaching_mobile/main.dart';
import 'package:cookie_jar/cookie_jar.dart';
import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';

import 'session_test.dart' show FakeAdapter, makeJwt;

const _refresh = '/api/auth/refresh-token';
const _elif = '/api/coaching/parents/me/children/c-1', _can = '/api/coaching/parents/me/children/c-2';

class _Cache extends ResponseCache {
  final keys = <String>[];
  @override
  Future<void> write(String userId, String key, dynamic json) async => keys.add(key);
  @override
  Future<({dynamic data, DateTime savedAt})?> read(String userId, String key) async => null;
  @override
  Future<void> clear() async => generation++;
}

Map<String, dynamic> _link(String id, String name, {bool visible = true, String status = 'Verified'}) => {
      'id': 'l-$id', 'studentUserId': id, 'studentName': name, 'relationship': 'Mother', 'status': status, 'requestedAt': '2026-11-01T00:00:00Z',
      'products': [{'product': 'Coaching', 'studentHasAccess': true, 'visibleToParent': visible}, {'product': 'SpeedReading', 'studentHasAccess': true, 'visibleToParent': true}],
    };

final _monday = weekStartOf(today());

Map<String, dynamic> _plan(String? week) => {'data': {'weekStart': week ?? dateOnly(_monday), 'today': dateOnly(today()), 'hasActivePlan': true, 'tasks': [
      week == null
          ? {'date': dateOnly(today()), 'startMinute': 960, 'minutes': 40, 'title': 'Paragraf çöz', 'lesson': 'Türkçe', 'questions': 20, 'completed': true, 'continuation': false}
          : {'date': week, 'minutes': 30, 'title': 'Öteki haftanın işi', 'completed': false, 'continuation': false},
    ]}};

class _Env {
  _Env() {
    api = Api(dio: Dio(BaseOptions(baseUrl: 'https://maxkoc.com'))..httpClientAdapter = server, cookies: cookies, appToken: () async => null);
    server
      ..respondJson(_refresh, {'accessToken': makeJwt({'sub': 'p-1', 'given_name': 'Ayşe', 'family_name': 'Kaya', 'email': 'ayse@example.com', 'role': 'Parent'})})
      ..respondJson(ParentApi.linksPath, [_link('c-1', 'Elif Kaya'), _link('c-2', 'Can Kaya')])
      ..respondJson('$_elif/week', {'data': {'weekStart': dateOnly(_monday), 'planned': 14, 'completed': 9,
        'overdue': [{'title': 'Üslü sayılar', 'date': dateOnly(today().subtract(const Duration(days: 1))), 'kind': 'study'}],
        'nextSession': {'startsAt': '2026-12-20T12:00:00Z', 'title': 'Haftalık görüşme', 'teacherName': 'Deniz Ak'},
        'examCountdown': {'name': 'LGS', 'date': '2027-06-06', 'daysLeft': 171, 'estimated': true},
        'attention': [{'kind': 'plan', 'text': 'Üç gündür çalışma girilmedi.'}]}})
      ..respondJson('$_elif/adherence', {'data': [
        for (var i = 7; i >= 0; i--) {'weekStart': dateOnly(_monday.subtract(Duration(days: 7 * i))), 'planned': 10, 'completed': i, 'minutes': 120},
      ]})
      ..on('$_elif/plan', (o) => FakeAdapter.jsonResponse(_plan(o.queryParameters['weekStart'] as String?)))
      ..respondJson('$_elif/weekly-review', {'data': {'weekStart': dateOnly(_monday), 'reviews': [{'note': 'İyi bir hafta geçirdi.', 'reviewedAt': '2026-12-13T10:00:00Z', 'teacherName': 'Deniz Ak'}],
        'decisions': [{'title': 'Her gün 20 soru', 'dueOn': '2026-12-20', 'status': 'Open', 'isOverdue': false}]}})
      ..respondJson('/api/assignments/student/c-1', {'items': [
        {'id': 'a-1', 'title': 'Kesirler testi', 'subject': 'Matematik', 'dueDate': '2026-12-01T10:00:00Z', 'status': 'Graded', 'assignmentStatus': 'Active', 'score': 85, 'maxScore': 100, 'teacherFeedback': 'Aferin.'},
      ], 'totalPages': 1})
      ..respondJson('$_can/week', {'data': {'weekStart': dateOnly(_monday), 'planned': 4, 'completed': 3, 'overdue': <dynamic>[], 'attention': <dynamic>[]}})
      ..respondJson('$_can/adherence', {'data': <dynamic>[]})
      ..respondJson('$_can/plan', {'data': {'weekStart': dateOnly(_monday), 'today': dateOnly(today()), 'hasActivePlan': false, 'tasks': <dynamic>[]}})
      ..respondJson('$_can/weekly-review', {'data': {'weekStart': dateOnly(_monday), 'reviews': <dynamic>[], 'decisions': <dynamic>[]}})
      ..respondJson('/api/assignments/student/c-2', {'items': <dynamic>[], 'totalPages': 0})
      ..respondJson('/api/coaching/subscriptions/children/c-1/access', {'data': {'hasAccess': true, 'enforcementEnabled': true, 'planName': 'Yıllık', 'accessUntil': '2027-06-30T00:00:00Z'}})
      ..respondJson('/api/coaching/subscriptions/children/c-2/access', {'data': {'hasAccess': false, 'enforcementEnabled': true}})
      ..respondJson('/api/coaching/finance/children/c-1', {'data': {'balance': 1250.5, 'overdueAmount': 250, 'totalCount': 1, 'agreements': [
        {'title': 'Kış dönemi', 'totalAmount': 3000, 'balance': 1250.5, 'isCancelled': false, 'installments': [
          {'dueOn': '2026-12-01', 'amount': 250, 'balance': 250, 'isOverdue': true}, {'dueOn': '2026-11-01', 'amount': 250, 'balance': 0, 'isOverdue': false}]},
      ]}})
      ..respondJson('/api/coaching/finance/children/c-2', {'data': {'balance': 0, 'overdueAmount': 0, 'totalCount': 0, 'agreements': <dynamic>[]}})
      ..respondJson(ParentApi.announcementsPath, {'items': [
        {'id': 'n-1', 'institutionName': 'Deneme Kurumu', 'title': 'Veli toplantısı', 'body': 'Cumartesi saat 11.00’de.', 'sentAt': '2026-12-16T09:00:00Z', 'isNew': true}], 'totalCount': 1})
      ..respondJson(PreferencesScreen.path, {'data': [
        {'category': 'Goals', 'label': 'Akademik hedefler', 'inApp': true, 'email': false},
        {'category': 'ParentSummary', 'label': 'Haftalık veli özeti', 'inApp': true, 'email': true, 'textAvailable': true, 'whatsApp': true, 'pushAvailable': true, 'push': true},
      ]});
  }
  final server = FakeAdapter();
  final cookies = CookieJar();
  final cache = _Cache();
  late final Api api;
}

Future<void> _open(WidgetTester tester, _Env env, {String? path, Size size = const Size(412, 915), double textScale = 1, ThemeMode? theme}) async {
  tester.view.physicalSize = size;
  tester.view.devicePixelRatio = 1;
  tester.platformDispatcher.textScaleFactorTestValue = textScale;
  addTearDown(() { tester.view.reset(); tester.platformDispatcher.clearTextScaleFactorTestValue(); });
  FlutterSecureStorage.setMockInitialValues({'theme': ?theme?.name});
  await env.cookies.saveFromResponse(Uri.parse('https://maxkoc.com$_refresh'), [Cookie('eduplatform_refresh', 'r-1')..path = '/']);
  await tester.pumpWidget(ProviderScope(overrides: [
    apiProvider.overrideWithValue(env.api), cacheProvider.overrideWithValue(env.cache), updateRequiredProvider.overrideWith((ref) async => false),
  ], child: const MaxkocApp()));
  await tester.pumpAndSettle();
  if (path != null) {
    final router = ProviderScope.containerOf(tester.element(find.byType(MaxkocApp))).read(routerProvider);
    path == '/duyurular' ? router.go(path) : unawaited(router.push(path));
    await tester.pumpAndSettle();
  }
}

Future<void> _see(WidgetTester tester, Finder finder) async {
  if (finder.evaluate().isEmpty) await tester.scrollUntilVisible(finder, 200, scrollable: find.byType(Scrollable).last);
  await tester.ensureVisible(finder.first);
  await tester.pumpAndSettle();
}

void main() {
  testWidgets('a parent of two children opens one and changes to the other', (tester) async {
    final env = _Env();
    await _open(tester, env);
    expect(find.text('Bu hafta 9/14 görev'), findsOneWidget);
    expect(find.text('Bu hafta 3/4 görev'), findsOneWidget);
    await tester.tap(find.text('Elif Kaya'));
    await tester.pumpAndSettle();
    expect(find.text('9/14 görev tamamlandı'), findsOneWidget);
    expect(find.text('Üç gündür çalışma girilmedi.'), findsOneWidget);
    await tester.tap(find.widgetWithText(ChoiceChip, 'Can'));
    await tester.pumpAndSettle();
    expect(find.text('3/4 görev tamamlandı'), findsOneWidget);
    expect(find.text('9/14 görev tamamlandı'), findsNothing);
    expect(env.cache.keys, isEmpty, reason: 'nothing about a child is kept on the phone');
  });

  testWidgets('the child page shows plan, review and assignments, and moves by week', (tester) async {
    final env = _Env();
    await _open(tester, env, path: '/cocuklarim/c-1');
    await _see(tester, find.text('Paragraf çöz'));
    expect(find.text('Türkçe, 20 soru, 16:00–16:40, 40 dk'), findsOneWidget);
    await _see(tester, find.byTooltip('Sonraki hafta'));
    await tester.tap(find.byTooltip('Sonraki hafta'));
    await tester.pumpAndSettle();
    expect(env.server.requests.last.uri.queryParameters['weekStart'], dateOnly(_monday.add(const Duration(days: 7))));
    expect(find.text('Öteki haftanın işi'), findsOneWidget);
    await _see(tester, find.text('İyi bir hafta geçirdi.'));
    await _see(tester, find.text('Öğretmenin yorumu: Aferin.'));
    expect(find.text('85/100'), findsOneWidget);
  });

  testWidgets('a child who stopped sharing is not opened and nothing is asked about them', (tester) async {
    final env = _Env();
    env.server.respondJson(ParentApi.linksPath, [_link('c-1', 'Elif Kaya', visible: false), _link('c-2', 'Can Kaya', status: 'Pending')]);
    await _open(tester, env, path: '/cocuklarim/c-1');
    expect(find.textContaining('paylaşmayı kapattı'), findsOneWidget);
    expect(env.server.requests.where((r) => r.path.startsWith(_elif) || r.path.startsWith(_can)), isEmpty);
  });

  testWidgets('when sharing is turned off, a refresh removes what was on the screen', (tester) async {
    final env = _Env();
    await _open(tester, env, path: '/cocuklarim/c-1');
    expect(find.text('9/14 görev tamamlandı'), findsOneWidget);
    env.server.respondJson('$_elif/week', {'message': 'Çocuğun bu bilgiyi paylaşmıyor.'}, status: 403);
    await tester.fling(find.text('9/14 görev tamamlandı'), const Offset(0, 400), 1000);
    await tester.pumpAndSettle();
    expect(find.text('9/14 görev tamamlandı'), findsNothing);
    expect(find.text('Çocuğun bu bilgiyi paylaşmıyor.'), findsOneWidget);
  });

  testWidgets('one part that fails leaves the rest of the page readable', (tester) async {
    final env = _Env();
    env.server.respondJson('$_elif/adherence', {'message': 'x'}, status: 500);
    await _open(tester, env, path: '/cocuklarim/c-1');
    expect(find.text('9/14 görev tamamlandı'), findsOneWidget);
    await _see(tester, find.text('Haftalık gidişat şu an yüklenemedi.'));
  });

  testWidgets('fees are shown per child, without any way to pay', (tester) async {
    await _open(tester, _Env(), path: '/ucretler');
    expect(find.text('Yıllık, 30 Haziran 2027 tarihine kadar'), findsOneWidget);
    expect(find.text('Kalan: 1.250,50 TL'), findsOneWidget);
    expect(find.text('Gecikmiş: 250,00 TL'), findsOneWidget);
    expect(find.text('1 Aralık 2026: 250,00 TL, gecikti'), findsOneWidget);
    await _see(tester, find.text('Etkin bir Koçluk aboneliği yok.'));
    expect(find.byType(FilledButton), findsNothing);
  });

  testWidgets('announcements are listed', (tester) async {
    await _open(tester, _Env(), path: '/duyurular');
    expect(find.text('Veli toplantısı'), findsOneWidget);
    expect(find.text('Deneme Kurumu, 16 Aralık 12:00'), findsOneWidget);
  });

  testWidgets('a preference is saved at once, keeps WhatsApp, and goes back when it fails', (tester) async {
    final env = _Env();
    await _open(tester, env, path: '/bildirim-tercihleri');
    expect(find.text('Akademik hedefler'), findsNothing);
    await tester.tap(find.widgetWithText(SwitchListTile, 'E-posta'));
    await tester.pumpAndSettle();
    final sent = env.server.requests.last;
    expect(sent.method, 'PUT');
    expect((sent.data! as Map)['preferences'], [{'category': 'ParentSummary', 'inApp': true, 'email': false, 'sms': false, 'whatsApp': true, 'push': true}]);
    env.server.respondJson(PreferencesScreen.path, {'message': 'Kaydedilemedi.'}, status: 400);
    await tester.tap(find.widgetWithText(SwitchListTile, 'Telefon bildirimi'));
    await tester.pumpAndSettle();
    expect(find.text('Kaydedilemedi.'), findsOneWidget);
    expect(tester.widget<SwitchListTile>(find.widgetWithText(SwitchListTile, 'Telefon bildirimi')).value, isTrue);
  });

  test('each role opens only its own pages', () {
    SessionState of(UserRole role) => SessionState(SessionStatus.signedIn, account: Account(id: 'x', firstName: '', lastName: '', email: '', role: role));
    for (final path in ['/cocuklarim/c-1', '/ucretler']) {
      expect(redirectFor(of(UserRole.parent), path), isNull, reason: path);
      expect(redirectFor(of(UserRole.student), path), '/bugun', reason: path);
    }
    expect(redirectFor(of(UserRole.student), '/bildirim-tercihleri'), isNull);
  });

  test('money', () => expect([lira(0), lira(1250.5), lira(1234567)], ['0,00 TL', '1.250,50 TL', '1.234.567,00 TL']));

  for (final theme in [ThemeMode.light, ThemeMode.dark]) {
    for (final path in <String?>[null, '/cocuklarim/c-1', '/duyurular', '/ucretler', '/bildirim-tercihleri']) {
      testWidgets('${path ?? '/cocuklarim'} fits a small phone with large text (${theme.name})', (tester) async {
        await _open(tester, _Env(), path: path, size: const Size(360, 640), textScale: 2, theme: theme);
        expect(tester.takeException(), isNull);
        for (var i = 0; i < 8; i++) {
          await tester.drag(find.byType(Scrollable).last, const Offset(0, -400), warnIfMissed: false);
          await tester.pumpAndSettle();
          expect(tester.takeException(), isNull);
        }
      });

      testWidgets('${path ?? '/cocuklarim'} is readable and easy to tap (${theme.name})', (tester) async {
        final semantics = tester.ensureSemantics();
        await _open(tester, _Env(), path: path, theme: theme);
        await expectLater(tester, meetsGuideline(textContrastGuideline));
        await expectLater(tester, meetsGuideline(androidTapTargetGuideline));
        await expectLater(tester, meetsGuideline(labeledTapTargetGuideline));
        semantics.dispose();
      });
    }
  }
}
