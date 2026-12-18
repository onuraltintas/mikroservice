import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:cookie_jar/cookie_jar.dart';
import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:maxkampus_mobile/app/router.dart';
import 'package:maxkampus_mobile/core/api.dart';
import 'package:maxkampus_mobile/core/cache.dart';
import 'package:maxkampus_mobile/core/session.dart';
import 'package:maxkampus_mobile/core/update.dart';
import 'package:maxkampus_mobile/features/guardian/guardian_api.dart';
import 'package:maxkampus_mobile/features/notices/notices_screen.dart';
import 'package:maxkampus_mobile/features/preferences/preferences_screen.dart';
import 'package:maxkampus_mobile/main.dart';
import 'package:maxkampus_mobile/ui/widgets.dart';

import 'helpers.dart';

const _g = GuardianApi.base;
const _role = 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role';
const _c1 = '11111111-1111-4111-8111-111111111111', _c2 = '22222222-2222-4222-8222-222222222222';
const _conv = '33333333-3333-4333-8333-333333333333';

class _Cache extends ResponseCache {
  @override
  Future<void> write(String userId, String key, dynamic json) async {}
  @override
  Future<({dynamic data, DateTime savedAt})?> read(String userId, String key) async => null;
  @override
  Future<void> clear() async {}
}

class _Env {
  _Env() {
    api = Api(dio: Dio(BaseOptions(baseUrl: baseUrl))..httpClientAdapter = server, cookies: cookies, appToken: () async => null);
    final later = DateTime.now().toUtc().add(const Duration(days: 2));
    String at(int hours) => later.add(Duration(hours: hours)).toIso8601String();
    server
      ..respondJson(Api.refreshPath, {'accessToken': makeJwt({'sub': 'g-1', 'given_name': 'Ayşe', 'family_name': 'Kaya', 'email': 'ayse@example.com', _role: 'CourseGuardian'})})
      ..respondJson(Api.revokePath, {})
      ..respondJson('$_g/children', [
        {'studentId': _c2, 'studentName': 'Zeynep Kaya', 'workspaceId': 'w-1', 'workspaceName': 'Işık Kurs', 'relationship': 'Mother', 'isPayer': false},
        {'studentId': _c1, 'studentName': 'Can Kaya', 'workspaceId': 'w-1', 'workspaceName': 'Işık Kurs', 'relationship': 'Mother', 'isPayer': true},
      ])
      ..respondJson('$_g/children/$_c1/lessons', [
        {'lessonId': 'l-1', 'courseName': 'Matematik', 'subject': 'Kesirler', 'groupName': '8-A', 'teacherName': 'Deniz Ak', 'startsAt': at(0), 'endsAt': at(1), 'status': 'Scheduled'},
        {'lessonId': 'l-2', 'courseName': 'Fen', 'subject': null, 'groupName': null, 'teacherName': null, 'startsAt': at(24), 'endsAt': at(25), 'status': 'Cancelled'},
      ])
      ..respondJson('$_g/children/$_c1/attendance', [
        {'lessonId': 'l-0', 'courseName': 'Matematik', 'subject': null, 'startsAt': '2026-12-10T11:00:00Z', 'endsAt': '2026-12-10T12:00:00Z', 'status': 'Absent'},
      ])
      ..respondJson('$_g/children/$_c1/assignments', [
        {'assignmentId': 'a-1', 'courseName': 'Matematik', 'title': 'Kesirler testi', 'instructions': '1–20 arası', 'dueAt': '2026-12-15T18:00:00Z',
          'completion': 'Partial', 'completionNote': '3. soru boş', 'score': 72.5, 'feedback': 'Tekrar edelim.', 'reviewedAt': '2026-12-16T10:00:00Z'},
      ])
      ..respondJson('$_g/children/$_c1/finance', {'studentId': _c1, 'balance': 1250.5, 'totalCharges': 3000, 'totalPayments': 1749.5,
        'installments': [{'id': 'i-1', 'label': 'Ocak taksiti', 'amount': 1250.5, 'remainingAmount': 1250.5, 'dueOn': '2027-01-05'}],
        'payments': [{'id': 'p-1', 'method': 'BankTransfer', 'amount': 1749.5, 'receivedAt': '2026-12-01T09:00:00Z'}]})
      ..respondJson('$_g/announcements', [
        {'id': 'n-1', 'workspaceId': 'w-1', 'workspaceName': 'Işık Kurs', 'title': 'Veli toplantısı', 'body': 'Cumartesi 11.00’de.', 'sentAt': '2026-12-16T09:00:00Z',
          'studentNames': ['Can Kaya'], 'readAt': null},
      ])
      ..respondJson('$_g/announcements/n-1/read', {})
      ..respondJson('$_g/conversations', [_conversation(unread: true)])
      ..respondJson('$_g/conversations/$_conv', _thread())
      ..respondJson('$_g/children/$_c1/message-targets', [
        {'kind': 'InstitutionGuardian', 'teacherUserId': null, 'name': 'Işık Kurs'},
        {'kind': 'TeacherGuardian', 'teacherUserId': 't-1', 'name': 'Deniz Ak'},
      ])
      ..respondJson('/api/course-management/v1/features', {'messaging': true, 'messageAttachments': true})
      ..respondJson(NoticesScreen.path, [
        {'id': 'x-1', 'title': 'maxkampüs', 'message': 'Kurumdan yeni bir duyuru var.', 'type': 'CourseManagement.GuardianAnnouncement', 'isRead': false, 'createdAt': '2026-12-16T09:00:00Z'},
      ])
      ..respondJson(PreferencesScreen.path, {'data': [
        {'category': 'CourseGuardianAnnouncements', 'label': 'Kurum duyuruları', 'audience': ['Guardian'], 'inApp': true, 'email': true, 'pushAvailable': false, 'push': true},
        {'category': 'CourseStaffSomething', 'label': 'Personel için', 'audience': ['Staff'], 'inApp': true, 'email': false, 'pushAvailable': false, 'push': true},
      ]});
  }
  final server = FakeAdapter();
  final cookies = CookieJar();
  late final Api api;
}

