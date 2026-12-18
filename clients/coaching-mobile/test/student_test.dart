import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:coaching_mobile/app/router.dart';
import 'package:coaching_mobile/core/api.dart';
import 'package:coaching_mobile/core/cache.dart';
import 'package:coaching_mobile/core/dates.dart';
import 'package:coaching_mobile/core/files.dart';
import 'package:coaching_mobile/core/json.dart';
import 'package:coaching_mobile/core/session.dart';
import 'package:coaching_mobile/core/update.dart';
import 'package:coaching_mobile/features/assignments/assignment_api.dart';
import 'package:coaching_mobile/features/exams/exam_api.dart';
import 'package:coaching_mobile/main.dart';
import 'package:coaching_mobile/ui/widgets.dart';
import 'package:cookie_jar/cookie_jar.dart';
import 'package:crypto/crypto.dart';
import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';

import 'session_test.dart' show FakeAdapter, RecordedRequest, makeJwt;

const _refresh = '/api/auth/refresh-token', _todayPath = '/api/coaching/students/me/today';
const _plans = '/api/coaching/study-planning/plans', _permission = '/api/coaching/study-planning/permission';
const _task = '$_plans/plan-1/tasks/t-1';
const _work = '/api/assignments/a-1', _files = '$_work/students/s-1/attachments';
const _goal = '/api/coaching/study-planning/primary-goal', _target = '/api/coaching/study-planning/goals/g-1/target';
const _sessions = '/api/sessions/student/s-1';

/// Keeps answers in memory: real files do not work inside a widget test.
class _MemoryCache extends ResponseCache {
  final saved = <String, ({dynamic data, DateTime savedAt})>{};
  @override
  Future<void> write(String userId, String key, dynamic json) async => saved['$userId|$key'] = (data: jsonDecode(jsonEncode(json)), savedAt: DateTime.now().toUtc());
  @override
  Future<({dynamic data, DateTime savedAt})?> read(String userId, String key) async => saved['$userId|$key'];
  @override
  Future<void> clear() async { generation++; saved.clear(); }
}

class _Picker extends WorkPicker {
  _Picker(this.next);
  List<PickedWork> next;
  @override
  Future<List<PickedWork>> camera() async => next;
  @override
  Future<List<PickedWork>> lost() async => const [];
}

class _Env {
  _Env({String role = 'Student'}) {
    api = Api(dio: Dio(BaseOptions(baseUrl: 'https://maxkoc.com'))..httpClientAdapter = server, cookies: cookies, appToken: () async => null);
    server.respondJson(_refresh, {'accessToken': makeJwt({'sub': 's-1', 'given_name': 'Ali', 'family_name': 'Kaya', 'email': 'ali@example.com', 'role': role})});
    server
      ..respondJson(_todayPath, _todayJson)
      ..respondJson(_plans, {'success': true, 'data': {'items': [{'id': 'plan-1', 'version': 7, 'title': 'Plan', 'status': 'Active'}], 'totalCount': 1}})
      ..respondJson('$_plans/plan-1', _planJson())
      ..respondJson(_permission, {'data': {'hasTeacher': false, 'allowedByTeacher': true, 'studentMayPlan': true}})
      ..respondJson(_sessions.replaceFirst('/sessions/', '/assignments/'), _assignmentList)
      ..respondJson(_work, _assignmentJson())
      ..respondJson(ExamApi.profilesPath, _profiles)
      ..respondJson(ExamApi.overviewPath, _overview)
      ..respondJson('${ExamApi.ownPath}/e-1', _ownExam)
      ..respondJson(_goal, {'data': {'goalId': 'g-1', 'version': 4}})
      ..respondJson(_target, _targetJson)
      ..respondJson(_sessions, _sessionList);
  }
  final server = FakeAdapter();
  final cookies = CookieJar();
  final cache = _MemoryCache();
  final picker = _Picker(const []);
  late final Api api;

  List<RecordedRequest> sent(String method, String path) => [for (final r in server.requests) if (r.method == method && r.path == path) r];
  Map<String, dynamic> body(String method, String path) => Map<String, dynamic>.from(sent(method, path).last.data! as Map);
}

Map<String, dynamic> _study(String id, String title, {int? minutes = 40}) =>
    {'kind': 'study', 'recordId': id, 'title': title, 'date': dateOnly(today()), 'startMinute': 960, 'minutes': minutes, 'planId': 'plan-1', 'lessonName': 'Matematik'};

