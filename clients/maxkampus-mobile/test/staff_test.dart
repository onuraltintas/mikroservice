
import 'package:cookie_jar/cookie_jar.dart';
import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:maxkampus_mobile/app/router.dart';
import 'package:maxkampus_mobile/core/api.dart';
import 'package:maxkampus_mobile/core/dates.dart';
import 'package:maxkampus_mobile/core/update.dart';
import 'package:maxkampus_mobile/core/view.dart';
import 'package:maxkampus_mobile/features/guardian/guardian_api.dart';
import 'package:maxkampus_mobile/core/session.dart';
import 'package:maxkampus_mobile/features/preferences/preferences_screen.dart';
import 'package:maxkampus_mobile/core/push.dart';
import 'package:maxkampus_mobile/features/messages/message_api.dart';
import 'package:maxkampus_mobile/features/messages/thread_screen.dart';
import 'package:maxkampus_mobile/features/staff/homework_api.dart';
import 'package:maxkampus_mobile/features/staff/homework_screen.dart';
import 'package:maxkampus_mobile/features/staff/lesson_api.dart';
import 'package:maxkampus_mobile/features/staff/pay_screen.dart';
import 'package:maxkampus_mobile/main.dart';

import 'helpers.dart';

const _role = 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role';
const _teacher = {'id': 'w-1', 'name': 'Işık Kurs', 'type': 'Institution', 'role': 'Teacher', 'isReadOnly': false};
const _owner = {'id': 'w-2', 'name': 'Umut Akademi', 'type': 'Institution', 'role': 'Owner', 'isReadOnly': true};