Map<String, dynamic> _conversation({bool unread = false}) => {'id': _conv, 'kind': 'TeacherGuardian', 'workspaceId': 'w-1', 'workspaceName': 'Işık Kurs',
  'studentId': _c1, 'studentName': 'Can Kaya', 'guardianId': 'gl-1', 'guardianName': 'Ayşe Kaya', 'teacherUserId': 't-1', 'teacherName': 'Deniz Ak',
  'lastMessageAt': '2026-12-17T10:00:00Z', 'messageCount': 2, 'unread': unread, 'reviewOnly': false, 'lastReviewedAt': null};

Map<String, dynamic> _thread({List<Map<String, dynamic>> extra = const []}) => {'conversation': _conversation(), 'messages': [
  {'id': 'm-1', 'side': 'Guardian', 'senderName': 'Ayşe Kaya', 'mine': true, 'body': 'Merhaba, Can bugün gelemeyecek.', 'sentAt': '2026-12-17T09:00:00Z'},
  {'id': 'm-2', 'side': 'Staff', 'senderName': 'Deniz Ak', 'mine': false, 'body': 'Bilgi için teşekkürler.', 'sentAt': '2026-12-17T10:00:00Z',
    'attachment': {'id': 'f-1', 'fileName': 'odev.pdf', 'contentType': 'application/pdf', 'sizeBytes': 245760}},
  ...extra,
], 'reviews': <dynamic>[], 'otherSideReadAt': '2026-12-17T09:30:00Z', 'canWrite': true};