final _todayJson = {
  'today': dateOnly(today()), 'timeZoneId': 'Europe/Istanbul', 'nextStep': {'item': _study('t-1', 'Üslü sayılar'), 'overdue': false},
  'items': [_study('t-2', 'Paragraf çöz')], 'overdue': [{'kind': 'assignment', 'recordId': 'a-1', 'title': 'Geciken ödev', 'date': dateOnly(today().subtract(const Duration(days: 1)))}],
  'todayCount': 1, 'overdueCount': 1, 'upcomingCount': 2, 'exam': {'name': 'LGS', 'date': '2027-06-06', 'daysLeft': 171, 'source': 'Estimated'},
  'streak': {'currentStreak': 3, 'longestStreak': 5, 'activeToday': true}, 'week': {'weekStart': '2026-12-14', 'planned': 10, 'completed': 4},
  'weeklyReview': {'needed': false}, 'hasActivePlan': true,
};

Map<String, dynamic> _planJson({int version = 7, Map<String, dynamic> task = const {}, String title = 'Üslü sayılar'}) => {'data': {
      'id': 'plan-1', 'version': version, 'title': 'Plan', 'status': 'Active', 'tasks': [
        {'id': 't-1', 'plannedDate': dateOnly(today()), 'title': title, 'plannedMinutes': 40, 'isPinned': false, 'isCompleted': false, 'planKind': 'Review', 'lessonName': 'Matematik', ...task},
        {'id': 't-9', 'plannedDate': dateOnly(weekStartOf(today()).add(const Duration(days: 7 + 3))), 'title': 'Gelecek haftanın işi', 'plannedMinutes': 30, 'isPinned': false, 'isCompleted': false},
      ]}};

String _inDays(int days) => DateTime.now().toUtc().add(Duration(days: days)).toIso8601String();

final _assignmentList = {'items': [
  {'id': 'a-1', 'title': 'Kesirler testi', 'subject': 'Matematik', 'dueDate': _inDays(3), 'status': 'Assigned', 'isOverdue': false, 'assignmentStatus': 'Active'},
  {'id': 'a-2', 'title': 'Okuma', 'dueDate': _inDays(-2), 'status': 'Assigned', 'isOverdue': true, 'assignmentStatus': 'Active'},
], 'pageNumber': 1, 'pageSize': 25, 'totalCount': 2, 'totalPages': 1};

Map<String, dynamic> _assignmentJson({Map<String, dynamic> own = const {}, int due = 3}) => {
      'id': 'a-1', 'title': 'Kesirler testi', 'description': 'Sayfa 12’deki soruları çöz.', 'subject': 'Matematik', 'source': 'Book', 'bookTitle': 'Soru bankası', 'bookStartPage': 12, 'bookEndPage': 14,
      'dueDate': _inDays(due), 'maxScore': 100, 'status': 'Active', 'instructionAttachments': [{'id': 'i-1', 'originalFileName': 'kesirler.pdf', 'contentType': 'application/pdf', 'sizeBytes': 2048, 'status': 'Clean'}],
      'assignedStudents': [{'studentId': 'S-1', 'status': 'Assigned', 'attachments': <dynamic>[], ...own}],
    };

final _profiles = [
  {'code': 'LGS', 'name': 'LGS', 'wrongAnswerDivisor': 3, 'sections': [{'code': 'TR', 'name': 'Türkçe', 'questionCount': 20}, {'code': 'MAT', 'name': 'Matematik', 'questionCount': 20}]},
  {'code': 'TYT', 'name': 'TYT', 'wrongAnswerDivisor': 4, 'sections': [{'code': 'TR', 'name': 'Türkçe', 'questionCount': 40}]},
];

final _overview = {
  'exams': [
    {'examId': 'e-1', 'source': 'Student', 'title': 'LGS denemesi', 'examDate': '2026-12-12T00:00:00Z', 'examType': 'LGS', 'examCode': 'LGS', 'examName': 'LGS', 'net': 26.67, 'maxScore': 500, 'sections': <dynamic>[]},
    {'examId': 'e-2', 'source': 'Institution', 'title': 'Kurum denemesi', 'examDate': '2026-12-01T00:00:00Z', 'examType': 'LGS', 'examCode': 'LGS', 'examName': 'LGS', 'net': 22, 'maxScore': 500, 'rank': 3, 'participants': 40,
      'sections': [{'sectionCode': 'TR', 'name': 'Türkçe', 'questionCount': 20, 'correct': 12, 'wrong': 3, 'empty': 5, 'net': 11}]},
  ],
  'trends': [{'examCode': 'LGS', 'examName': 'LGS', 'maxNet': 40, 'points': [{'examDate': '2026-12-12T00:00:00Z', 'net': 26.67}, {'examDate': '2026-12-01T00:00:00Z', 'net': 22}]}], 'subjects': <dynamic>[],
};