Future<FakeAdapter> _open(WidgetTester tester, {Object role = 'CourseTeacher', Object? workspaces = const [_teacher], bool offline = false, List<Object>? lessons, List<Object> waiting = const [], List<Object> homework = const [], List<Object> groups = const [_group],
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
  server
    ..respondJson(_homework, homework)
    ..respondJson('${LessonApi.base('w-1')}/groups', groups)
    ..respondJson('$_homework/h-1/completions', [_student(), _student(id: 's-2', name: 'Ece Su')]);
  offline ? server.failConnection(StaffController.path) : server.respondJson(StaffController.path, workspaces);
  await cookies.saveFromResponse(Uri.parse('$baseUrl${Api.refreshPath}'), [Cookie(Api.refreshCookie, 'r-1')..path = Api.authBase]);
  await tester.pumpWidget(ProviderScope(overrides: [
    apiProvider.overrideWithValue(api), updateRequiredProvider.overrideWith((ref) async => false),
  ], child: const MaxkampusApp()));
  await tester.pumpAndSettle();
  return server;
}

final _homework = '${LessonApi.base('w-1')}/assignments';
const _group = {'id': 'g-1', 'name': '8-A', 'courseId': 'c-1', 'courseName': 'Matematik', 'archivedAt': null, 'studentCount': 2};
Map<String, dynamic> _work({String id = 'h-1', String title = 'Kesirler', int days = 1}) => {'id': id, 'title': title, 'instructions': 'Sayfa 40', 'courseName': 'Matematik',
  'groupId': 'g-1', 'studentId': null, 'dueAt': dueMoment(dayOf(DateTime.now().toUtc()).add(Duration(days: days))).toIso8601String(), 'recipientCount': 2};
Map<String, dynamic> _student({String id = 's-1', String name = 'Ali Can', String mark = 'NotMarked', String? note, num? score, String? feedback}) =>
    {'studentId': id, 'studentName': name, 'completion': mark, 'note': note, 'score': score, 'feedback': feedback};

Future<void> _openHomework(WidgetTester tester) async {
  await tester.tap(_tab('Ödevler'));
  await tester.pumpAndSettle();
  await tester.tap(find.text('Kesirler'));
  await tester.pumpAndSettle();
}

const _talk = '0b7a6c3e-6d1f-4f43-9c4e-2a1f5b3c9d10';
Map<String, dynamic> _conversation({String id = _talk, String kind = 'TeacherGuardian', bool unread = false, bool reviewOnly = false, String guardian = 'Ayşe Can'}) => {
  'id': id, 'kind': kind, 'workspaceId': 'w-1', 'workspaceName': 'Kurum', 'studentName': 'Ali Can', 'guardianName': guardian, 'teacherName': 'Deniz Ak',
  'lastMessageAt': '2026-12-22T10:00:00Z', 'unread': unread, 'reviewOnly': reviewOnly};
Map<String, dynamic> _talkDetail({String kind = 'TeacherGuardian', List<Map<String, dynamic>> more = const []}) => {
  'conversation': _conversation(kind: kind), 'reviews': <dynamic>[], 'otherSideReadAt': null, 'canWrite': true, 'messages': [
    {'id': 'm-1', 'side': 'Guardian', 'senderName': 'Ayşe Can', 'mine': false, 'body': 'Yarın gelemiyoruz.', 'sentAt': '2026-12-22T09:00:00Z'}, ...more]};
String _talks(String workspace) => '${LessonApi.base(workspace)}/conversations';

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

  testWidgets('homework is listed by its last day, newest of the past first, over every page', (tester) async {
    final server = await _open(tester);
    final many = [for (var i = 0; i < 200; i++) _work(id: 'old-$i', title: 'Eski $i', days: i - 300)];
    server.on(_homework, (o) => FakeAdapter.jsonResponse(o.queryParameters['skip'] == 0 ? many : [_work(title: 'Dünkü', id: 'h-2', days: -1), _work()]));
    await tester.tap(_tab('Ödevler'));
    await tester.pumpAndSettle();
    expect(find.text('Kesirler'), findsOneWidget);
    expect(find.text('Matematik · 8-A · 2 öğrenci'), findsWidgets);
    expect(find.text('Son gün: Yarın'), findsOneWidget);
    expect(tester.getTopLeft(find.text('Kesirler')).dy, lessThan(tester.getTopLeft(find.text('Dünkü')).dy));
    expect(tester.getTopLeft(find.text('Dünkü')).dy, lessThan(tester.getTopLeft(find.text('Eski 199')).dy));
  });

  testWidgets('homework is marked for the class in one request and keeps the notes', (tester) async {
    final server = await _open(tester, homework: [_work()]);
    server.respondJson('$_homework/h-1/completions', [_student(mark: 'Done', note: 'Düzenli'), _student(id: 's-2', name: 'Ece Su')]);
    await _openHomework(tester);
    await tester.tap(find.text('Kalanların hepsi yaptı'));
    await tester.pump();
    await tester.tap(find.widgetWithText(ChoiceChip, 'Eksik yaptı').first);
    await tester.pump();
    expect(find.text('Yaptı 1 · Eksik yaptı 1'), findsOneWidget);
    server.failConnection('$_homework/h-1/completions', once: true);
    await tester.tap(find.text('İşaretleri kaydet'));
    await tester.pumpAndSettle();
    expect(find.textContaining('Kaydedilmedi.'), findsOneWidget);
    server.respondJson('$_homework/h-1/completions', [_student(mark: 'Partial', note: 'Düzenli'), _student(id: 's-2', name: 'Ece Su', mark: 'Done')]);
    await tester.tap(find.text('İşaretleri kaydet'));
    await tester.pumpAndSettle();
    expect(find.text('İşaretler kaydedildi.'), findsOneWidget);
    final sent = server.requests.lastWhere((r) => r.method == 'PUT').data as Map;
    expect(sent['items'], unorderedEquals([{'studentId': 's-1', 'completion': 2, 'note': 'Düzenli'}, {'studentId': 's-2', 'completion': 1, 'note': null}]));
  });

  testWidgets('a note and a score with a comma are saved, and a retry sends only what is left', (tester) async {
    final server = await _open(tester, homework: [_work()]);
    const grade = '/submissions/s-1/grade';
    await _openHomework(tester);
    await tester.tap(find.text('Not ve puan').first);
    await tester.pumpAndSettle();
    Finder field(String label) => find.widgetWithText(TextField, label);
    Future<void> save() async {
      await tester.ensureVisible(find.text('Kaydet'));
      await tester.tap(find.text('Kaydet'));
      await tester.pumpAndSettle();
    }
    await tester.enterText(field('Not'), '3. soru boş');
    await save();
    expect(find.textContaining('önce ödevin durumunu seçin'), findsOneWidget);
    await tester.tap(find.widgetWithText(ChoiceChip, 'Eksik yaptı'));
    await tester.enterText(field('Puan (0–100)'), '100,5');
    await save();
    expect(find.textContaining('0 ile 100 arasında'), findsOneWidget);
    await tester.enterText(field('Puan (0–100)'), '72,5');
    server.failConnection('$_homework/h-1$grade', once: true);
    await save();
    expect(find.textContaining('Kaydedilmedi.'), findsOneWidget);
    server
      ..respondJson('$_homework/h-1$grade', {})
      ..respondJson('$_homework/h-1/completions', [_student(mark: 'Partial', note: '3. soru boş', score: 72.5)]);
    await save();
    final puts = server.requests.where((r) => r.method == 'PUT').toList();
    expect(puts.where((r) => r.path.endsWith('/completions')), hasLength(1));
    expect(puts.last.data, {'score': 72.5, 'feedback': null});
    expect(find.text('Puan 72,5 · Not: 3. soru boş'), findsOneWidget);
  });

  testWidgets('new homework goes to a group; sending again keeps its id', (tester) async {
    final server = await _open(tester, groups: [_group, {..._group, 'id': 'g-2', 'name': 'Boş grup', 'studentCount': 0}, {..._group, 'id': 'g-3', 'name': 'Eski grup', 'archivedAt': '2026-01-01T00:00:00Z'}]);
    await tester.tap(_tab('Ödevler'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Ödev ver'));
    await tester.pumpAndSettle();
    expect(find.byType(ChoiceChip), findsOneWidget);
    await tester.enterText(find.byType(TextField).first, ' Üslü sayılar ');
    await tester.tap(find.text('Ödevi ver'));
    await tester.pumpAndSettle();
    expect(find.text('Son günü seçin.'), findsOneWidget);
    await tester.tap(find.text('Son günü seç'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Tamam'));
    await tester.pumpAndSettle();
    server.failConnection(_homework, once: true);
    await tester.tap(find.text('Ödevi ver'));
    await tester.pumpAndSettle();
    expect(find.textContaining('Ödev verilmedi.'), findsOneWidget);
    await tester.tap(find.text('Ödevi ver'));
    await tester.pumpAndSettle();
    expect(find.text('Ödev verildi.'), findsOneWidget);
    final sent = [for (final r in server.requests) if (r.method == 'POST' && r.path == _homework) r.data as Map];
    expect(sent, hasLength(2));
    expect(sent.first['id'], sent.last['id']);
    expect(sent.last, containsPair('title', 'Üslü sayılar'));
    expect(sent.last, containsPair('groupId', 'g-1'));
    expect(sent.last['dueAt'], dueMoment(firstDueDay()).toIso8601String());
  });

  test('scores and last days', () {
    expect(parseScore('72,50'), 72.5);
    expect(parseScore('100'), 100);
    for (final bad in ['100,01', '7,555', '-1', 'a', '1e2', '']) { expect(parseScore(bad), isNull, reason: bad); }
    expect(firstDueDay(DateTime.utc(2026, 12, 23, 14, 59)), DateTime.utc(2026, 12, 23));
    expect(firstDueDay(DateTime.utc(2026, 12, 23, 15)), DateTime.utc(2026, 12, 24));
  });

  testWidgets('the homework pages fit a small phone with large text and meet the guidelines', (tester) async {
    await _open(tester, homework: [_work()], size: const Size(360, 640), textScale: 2);
    final handle = tester.ensureSemantics();
    Future<void> check() async {
      expect(tester.takeException(), isNull);
      await expectLater(tester, meetsGuideline(androidTapTargetGuideline));
      await expectLater(tester, meetsGuideline(textContrastGuideline));
    }
    await _openHomework(tester);
    await check();
    await tester.ensureVisible(find.text('Not ve puan').first);
    await tester.pumpAndSettle();
    await tester.tap(find.text('Not ve puan').first);
    await tester.pumpAndSettle();
    expect(find.byType(EvaluationScreen), findsOneWidget);
    await check();
    handle.dispose();
  });

  testWidgets('a teacher reads a guardian and answers from the institution side', (tester) async {
    final server = await _open(tester);
    server
      ..respondJson(_talks('w-1'), [_conversation(unread: true)])
      ..respondJson('${_talks('w-1')}/$_talk', _talkDetail())
      ..respondJson('${_talks('w-1')}/$_talk/messages', _talkDetail(more: [{'id': 'm-2', 'side': 'Staff', 'senderName': 'Deniz Ak', 'mine': true, 'body': 'Tamam.', 'sentAt': '2026-12-22T10:00:00Z'}]));
    await tester.tap(_tab('Mesajlar'));
    await tester.pumpAndSettle();
    expect(find.text('Ayşe Can'), findsOneWidget);
    await tester.tap(find.text('Ayşe Can'));
    await tester.pumpAndSettle();
    expect(find.text('Ali Can hakkında'), findsOneWidget);
    await tester.enterText(find.byType(TextField), 'Tamam.');
    await tester.tap(find.byTooltip('Gönder'));
    await tester.pumpAndSettle();
    expect(find.text('Henüz okunmadı'), findsOneWidget);
    expect(server.requests.where((r) => r.path.startsWith(GuardianApi.base)), isEmpty);
  });

  test('a colleague in the shared inbox is on this side but not "Siz"', () {
    final thread = Thread(_talkDetail(more: [{'id': 'm-2', 'side': 'Staff', 'senderName': 'Ece Ak', 'mine': false, 'body': 'Tamam.', 'sentAt': '2026-12-22T10:00:00Z'}]), staff: true);
    expect([for (final m in thread.messages) (m.ours, m.mine)], [(false, false), (true, false)]);
    expect(thread.receipt, 'Henüz okunmadı');
  });

  testWidgets('the owner does not see teachers\' conversations and picks in whose name to write', (tester) async {
    final server = await _open(tester, role: 'CourseInstitutionOwner', workspaces: [{..._owner, 'isReadOnly': false}]);
    final base = LessonApi.base(_owner['id']! as String), talks = '$base/conversations';
    server
      ..on(talks, (o) => FakeAdapter.jsonResponse(o.method == 'POST' ? _talkDetail(kind: 'InstitutionGuardian')
          : [_conversation(kind: 'InstitutionGuardian'), _conversation(id: 'x', reviewOnly: true, guardian: 'Başka Veli')]))
      ..respondJson('$talks/$_talk', _talkDetail(kind: 'InstitutionGuardian'))
      ..respondJson('$base/students', [{'id': 's-1', 'displayName': 'Ali Can', 'isActive': true}, {'id': 's-2', 'displayName': 'Eski Öğrenci', 'isActive': false}])
      ..respondJson('$base/students/s-1/message-targets', [
        {'guardianId': 'v-1', 'name': 'Ayşe Can', 'relationship': 'Mother', 'hasAccount': true, 'asTeacher': true, 'asInstitution': true},
        {'guardianId': 'v-2', 'name': 'Can Can', 'relationship': 'Father', 'hasAccount': false, 'asTeacher': true, 'asInstitution': true}]);
    await tester.tap(_tab('Mesajlar'));
    await tester.pumpAndSettle();
    expect(find.text('Başka Veli'), findsNothing);
    await tester.tap(find.text('Yeni mesaj'));
    await tester.pumpAndSettle();
    expect(find.text('Eski Öğrenci'), findsNothing);
    await tester.tap(find.text('Ali Can').last);
    await tester.pumpAndSettle();
    expect(find.text('Can Can (babası): maxkampüs hesabı yok, mesaj yazılamaz.'), findsOneWidget);
    await tester.enterText(find.byType(TextField), 'Merhaba');
    await tester.pump();
    await tester.ensureVisible(find.text('Gönder'));
    await tester.tap(find.text('Gönder'));
    await tester.pumpAndSettle();
    expect(find.text('Kimin adına yazacağınızı seçin.'), findsOneWidget);
    await tester.tap(find.text('Kurum adına').last);
    await tester.pump();
    await tester.ensureVisible(find.text('Gönder'));
    await tester.tap(find.text('Gönder'));
    await tester.pumpAndSettle();
    final sent = server.requests.lastWhere((r) => r.method == 'POST' && r.path == talks).data as Map;
    expect(sent, allOf(containsPair('kind', 2), containsPair('guardianId', 'v-1'), containsPair('studentId', 's-1'), containsPair('body', 'Merhaba')));
    expect(find.byType(ThreadScreen), findsOneWidget);
  });

  testWidgets('a notice opens the right institution, and Back leads to its tabs', (tester) async {
    const a = '11111111-1111-4111-8111-111111111111', b = '22222222-2222-4222-8222-222222222222', lesson = '33333333-3333-4333-8333-333333333333';
    final server = await _open(tester, workspaces: [{..._teacher, 'id': a, 'name': 'Birinci'}, {..._teacher, 'id': b, 'name': 'İkinci'}]);
    for (final w in [a, b]) {
      server
        ..respondJson('${LessonApi.base(w)}/lessons', [{..._lesson(), 'id': lesson}])
        ..respondJson('${LessonApi.base(w)}/overview', {'lessonsWaitingForAttendance': <dynamic>[]})
        ..respondJson(_talks(w), w == b ? [_conversation()] : <dynamic>[]);
    }
    server.respondJson('${_talks(b)}/$_talk', _talkDetail());
    final container = ProviderScope.containerOf(tester.element(find.byType(MaxkampusApp)));
    container.read(pushProvider).open({'type': messageType, 'id': _talk});
    await tester.pumpAndSettle();
    expect(find.text('Yarın gelemiyoruz.'), findsOneWidget);
    expect(container.read(viewProvider).workspace!.id, b);
    await tester.tap(find.byType(BackButton));
    await tester.pumpAndSettle();
    expect(find.text('İkinci'), findsOneWidget);
    container.read(pushProvider).open({'type': attendanceType, 'id': '$a/$lesson/2026-12-23'});
    await tester.pumpAndSettle();
    expect(container.read(viewProvider).workspace!.id, a);
    expect(find.text('Ders'), findsOneWidget);
    expect(server.requests.last.path, '${LessonApi.base(a)}/lessons');
    // An institution the teacher left opens nothing.
    container.read(pushProvider).open({'type': attendanceType, 'id': '$lesson/$lesson/2026-12-23'});
    await tester.pumpAndSettle();
    expect(container.read(viewProvider).workspace!.id, a);
  });

  testWidgets('the staff message pages fit a small phone with large text and meet the guidelines', (tester) async {
    final server = await _open(tester, size: const Size(360, 640), textScale: 2);
    server
      ..respondJson(_talks('w-1'), [_conversation(unread: true)])
      ..respondJson('${LessonApi.base('w-1')}/students', [{'id': 's-1', 'displayName': 'Ali Can', 'isActive': true}])
      ..respondJson('${LessonApi.base('w-1')}/students/s-1/message-targets', [{'guardianId': 'v-1', 'name': 'Ayşe Can', 'relationship': 'Mother', 'hasAccount': true, 'asTeacher': true, 'asInstitution': false}]);
    final handle = tester.ensureSemantics();
    Future<void> check() async {
      expect(tester.takeException(), isNull);
      await expectLater(tester, meetsGuideline(androidTapTargetGuideline));
      await expectLater(tester, meetsGuideline(textContrastGuideline));
    }
    await tester.tap(_tab('Mesajlar'));
    await tester.pumpAndSettle();
    await check();
    await tester.tap(find.text('Yeni mesaj'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Ali Can').last);
    await tester.pumpAndSettle();
    expect(find.text('Ayşe Can (annesi)'), findsOneWidget);
    await check();
    handle.dispose();
  });

  testWidgets('a teacher sees their own pay only where the institution shows it', (tester) async {
    await _open(tester);
    await tester.tap(_tab('Ben'));
    await tester.pumpAndSettle();
    expect(find.text('Hakedişim'), findsNothing);
    ProviderScope.containerOf(tester.element(find.byType(MaxkampusApp))).read(routerProvider).go('/hakedis');
    await tester.pumpAndSettle();
    expect(find.byType(PayScreen), findsNothing);
    // The setting is the teacher's page, not the owner's.
    expect(Workspace.list([{..._owner, 'teachersSeePay': true}]).single.seesPay, isFalse);
  });

  testWidgets('the pay page shows the month, how it was worked out, and fits large text', (tester) async {
    final server = await _open(tester, workspaces: [{..._teacher, 'teachersSeePay': true}], size: const Size(360, 640), textScale: 2);
    final path = '${LessonApi.base('w-1')}/me/pay';
    var shown = true;
    dynamic month;
    server.on(path, (o) { month = o.queryParameters['month']; return !shown ? FakeAdapter.jsonResponse(<String, dynamic>{}, status: 404) : FakeAdapter.jsonResponse({'month': o.queryParameters['month'], 'statement': {
      'earned': 3200, 'paid': 1000, 'remaining': 2200, 'lines': [{'kind': 'PerLesson', 'rate': 400, 'quantity': 8, 'amount': 3200}],
      'lessons': [{'startsAt': '2026-12-22T10:00:00Z', 'minutes': 60, 'courseName': 'Matematik', 'groupName': '8-A'}],
      'payments': [{'id': 'p-1', 'amount': 1000, 'paidOn': '2026-12-15'}]}}); });
    final handle = tester.ensureSemantics();
    await tester.tap(_tab('Ben'));
    await tester.pumpAndSettle();
    await tester.ensureVisible(find.text('Hakedişim'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Hakedişim'));
    await tester.pumpAndSettle();
    expect(find.text('2.200,00 ₺'), findsOneWidget);
    expect(month, dateOnly(today()).substring(0, 7));
    expect(tester.widget<IconButton>(find.ancestor(of: find.byIcon(Icons.chevron_right_rounded).last, matching: find.byType(IconButton)).last).onPressed, isNull);
    expect(tester.takeException(), isNull);
    await expectLater(tester, meetsGuideline(androidTapTargetGuideline));
    await expectLater(tester, meetsGuideline(textContrastGuideline));
    await tester.scrollUntilVisible(find.text('8 ders × 400,00 ₺'), 100, scrollable: find.byType(Scrollable).last);
    await tester.scrollUntilVisible(find.textContaining('15 Aralık 2026'), 100, scrollable: find.byType(Scrollable).last);
    await tester.scrollUntilVisible(find.textContaining('Matematik, 8-A'), 100, scrollable: find.byType(Scrollable).last);
    // Switched off meanwhile: the page says so instead of an empty month.
    shown = false;
    await tester.tap(find.byTooltip('Önceki ay'));
    await tester.pumpAndSettle();
    final now = today();
    expect(month, dateOnly(DateTime.utc(now.year, now.month - 1)).substring(0, 7));
    expect(find.textContaining('öğretmenlere göstermiyor'), findsOneWidget);
    handle.dispose();
  });

  test('pay lines say how the amount was worked out', () {
    String line(String kind, num rate, num quantity) => PayLine({'kind': kind, 'rate': rate, 'quantity': quantity, 'amount': 0}).text(DateTime.utc(2026, 12));
    expect(line('PerHour', 500, 7.5), '7,5 saat × 500,00 ₺');
    expect(line('Percent', 40, 1000), 'Alınan 1.000,00 ₺ × %40');
    expect(line('Monthly', 20000, 31), 'Sabit aylık 20.000,00 ₺');
    expect(line('Monthly', 20000, 10), 'Sabit aylık 20.000,00 ₺, 31 günün 10 günü');
  });
}