Future<void> _open(WidgetTester tester, _Env env, {String? path, Size size = const Size(412, 915), double textScale = 1}) async {
  tester.view.physicalSize = size;
  tester.view.devicePixelRatio = 1;
  tester.platformDispatcher.textScaleFactorTestValue = textScale;
  addTearDown(() { tester.view.reset(); tester.platformDispatcher.clearTextScaleFactorTestValue(); });
  FlutterSecureStorage.setMockInitialValues({});
  await env.cookies.saveFromResponse(Uri.parse('$baseUrl${Api.refreshPath}'), [Cookie(Api.refreshCookie, 'r-1')..path = Api.authBase]);
  await tester.pumpWidget(ProviderScope(overrides: [
    apiProvider.overrideWithValue(env.api), cacheProvider.overrideWithValue(_Cache()), updateRequiredProvider.overrideWith((ref) async => false),
  ], child: const MaxkampusApp()));
  await tester.pumpAndSettle();
  if (path != null) {
    final router = ProviderScope.containerOf(tester.element(find.byType(MaxkampusApp))).read(routerProvider);
    const tabs = {'/cocuklar', '/mesajlar', '/duyurular', '/ben'};
    tabs.contains(path) ? router.go(path) : unawaited(router.push(path));
    await tester.pumpAndSettle();
  }
}

Future<void> _see(WidgetTester tester, Finder finder) async {
  if (finder.evaluate().isEmpty) await tester.scrollUntilVisible(finder, 200, scrollable: find.byType(Scrollable).last);
  expect(finder, findsWidgets);
}