final _ownExam = {'data': {'id': 'e-1', 'version': 5, 'title': 'LGS denemesi', 'examType': 'LGS', 'examDate': '2026-12-12', 'score': null, 'maxScore': 500, 'correctAnswers': 28, 'wrongAnswers': 4, 'emptyAnswers': 8, 'lessons': <dynamic>[],
  'practiceExam': {'examCode': 'LGS', 'sections': [{'sectionCode': 'TR', 'correct': 15, 'wrong': 1, 'empty': 4}, {'sectionCode': 'MAT', 'correct': 13, 'wrong': 3, 'empty': 4}]}}};

final _targetJson = {'data': {'goalId': 'g-1', 'version': 4, 'canEdit': true, 'catalogTarget': {'name': 'Fen Lisesi', 'detail': 'Ankara, Çankaya', 'isActive': true},
  'netTargets': [{'examCode': 'LGS', 'targetNet': 35.5}], 'examMismatch': false}};

final _sessionList = {'items': [
  {'id': 'm-1', 'startTime': _inDays(2), 'durationMinutes': 45, 'subject': 'Haftalık görüşme', 'status': 'Scheduled', 'meetingLink': 'https://meet.example.com/abc'},
  {'id': 'm-2', 'startTime': _inDays(-5), 'durationMinutes': 45, 'status': 'Completed', 'attendanceStatus': 'Present', 'sharedNotes': 'Güzel gidiyorsun.', 'meetingLink': 'https://meet.example.com/eski'},
  {'id': 'm-3', 'startTime': _inDays(1), 'durationMinutes': 45, 'subject': 'İptal olan', 'status': 'Cancelled', 'meetingLink': 'https://meet.example.com/iptal'},
], 'totalPages': 1};

final _jpeg = Uint8List.fromList([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4]);

Future<void> _open(WidgetTester tester, _Env env, {String? path, Size size = const Size(412, 915), double textScale = 1, ThemeMode? theme, String? account}) async {
  tester.view.physicalSize = size;
  tester.view.devicePixelRatio = 1;
  tester.platformDispatcher.textScaleFactorTestValue = textScale;
  addTearDown(() { tester.view.reset(); tester.platformDispatcher.clearTextScaleFactorTestValue(); });
  FlutterSecureStorage.setMockInitialValues({'theme': ?theme?.name, 'account': ?account});
  await env.cookies.saveFromResponse(Uri.parse('https://maxkoc.com$_refresh'), [Cookie('eduplatform_refresh', 'r-1')..path = '/']);
  await tester.pumpWidget(ProviderScope(overrides: [
    apiProvider.overrideWithValue(env.api), cacheProvider.overrideWithValue(env.cache), workPickerProvider.overrideWithValue(env.picker),
    updateRequiredProvider.overrideWith((ref) async => false),
  ], child: const MaxkocApp()));
  await tester.pumpAndSettle();
  if (path != null) {
    ProviderScope.containerOf(tester.element(find.byType(MaxkocApp))).read(routerProvider).push(path);
    await tester.pumpAndSettle();
  }
}

Future<void> _tap(WidgetTester tester, Finder finder) async {
  if (finder.evaluate().isEmpty) await tester.scrollUntilVisible(finder, 200, scrollable: find.byType(Scrollable).last);
  await tester.ensureVisible(finder.first);
  await tester.pumpAndSettle();
  await tester.tap(finder.first);
  await tester.pumpAndSettle();
}

Finder _field(String label) => find.widgetWithText(TextField, label);

