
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
import 'package:maxkampus_mobile/features/staff/lesson_api.dart';
import 'package:maxkampus_mobile/main.dart';

import 'helpers.dart';

const _role = 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role';
const _teacher = {'id': 'w-1', 'name': 'Işık Kurs', 'type': 'Institution', 'role': 'Teacher', 'isReadOnly': false};
const _owner = {'id': 'w-2', 'name': 'Umut Akademi', 'type': 'Institution', 'role': 'Owner', 'isReadOnly': true};

Future<FakeAdapter> _open(WidgetTester tester, {Object role = 'CourseTeacher', Object? workspaces = const [_teacher], bool offline = false, List<Object>? lessons, List<Object> waiting = const [],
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
  server
    ..respondJson('${LessonApi.base('w-1')}/lessons', lessons ?? <dynamic>[])
    ..respondJson('${LessonApi.base('w-1')}/overview', {'lessonsWaitingForAttendance': waiting});
  offline ? server.failConnection(StaffController.path) : server.respondJson(StaffController.path, workspaces);
  await cookies.saveFromResponse(Uri.parse('$baseUrl${Api.refreshPath}'), [Cookie(Api.refreshCookie, 'r-1')..path = Api.authBase]);
  await tester.pumpWidget(ProviderScope(overrides: [
    apiProvider.overrideWithValue(api), updateRequiredProvider.overrideWith((ref) async => false),
  ], child: const MaxkampusApp()));
  await tester.pumpAndSettle();
  return server;
}

/// A lesson that began [start] from now; [marks] are the students' saved attendance.
Map<String, dynamic> _lesson({Duration start = const Duration(minutes: -90), Duration length = const Duration(hours: 1), String status = 'Scheduled', List<String?> marks = const [null, null]}) {
  final from = DateTime.now().toUtc().add(start);
  return {'id': 'l-1', 'courseName': 'Matematik', 'groupName': '8-A', 'roomName': null, 'status': status,
    'startsAt': from.toIso8601String(), 'endsAt': from.add(length).toIso8601String(), 'students': [
      for (final (i, m) in marks.indexed) {'studentId': 's-$i', 'displayName': const ['Ali Can', 'Ece Su'][i], 'attendanceStatus': m, 'isActive': true},
      {'studentId': 's-9', 'displayName': 'Ayrılan Öğrenci', 'attendanceStatus': null, 'isActive': false},
    ]};
}
const _attendance = '/api/course-management/v1/workspaces/w-1/lessons/l-1/attendance';
const _complete = '/api/course-management/v1/workspaces/w-1/lessons/l-1/complete';

Future<void> _openLesson(WidgetTester tester) async {
  await tester.tap(find.textContaining('Matematik'));
  await tester.pumpAndSettle();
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

  testWidgets('a class is marked, saved in one request and then completed', (tester) async {
    final server = await _open(tester, lessons: [_lesson()]);
    expect(find.text('Yoklama bekliyor'), findsOneWidget);
    await _openLesson(tester);
    expect(find.text('Ayrılan Öğrenci'), findsNothing);
    expect(find.text('Dersi tamamla'), findsNothing);
    await tester.tap(find.widgetWithText(ChoiceChip, 'Gelmedi').first);
    await tester.pump();
    await tester.tap(find.text('Kalanların hepsi geldi'));
    await tester.pump();
    expect(find.text('Geldi 1 · Gelmedi 1'), findsOneWidget);
    server.on(_attendance, (_) => ResponseBody.fromString('', 204));
    await tester.tap(find.text('Yoklamayı kaydet'));
    await tester.pumpAndSettle();
    expect(find.text('Yoklama kaydedildi.'), findsOneWidget);
    final sent = server.requests.where((r) => r.path == _attendance).single;
    expect(sent.method, 'PUT');
    expect(sent.data, {'items': [{'studentId': 's-0', 'status': 2}, {'studentId': 's-1', 'status': 1}]});
    server.on(_complete, (_) => ResponseBody.fromString('', 204));
    server.respondJson('${LessonApi.base('w-1')}/lessons', [_lesson(status: 'Completed', marks: ['Absent', 'Present'])]);
    await tester.tap(find.text('Dersi tamamla'));
    await tester.pumpAndSettle();
    expect(server.requests.where((r) => r.path == _complete), isEmpty, reason: 'asked first');
    await tester.tap(find.descendant(of: find.byType(AlertDialog), matching: find.text('Dersi tamamla')));
    await tester.pumpAndSettle();
    expect(server.requests.where((r) => r.path == _complete), hasLength(1));
    expect(find.text('Tamamlandı'), findsOneWidget);
  });

  testWidgets('marks that could not be saved stay, and leaving asks first', (tester) async {
    final server = await _open(tester, lessons: [_lesson()]);
    await _openLesson(tester);
    await tester.tap(find.text('Kalanların hepsi geldi'));
    await tester.pump();
    server.failConnection(_attendance);
    await tester.tap(find.text('Yoklamayı kaydet'));
    await tester.pumpAndSettle();
    expect(find.textContaining('Kaydedilmedi.'), findsOneWidget);
    expect(find.text('Geldi 2'), findsOneWidget);
    server.respondJson(_attendance, {'code': 'Attendance.LessonClosed'}, status: 409);
    await tester.tap(find.text('Yoklamayı kaydet'));
    await tester.pumpAndSettle();
    expect(find.textContaining('yoklama değiştirilemez'), findsOneWidget);
    await tester.tap(find.byType(BackButton));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Vazgeç'));
    await tester.pumpAndSettle();
    expect(find.text('Geldi 2'), findsOneWidget);
    await tester.tap(find.byType(BackButton));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Kaydetmeden çık'));
    await tester.pumpAndSettle();
    expect(_tab('Bugün'), findsOneWidget);
    expect(find.text('Yoklama bekliyor'), findsOneWidget);
  });

  testWidgets('a lesson that has not begun, or is over, cannot be marked', (tester) async {
    final server = await _open(tester, lessons: [_lesson(start: const Duration(minutes: 5))]);
    await _openLesson(tester);
    expect(find.textContaining('henüz başlamadı'), findsOneWidget);
    expect(find.byType(ChoiceChip), findsNothing);
    await tester.tap(find.byType(BackButton));
    server.respondJson('${LessonApi.base('w-1')}/lessons', [_lesson(status: 'Completed', marks: ['Late', 'Present'])]);
    await tester.pumpAndSettle();
    await _openLesson(tester);
    expect(find.text('Geç geldi'), findsOneWidget);
    expect(find.byType(ChoiceChip), findsNothing);
  });

  testWidgets('other days are asked for in Turkey time, and older waiting lessons are listed today only', (tester) async {
    final server = await _open(tester, lessons: const [], waiting: [
      {'id': 'l-0', 'courseName': 'Fizik', 'groupName': null, 'startsAt': DateTime.now().toUtc().subtract(const Duration(days: 2)).toIso8601String()}]);
    expect(find.text('Fizik'), findsOneWidget);
    await tester.tap(find.byTooltip('Sonraki gün'));
    await tester.pumpAndSettle();
    expect(find.text('Ders yok'), findsOneWidget);
    expect(find.text('Fizik'), findsNothing);
    final asked = server.requests.lastWhere((r) => r.path.endsWith('/lessons')).uri.queryParameters;
    final from = DateTime.parse(asked['from']!);
    expect(from.hour, 21);
    expect(DateTime.parse(asked['to']!).difference(from), const Duration(days: 1));
    await tester.tap(find.text('Bugüne dön'));
    await tester.pumpAndSettle();
    expect(find.text('Fizik'), findsOneWidget);
  });

  testWidgets('the attendance page fits a small phone with large text and meets the guidelines', (tester) async {
    await _open(tester, lessons: [_lesson()], size: const Size(360, 640), textScale: 2);
    final handle = tester.ensureSemantics();
    await expectLater(tester, meetsGuideline(androidTapTargetGuideline));
    await expectLater(tester, meetsGuideline(textContrastGuideline));
    await _openLesson(tester);
    expect(tester.takeException(), isNull);
    await expectLater(tester, meetsGuideline(androidTapTargetGuideline));
    await expectLater(tester, meetsGuideline(textContrastGuideline));
    handle.dispose();
  });
}