void main() {
  testWidgets('signed out: the sign-in screen speaks to guardians', (tester) async {
    final env = _Env();
    tester.view.physicalSize = const Size(412, 915);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.reset);
    FlutterSecureStorage.setMockInitialValues({});
    await tester.pumpWidget(ProviderScope(overrides: [
      apiProvider.overrideWithValue(env.api), cacheProvider.overrideWithValue(_Cache()), updateRequiredProvider.overrideWith((ref) async => false),
    ], child: const MaxkampusApp()));
    await tester.pumpAndSettle();
    expect(find.text('maxkampüs veli girişi'), findsOneWidget);
  });

  testWidgets('children are listed by institution in Turkish order, with four tabs', (tester) async {
    final env = _Env();
    await _open(tester, env);
    for (final label in const ['Öğrenciler', 'Mesajlar', 'Duyurular', 'Ben']) {
      expect(find.descendant(of: find.byType(NavigationBar), matching: find.text(label)), findsOneWidget);
    }
    expect(find.text('Işık Kurs'), findsOneWidget);
    expect(tester.getTopLeft(find.text('Can Kaya')).dy, lessThan(tester.getTopLeft(find.text('Zeynep Kaya')).dy));
    expect(find.text('Anne'), findsNWidgets(2));
  });

  testWidgets('a child shows lessons, attendance, homework and, for the payer, payments', (tester) async {
    final env = _Env();
    await _open(tester, env, path: '/cocuklar/$_c1');
    expect(find.text('Can Kaya'), findsOneWidget);
    expect(find.text('Matematik'), findsOneWidget);
    expect(find.text('Kesirler · 8-A · Deniz Ak'), findsOneWidget);
    expect(find.text('İptal'), findsOneWidget);

    await tester.tap(find.text('Yoklama'));
    await tester.pumpAndSettle();
    expect(find.text('Gelmedi 1'), findsOneWidget);

    await tester.tap(find.text('Ödevler'));
    await tester.pumpAndSettle();
    expect(find.text('Eksik yaptı'), findsOneWidget);
    expect(find.text('Puan: 72,5'), findsOneWidget);
    expect(find.text('Öğretmenin değerlendirmesi: Tekrar edelim.'), findsOneWidget);
    expect(find.text('Öğretmen notu: 3. soru boş'), findsOneWidget);

    await tester.tap(find.text('Ödemeler'));
    await tester.pumpAndSettle();
    expect(find.text('1.250,50 ₺'), findsWidgets);
    expect(find.text('Ocak taksiti'), findsOneWidget);
    await _see(tester, find.textContaining('Havale / EFT'));
  });

  testWidgets('a child whose guardian is not the payer has no payments tab', (tester) async {
    final env = _Env();
    env.server
      ..respondJson('$_g/children/$_c2/lessons', <dynamic>[])
      ..respondJson('$_g/children/$_c2/attendance', <dynamic>[])
      ..respondJson('$_g/children/$_c2/assignments', <dynamic>[]);
    await _open(tester, env, path: '/cocuklar/$_c2');
    expect(find.text('Ödemeler'), findsNothing);
    expect(find.text('Yaklaşan ders yok'), findsOneWidget);
    expect(env.server.requests.any((r) => r.path.endsWith('/finance')), isFalse);
  });

  testWidgets('a removed link says so instead of showing the child', (tester) async {
    final env = _Env();
    await _open(tester, env, path: '/cocuklar/44444444-4444-4444-8444-444444444444');
    expect(find.text('Bu öğrenci artık bağlı değil'), findsOneWidget);
  });

  testWidgets('opening an announcement marks it read', (tester) async {
    final env = _Env();
    await _open(tester, env, path: '/duyurular');
    expect(find.text('Yeni'), findsOneWidget);
    expect(find.text('Cumartesi 11.00’de.'), findsNothing);
    await tester.tap(find.text('Veli toplantısı'));
    await tester.pumpAndSettle();
    expect(find.text('Cumartesi 11.00’de.'), findsOneWidget);
    expect(find.text('Yeni'), findsNothing);
    expect(env.server.requests.any((r) => r.method == 'POST' && r.path == '$_g/announcements/n-1/read'), isTrue);
  });

  testWidgets('announcements switched off on the server show an empty page, not an error', (tester) async {
    final env = _Env();
    env.server.respondJson('$_g/announcements', {'message': 'yok'}, status: 404);
    await _open(tester, env, path: '/duyurular');
    expect(find.text('Duyuru yok'), findsOneWidget);
  });

  testWidgets('messages: the list shows unread, the thread sends a reply with the read receipt', (tester) async {
    final env = _Env();
    await _open(tester, env, path: '/mesajlar');
    expect(find.text('Deniz Ak (öğretmen)'), findsOneWidget);
    expect(find.byWidgetPredicate((w) => w is CountBadge && w.label == 'Okunmamış mesaj var'), findsOneWidget);
    // The tab says how many conversations wait.
    expect(find.byWidgetPredicate((w) => w is CountBadge && w.label == '1 okunmamış yazışma'), findsOneWidget);

    await tester.tap(find.text('Deniz Ak (öğretmen)'));
    await tester.pumpAndSettle();
    expect(find.text('Can Kaya hakkında'), findsOneWidget);
    expect(find.text('Okundu'), findsOneWidget);
    expect(find.text('odev.pdf · 240 KB'), findsOneWidget);
    expect(find.byTooltip('Dosya gönder'), findsOneWidget);

    env.server.on('$_g/conversations/$_conv/messages', (o) {
      final body = (o.data as Map)['body'];
      return FakeAdapter.jsonResponse(_thread(extra: [
        {'id': (o.data as Map)['id'], 'side': 'Guardian', 'senderName': 'Ayşe Kaya', 'mine': true, 'body': body, 'sentAt': '2026-12-17T11:00:00Z'},
      ]));
    });
    await tester.enterText(find.byType(TextField), 'Yarın gelecek.');
    await tester.tap(find.byTooltip('Gönder'));
    await tester.pumpAndSettle();
    expect(find.text('Yarın gelecek.'), findsOneWidget);
    expect(find.text('Henüz okunmadı'), findsOneWidget);
    final sent = env.server.requests.lastWhere((r) => r.path.endsWith('/messages'));
    expect((sent.data as Map)['body'], 'Yarın gelecek.');
    expect((sent.data as Map)['id'], isA<String>());
  });

  testWidgets('a new message picks the child and the receiver, then opens the conversation', (tester) async {
    final env = _Env();
    env.server.on('$_g/conversations', (o) => o.method == 'POST'
        ? FakeAdapter.jsonResponse(_thread())
        : FakeAdapter.jsonResponse([_conversation()]));
    await _open(tester, env, path: '/mesajlar');
    await tester.tap(find.text('Yeni mesaj'));
    await tester.pumpAndSettle();
    await tester.tap(find.widgetWithText(ChoiceChip, 'Can Kaya'));
    await tester.pumpAndSettle();
    await tester.tap(find.widgetWithText(ChoiceChip, 'Işık Kurs (kurum)'));
    await tester.enterText(find.widgetWithText(TextField, 'Mesaj'), 'Merhaba');
    await tester.tap(find.text('Gönder'));
    await tester.pumpAndSettle();
    final start = env.server.requests.lastWhere((r) => r.method == 'POST' && r.path == '$_g/conversations');
    expect(start.data, containsPair('kind', 2));
    expect(start.data, containsPair('studentId', _c1));
    expect(find.text('Can Kaya hakkında'), findsOneWidget);
  });

  testWidgets('notices and preferences use the maxkampüs lists; staff rows stay hidden', (tester) async {
    final env = _Env();
    await _open(tester, env, path: '/bildirimler');
    expect(find.text('Kurumdan yeni bir duyuru var.'), findsOneWidget);
    await tester.tap(find.text('Kurumdan yeni bir duyuru var.'));
    await tester.pumpAndSettle();
    expect(find.text('Veli toplantısı'), findsOneWidget);

    final router = ProviderScope.containerOf(tester.element(find.byType(MaxkampusApp))).read(routerProvider);
    unawaited(router.push('/bildirim-tercihleri'));
    await tester.pumpAndSettle();
    expect(find.text('Kurum duyuruları'), findsOneWidget);
    expect(find.text('Personel için'), findsNothing);
    expect(find.text('Telefon bildirimi'), findsNothing);
    await tester.tap(find.widgetWithText(SwitchListTile, 'E-posta'));
    await tester.pumpAndSettle();
    final put = env.server.requests.lastWhere((r) => r.method == 'PUT');
    expect(jsonEncode(put.data), contains('"email":false'));
  });

  testWidgets('sign-out revokes the maxkampüs session', (tester) async {
    final env = _Env();
    await _open(tester, env, path: '/ben');
    await _see(tester, find.text('Çıkış yap'));
    await tester.tap(find.widgetWithText(OutlinedButton, 'Çıkış yap'));
    await tester.pumpAndSettle();
    await tester.tap(find.widgetWithText(TextButton, 'Çıkış yap'));
    await tester.pumpAndSettle();
    expect(find.text('maxkampüs veli girişi'), findsOneWidget);
    expect(env.server.requests.any((r) => r.path == Api.revokePath), isTrue);
  });

  testWidgets('pages fit a small phone with large text in both themes', (tester) async {
    for (final path in ['/cocuklar', '/cocuklar/$_c1', '/duyurular', '/mesajlar', '/mesajlar/$_conv', '/ben']) {
      final env = _Env();
      await _open(tester, env, path: path, size: const Size(360, 640), textScale: 2);
      expect(tester.takeException(), isNull, reason: path);
    }
  });

  testWidgets('tap targets and contrast meet the guidelines', (tester) async {
    final handle = tester.ensureSemantics();
    final env = _Env();
    await _open(tester, env, path: '/cocuklar/$_c1');
    await expectLater(tester, meetsGuideline(androidTapTargetGuideline));
    await expectLater(tester, meetsGuideline(textContrastGuideline));
    handle.dispose();
  });
}