void main() {
  group('Bugün ve Plan', () {
    testWidgets('An overdue next step is not listed again under the overdue tasks', (tester) async {
      final env = _Env();
      Map<String, dynamic> late(String id, String title) =>
          {..._study(id, title), 'date': dateOnly(today().subtract(const Duration(days: 3)))};
      env.server.respondJson(_todayPath, {..._todayJson,
        'nextStep': {'item': late('t-5', 'Kesirler tekrarı'), 'overdue': true},
        'items': [_study('t-2', 'Paragraf çöz')], 'overdue': [late('t-5', 'Kesirler tekrarı'), late('t-6', 'Çarpanlar')], 'overdueCount': 2});
      await _open(tester, env);
      await tester.scrollUntilVisible(find.text('Çarpanlar'), 200, scrollable: find.byType(Scrollable).first);
      expect(find.text('Kesirler tekrarı'), findsOneWidget);
      expect(find.text('Diğer gecikenler (1)'), findsOneWidget);
      expect(find.textContaining('Gecikenler ('), findsNothing);
    });

    testWidgets('Today shows the day and opens the task', (tester) async {
      final env = _Env();
      await _open(tester, env);
      expect(find.text('Üslü sayılar'), findsOneWidget);
      expect(find.text('Paragraf çöz'), findsOneWidget);
      expect(find.text('Bu hafta: 4 / 10 görev'), findsOneWidget);
      expect(find.text('Sınavına 171 gün, tahmini tarih'), findsOneWidget);
      await _tap(tester, find.text('Üslü sayılar'));
      expect(find.text('Görev detayı'), findsOneWidget);
      expect(find.text('Tekrar'), findsOneWidget);
    });

    testWidgets('completing sends the version; undo restores the earlier partial values', (tester) async {
      final env = _Env();
      env.server
        ..respondJson('$_plans/plan-1', _planJson(task: {'actualMinutes': 15, 'actualQuestions': 10, 'remainingMinutes': 25}))
        ..respondJson('$_task/completion', _planJson(version: 8, task: {'isCompleted': true, 'completedAt': DateTime.now().toUtc().toIso8601String(), 'actualMinutes': 45}))
        ..respondJson('$_task/realization-corrections', _planJson(version: 9));
      await _open(tester, env, path: '/plan/gorev?plan=plan-1&task=t-1');
      await tester.enterText(_field('Çalıştığın süre (dakika)'), '45');
      await _tap(tester, find.widgetWithText(FilledButton, 'Tamamladım'));
      expect(env.body('PUT', '$_task/completion'), {'expectedVersion': 7, 'actualMinutes': 45, 'actualQuestions': 10});
      await _tap(tester, find.widgetWithText(SnackBarAction, 'Geri al'));
      final undo = env.body('POST', '$_task/realization-corrections');
      expect(undo, containsPair('expectedVersion', 8));
      expect(undo, containsPair('actualMinutes', 15));
      expect(undo, containsPair('actualQuestions', 10));
      expect(undo, containsPair('remainingMinutes', 25));
      expect(undo, containsPair('isCompleted', false));
    });

    testWidgets('a changed plan is loaded again and nothing is sent twice', (tester) async {
      final env = _Env();
      env.server.respondJson('$_task/completion', {'code': 'StudyPlanning.Conflict', 'message': 'Plan güncellenmiş.'}, status: 409);
      await _open(tester, env, path: '/plan/gorev?plan=plan-1&task=t-1');
      env.server.respondJson('$_plans/plan-1', _planJson(version: 12, title: 'Yeni başlık'));
      await _tap(tester, find.widgetWithText(FilledButton, 'Tamamladım'));
      expect(find.text('Plan değişmiş. Güncel hali yüklendi, tekrar dene.'), findsOneWidget);
      expect(find.text('Yeni başlık'), findsOneWidget);
      expect(env.sent('PUT', '$_task/completion'), hasLength(1));
    });

    testWidgets('skip is hidden when the teacher plans', (tester) async {
      final env = _Env();
      await _open(tester, env, path: '/plan/gorev?plan=plan-1&task=t-1');
      expect(find.text('Atla'), findsOneWidget);
      final other = _Env();
      other.server.respondJson(_permission, {'data': {'hasTeacher': true, 'allowedByTeacher': false, 'studentMayPlan': false}});
      await tester.pumpWidget(const SizedBox());
      await _open(tester, other, path: '/plan/gorev?plan=plan-1&task=t-1');
      expect(find.text('Görev detayı'), findsOneWidget);
      expect(find.text('Atla'), findsNothing);
    });

    testWidgets('the plan moves between weeks and days', (tester) async {
      await _open(tester, _Env());
      await _tap(tester, find.descendant(of: find.byType(NavigationBar), matching: find.text('Plan')));
      expect(find.text('Üslü sayılar'), findsOneWidget);
      await _tap(tester, find.byTooltip('Sonraki hafta'));
      await _tap(tester, find.text('Per'));
      expect(find.text('Gelecek haftanın işi'), findsOneWidget);
      await _tap(tester, find.widgetWithText(TextButton, 'Bugün'));
      expect(find.text('Üslü sayılar'), findsOneWidget);
    });
  });

  group('İnternetsiz', () {
    final account = jsonEncode({'id': 's-1', 'firstName': 'Ali', 'lastName': 'Kaya', 'email': 'ali@example.com', 'role': 'student'});

    testWidgets('a cold start shows the saved day and refuses changes; it recovers with one renewal', (tester) async {
      final env = _Env();
      await env.cache.write('s-1', 'today', _todayJson);
      await env.cache.write('s-1', 'plan', _planJson());
      env.server.failConnection(_refresh);
      await _open(tester, env, account: account);
      expect(find.byType(OfflineNote), findsOneWidget);
      expect(find.text('Üslü sayılar'), findsOneWidget);
      await _tap(tester, find.text('Üslü sayılar'));
      expect(tester.widget<FilledButton>(find.widgetWithText(FilledButton, 'Tamamladım')).onPressed, isNull);
      await tester.binding.handlePopRoute();
      await tester.pumpAndSettle();

      env.server.respondJson(_refresh, {'accessToken': makeJwt({'sub': 's-1', 'role': 'Student'})});
      final before = env.sent('POST', _refresh).length;
      await tester.drag(find.text('Üslü sayılar'), const Offset(0, 300));
      await tester.pumpAndSettle();
      await tester.fling(find.text('Üslü sayılar'), const Offset(0, 400), 1000);
      await tester.pumpAndSettle();
      expect(find.byType(OfflineNote), findsNothing);
      expect(env.sent('POST', _refresh).length, before + 1);
      expect(env.sent('GET', _todayPath).last.headers['Authorization'], startsWith('Bearer '));
    });

    testWidgets('without a saved account it stays on the connection screen', (tester) async {
      final env = _Env();
      env.server.failConnection(_refresh);
      await _open(tester, env);
      expect(find.byType(NavigationBar), findsNothing);
      expect(find.text('Tekrar dene'), findsOneWidget);
    });
  });

  group('Çıkış', () {
    test('a renewal that ends after the sign-out does not bring the user back', () async {
      TestWidgetsFlutterBinding.ensureInitialized();
      FlutterSecureStorage.setMockInitialValues({});
      final env = _Env();
      await env.cookies.saveFromResponse(Uri.parse('https://maxkoc.com$_refresh'), [Cookie('eduplatform_refresh', 'r-1')..path = '/']);
      final session = SessionController(env.api, onForget: env.cache.clear);
      await session.start();
      expect(session.state.status, SessionStatus.signedIn);
      final answer = Completer<void>();
      env.server
        ..respondJson('/api/auth/revoke-token', {'ok': true})
        ..on(_refresh, (_) async {
          await answer.future;
          return FakeAdapter.jsonResponse({'accessToken': makeJwt({'sub': 's-1', 'role': 'Student'})}, setCookies: ['eduplatform_refresh=r-2; Path=/; HttpOnly']);
        });
      final renewing = env.api.renew();
      final leaving = session.signOut();
      expect(env.api.token, isNull);
      answer.complete();
      await Future.wait([renewing, leaving]);
      expect(session.state.status, SessionStatus.signedOut);
      expect(env.api.token, isNull);
      expect(await env.api.hasSession(), isFalse);
      expect(env.sent('POST', '/api/auth/revoke-token').single.headers['cookie'], contains('r-2'));
    });

    test('an answer that arrives after the sign-out is not saved', () async {
      final cache = _MemoryCache();
      await loadCached<dynamic>(cache, 's-1', 'today', () async { await cache.clear(); return {'a': 1}; }, (x) => x);
      expect(cache.saved, isEmpty);
    });
  });

  group('Ödevler', () {
    testWidgets('the list shows states in words', (tester) async {
      await _open(tester, _Env());
      await _tap(tester, find.descendant(of: find.byType(NavigationBar), matching: find.text('Ödevler')));
      expect(find.text('3 gün kaldı'), findsOneWidget);
      expect(find.text('Gecikti'), findsOneWidget);
    });

    testWidgets('a photo is sent as it is with its hash, then the assignment is handed in', (tester) async {
      final env = _Env()..picker.next = [PickedWork('IMG.HEIC', _jpeg, fromCamera: true)];
      env.server
        ..respondJson(_files, {'attachmentId': 'f-1'}, status: 201)
        ..respondJson('$_files/f-1/content', {'status': 'Clean'})
        ..respondJson('$_work/submit', {'ok': true});
      await _open(tester, env, path: '/odevler/a-1');
      expect(find.text('Soru bankası, sayfa 12–14'), findsOneWidget);
      await _tap(tester, find.text('Fotoğraf çek'));
      expect(env.body('POST', _files), {'assignmentId': 'a-1', 'studentId': 's-1', 'fileName': 'odev-1.jpg', 'contentType': 'image/jpeg', 'sizeBytes': 8, 'sha256': '${sha256.convert(_jpeg)}'});
      final put = env.sent('PUT', '$_files/f-1/content').single;
      expect(put.data, _jpeg);
      expect(put.headers['content-type'], 'image/jpeg');
      expect(put.headers['X-Content-SHA256'], '${sha256.convert(_jpeg)}');
      expect(find.text('odev-1.jpg'), findsOneWidget);
      await tester.enterText(_field('Öğretmenine not (isteğe bağlı)'), ' Bitti ');
      await _tap(tester, find.text('Ödevi teslim et'));
      expect(env.body('POST', '$_work/submit'), {'assignmentId': 'a-1', 'studentId': 's-1', 'studentNote': 'Bitti'});
    });

    testWidgets('a failed upload blocks handing in and can be tried again with the same place', (tester) async {
      final env = _Env()..picker.next = [PickedWork('a.jpg', _jpeg, fromCamera: true)];
      env.server
        ..respondJson(_files, {'attachmentId': 'f-1'}, status: 201)
        ..failConnection('$_files/f-1/content', once: true)
        ..respondJson('$_files/f-1/content', {'status': 'Clean'});
      await _open(tester, env, path: '/odevler/a-1');
      await _tap(tester, find.text('Fotoğraf çek'));
      await _tap(tester, find.text('Ödevi teslim et'));
      expect(env.sent('POST', '$_work/submit'), isEmpty);
      expect(find.textContaining('Yüklenemeyen dosya var'), findsOneWidget);
      await _tap(tester, find.text('Tekrar dene'));
      expect(env.sent('POST', _files), hasLength(1));
      expect(env.sent('PUT', '$_files/f-1/content'), hasLength(2));
      expect(find.text('Tekrar dene'), findsNothing);
    });

    testWidgets('an empty hand-in asks first', (tester) async {
      final env = _Env();
      await _open(tester, env, path: '/odevler/a-1');
      await _tap(tester, find.text('Ödevi teslim et'));
      expect(find.text('Boş teslim edilsin mi?'), findsOneWidget);
      await _tap(tester, find.text('Vazgeç'));
      expect(env.sent('POST', '$_work/submit'), isEmpty);
    });

    testWidgets('a graded assignment shows the result and cannot be changed', (tester) async {
      final env = _Env();
      env.server.respondJson(_work, _assignmentJson(own: {'status': 'Graded', 'score': 85, 'teacherFeedback': 'Eline sağlık.', 'submittedAt': _inDays(-1)}));
      await _open(tester, env, path: '/odevler/a-1');
      expect(find.text('85/100'), findsOneWidget);
      expect(find.text('Eline sağlık.'), findsOneWidget);
      expect(find.text('Ödevi teslim et'), findsNothing);
      expect(find.text('Teslimi değiştir'), findsNothing);
    });

    testWidgets('a handed-in assignment is changed through its own step, with the note kept', (tester) async {
      final env = _Env();
      env.server.respondJson(_work, _assignmentJson(due: -1, own: {'status': 'Submitted', 'submittedAt': _inDays(-2), 'studentNote': 'İlk not'}));
      await _open(tester, env, path: '/odevler/a-1');
      expect(find.text('Ödevi teslim et'), findsNothing);
      await _tap(tester, find.text('Teslimi değiştir'));
      expect(find.text('İlk not'), findsOneWidget);
      expect(find.text('Son tarih geçti, yine de teslim edebilirsin.'), findsOneWidget);
    });

    testWidgets('leaving with an unsent note asks first', (tester) async {
      await _open(tester, _Env(), path: '/odevler/a-1');
      await tester.enterText(_field('Öğretmenine not (isteğe bağlı)'), 'Yarım');
      await tester.pump();
      await tester.binding.handlePopRoute();
      await tester.pumpAndSettle();
      expect(find.text('Teslim etmeden çıkılsın mı?'), findsOneWidget);
      await _tap(tester, find.text('Çık'));
      expect(find.text('Ödevi teslim et'), findsNothing);
      expect(find.byType(NavigationBar), findsOneWidget);
    });

    test('file rules', () {
      expect(() => ReadyFile.from(PickedWork('a.heic', Uint8List.fromList([1, 2, 3])), 1), throwsA(isA<ApiError>().having((e) => e.message, 'message', contains('eklenemez'))));
      expect(() => ReadyFile.from(PickedWork('a.jpg', Uint8List.fromList([1, 2, 3])), 1), throwsA(isA<ApiError>()));
      expect(() => ReadyFile.from(PickedWork('a.pdf', Uint8List(maxFileBytes + 1)), 1), throwsA(isA<ApiError>().having((e) => e.message, 'message', contains('10 MB'))));
      expect(ReadyFile.from(PickedWork('C:\\x\\Ödev.PDF', Uint8List(3)), 1).name, 'Ödev.pdf');
      expect(limitProblem(count: 10, totalBytes: 0, bytes: 1), contains('10 dosya'));
      expect(limitProblem(count: 1, totalBytes: maxTotalBytes, bytes: 1), contains('50 MB'));
      expect(limitProblem(count: 9, totalBytes: 0, bytes: maxFileBytes), isNull);
    });

    test('an English server sentence is never shown', () {
      expect(assignmentMessage(const ApiError('Student not assigned', status: 400)), 'İşlem tamamlanamadı. Biraz sonra tekrar dene.');
      expect(assignmentMessage(const ApiError('x', status: 503, code: 'Attachment.ScannerUnavailable')), contains('Dosya kontrolü'));
    });
  });

  group('Denemeler', () {
    test('net is calculated as on the server', () {
      expect(netOf(30, 5, 4), 28.75);
      expect(netOf(15, 1, 3), 14.67);
      expect(netOf(0, 1, 3), -0.33);
      expect(netOf(0, 2, 3), -0.67);
      expect(netOf(50, 20, 0), 50);
      expect(decimal(14.67), '14,67');
      expect(decimal(62.5), '62,5');
      expect(decimal(100), '100');
      expect(parseDecimal('412,55'), 412.55);
    });

    testWidgets('the list shows own and institution results and the trend', (tester) async {
      final env = _Env();
      await _open(tester, env, path: '/denemeler');
      expect(find.text('26,67 net'), findsOneWidget);
      expect(find.text('40 kişide 3.'), findsOneWidget);
      expect(find.text('1 Aralık: 22 net'), findsOneWidget);
      await _tap(tester, find.text('Kurum denemesi'));
      expect(find.text('12 doğru, 3 yanlış, 5 boş'), findsOneWidget);
      expect(env.sent('GET', '${ExamApi.ownPath}/e-2'), isEmpty);
    });

    testWidgets('a new result is sent once even when the answer is lost', (tester) async {
      final env = _Env();
      env.server..failConnection(ExamApi.ownPath, once: true)..respondJson(ExamApi.ownPath, {'data': {'id': 'e-9', 'version': 1}});
      await _open(tester, env, path: '/denemeler/yeni');
      await _tap(tester, find.text('Sınav'));
      await _tap(tester, find.text('LGS').last);
      expect(find.text('LGS denemesi'), findsOneWidget);
      await tester.enterText(_field('Doğru').at(0), '15');
      await tester.enterText(_field('Yanlış').at(0), '6');
      await tester.pumpAndSettle();
      expect(find.text('Toplam 20 soruyu geçiyor.'), findsOneWidget);
      await _tap(tester, find.text('Kaydet'));
      expect(env.sent('POST', ExamApi.ownPath), isEmpty);
      await tester.enterText(_field('Yanlış').at(0), '1');
      await tester.enterText(_field('Doğru').at(1), '10');
      await tester.enterText(_field('Puan (isteğe bağlı)'), '412,55');
      await tester.pumpAndSettle();
      expect(find.text('Toplam: 24,67 net'), findsOneWidget);
      await _tap(tester, find.text('Kaydet'));
      await _tap(tester, find.text('Kaydet'));
      final posts = env.sent('POST', ExamApi.ownPath);
      expect(posts, hasLength(2));
      expect(posts[0].headers['Idempotency-Key'], isNotEmpty);
      expect(posts[1].headers['Idempotency-Key'], posts[0].headers['Idempotency-Key']);
      expect(env.body('POST', ExamApi.ownPath), {
        'title': 'LGS denemesi', 'examType': 'LGS', 'examDate': dateOnly(today()), 'score': 412.55, 'maxScore': 500, 'correctAnswers': 25, 'wrongAnswers': 1, 'emptyAnswers': 14, 'lessons': <dynamic>[],
        'practiceExam': {'examCode': 'LGS', 'sections': [{'sectionCode': 'TR', 'correct': 15, 'wrong': 1, 'empty': 4}, {'sectionCode': 'MAT', 'correct': 10, 'wrong': 0, 'empty': 10}]},
      });
    });

    testWidgets('editing and deleting send the version', (tester) async {
      final env = _Env();
      env.server.respondJson('${ExamApi.ownPath}/e-1?expectedVersion=5', null);
      await _open(tester, env, path: '/denemeler/e-1');
      await tester.enterText(_field('Doğru').at(0), '16');
      await _tap(tester, find.text('Kaydet'));
      final body = env.body('PUT', '${ExamApi.ownPath}/e-1');
      expect(body['expectedVersion'], 5);
      expect((body['exam'] as Map)['correctAnswers'], 29);
      await tester.pumpWidget(const SizedBox());
      await _open(tester, env, path: '/denemeler/e-1');
      await _tap(tester, find.text('Sonucu sil'));
      await _tap(tester, find.text('Sil'));
      expect(env.sent('DELETE', '${ExamApi.ownPath}/e-1?expectedVersion=5'), hasLength(1));
    });

    testWidgets('a result entered by lesson on the web is read only', (tester) async {
      final env = _Env();
      env.server.respondJson('${ExamApi.ownPath}/e-1', {'data': {...(_ownExam['data']! as Map), 'practiceExam': null}});
      await _open(tester, env, path: '/denemeler/e-1');
      expect(find.textContaining('Web sitesinden düzenleyebilirsin.'), findsOneWidget);
      expect(find.text('Kaydet'), findsNothing);
    });
  });

  testWidgets('the goal shows the latest net; a new net target is saved', (tester) async {
    final env = _Env();
    env.server.respondJson('$_target/net', {'data': <String, dynamic>{}});
    await _open(tester, env, path: '/hedef');
    expect(find.text('Fen Lisesi'), findsOneWidget);
    expect(find.text('Hedef 35,5 net, son deneme 26,67 net'), findsOneWidget);
    await _tap(tester, find.text('Net hedefini değiştir'));
    await tester.enterText(_field('Hedef net'), '37,25');
    await _tap(tester, find.text('Kaydet'));
    expect(env.body('PUT', '$_target/net'), {'expectedVersion': 4, 'examCode': 'LGS', 'targetNet': 37.25});
  });

  testWidgets('a failing goal shows the error, not an empty goal', (tester) async {
    final env = _Env();
    env.server.respondJson(_target, {'message': 'x'}, status: 500);
    await _open(tester, env, path: '/hedef');
    expect(find.text('Yüklenemedi'), findsOneWidget);
    expect(find.textContaining('şu anda yanıt veremiyor'), findsOneWidget);
  });

  testWidgets('sessions: only a coming one can be joined; a note is saved', (tester) async {
    final env = _Env();
    env.server.respondJson('/api/sessions/m-1/student-note', null);
    await _open(tester, env, path: '/seanslar', size: const Size(412, 1600));
    expect(find.text('Görüşmeye katıl'), findsOneWidget);
    expect(find.text('Katıldın'), findsOneWidget);
    expect(find.text('Güzel gidiyorsun.'), findsOneWidget);
    expect(find.text('İptal edildi'), findsOneWidget);
    await _tap(tester, find.text('Not ekle'));
    await tester.enterText(_field('Notun'), 'Denemeyi konuşalım');
    await _tap(tester, find.text('Kaydet'));
    expect(env.body('PUT', '/api/sessions/m-1/student-note'), {'sessionId': 'm-1', 'studentId': 's-1', 'note': 'Denemeyi konuşalım'});
  });

  testWidgets('Ben leads to exams, goal and sessions', (tester) async {
    await _open(tester, _Env());
    await _tap(tester, find.descendant(of: find.byType(NavigationBar), matching: find.text('Ben')));
    await _tap(tester, find.text('Denemeler'));
    expect(find.text('Sonuç gir'), findsOneWidget);
  });

  test('a parent cannot open student pages', () {
    const parent = SessionState(SessionStatus.signedIn, account: Account(id: 'p', firstName: '', lastName: '', email: '', role: UserRole.parent));
    for (final path in ['/denemeler', '/denemeler/yeni', '/hedef', '/seanslar', '/odevler/a-1', '/plan/gorev']) {
      expect(redirectFor(parent, path), '/cocuklarim', reason: path);
    }
  });

  const pages = ['/plan/gorev?plan=plan-1&task=t-1', '/odevler/a-1', '/denemeler', '/denemeler/e-1', '/hedef', '/seanslar'];
  for (final theme in [ThemeMode.light, ThemeMode.dark]) {
    for (final path in <String?>[null, ...pages]) {
      testWidgets('${path ?? '/bugun'} fits a small phone with large text (${theme.name})', (tester) async {
        await _open(tester, _Env(), path: path, size: const Size(360, 640), textScale: 2, theme: theme);
        expect(tester.takeException(), isNull);
        for (var i = 0; i < 6; i++) {
          await tester.drag(find.byType(Scrollable).last, const Offset(0, -400), warnIfMissed: false);
          await tester.pumpAndSettle();
          expect(tester.takeException(), isNull);
        }
      });

      testWidgets('${path ?? '/bugun'} is readable and easy to tap (${theme.name})', (tester) async {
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
