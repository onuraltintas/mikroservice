import 'package:cookie_jar/cookie_jar.dart';
import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:maxkampus_mobile/core/api.dart';
import 'package:maxkampus_mobile/core/dates.dart';
import 'package:maxkampus_mobile/core/money_lock.dart';
import 'package:maxkampus_mobile/core/session.dart';
import 'package:maxkampus_mobile/core/update.dart';
import 'package:maxkampus_mobile/core/view.dart';
import 'package:maxkampus_mobile/features/finance/finance_api.dart';
import 'package:maxkampus_mobile/features/guardian/guardian_api.dart';
import 'package:maxkampus_mobile/features/staff/lesson_api.dart';
import 'package:maxkampus_mobile/main.dart';

import 'helpers.dart';

const _role = 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role';
final _w = LessonApi.base('w-1'), _f = FinanceApi.base('w-1');

class FakeLock implements PhoneLock {
  FakeLock({this.supported = true, this.answer = true});
  bool supported, answer;
  int asked = 0;
  @override
  Future<bool> available() async => supported;
  @override
  Future<bool> authenticate(String reason) async { asked++; return answer; }
}

Map<String, dynamic> _due(String id, String label, num remaining, String dueOn, {int late = 0}) => {'id': id, 'studentId': 's-1', 'studentName': 'Ali Can', 'courseName': 'Matematik',
  'label': label, 'amount': 1000, 'remaining': remaining, 'remainingAmount': remaining, 'dueOn': dueOn, 'overdueDays': late, 'reversalOfInstallmentId': null};

Future<FakeAdapter> _open(WidgetTester tester, FakeLock lock, {bool readOnly = false, Size size = const Size(412, 915), double textScale = 1}) async {
  tester.view.physicalSize = size;
  tester.view.devicePixelRatio = 1;
  tester.platformDispatcher.textScaleFactorTestValue = textScale;
  addTearDown(() { tester.view.reset(); tester.platformDispatcher.clearTextScaleFactorTestValue(); });
  FlutterSecureStorage.setMockInitialValues({});
  final server = FakeAdapter(), cookies = CookieJar(), now = DateTime.now().toUtc();
  final late = _due('i-1', 'Kasım taksiti', 1000.5, '2026-11-15', late: 38), next = _due('i-2', 'Aralık taksiti', 1000, '2026-12-15');
  server
    ..respondJson(Api.refreshPath, {'accessToken': makeJwt({'sub': 'u-1', 'given_name': 'Umut', 'family_name': 'Ak', 'email': 'umut@example.com', _role: 'CourseInstitutionOwner'})})
    ..respondJson(StaffController.path, [{'id': 'w-1', 'name': 'Umut Akademi', 'type': 'Institution', 'role': 'Owner', 'isReadOnly': readOnly}])
    ..respondJson('${GuardianApi.base}/conversations', <dynamic>[])
    ..respondJson('$_w/conversations', <dynamic>[])
    ..respondJson('$_w/overview', {'finance': {'overdueCount': 1, 'overdueStudentCount': 1, 'overdueAmount': 1000.5, 'monthCollections': 4200},
      'todayLessons': [{'id': 'l-1', 'courseName': 'Matematik', 'groupName': '8-A', 'teacherName': 'Deniz Ak', 'status': 'Scheduled', 'attendanceTaken': false,
        'startsAt': now.subtract(const Duration(hours: 2)).toIso8601String(), 'endsAt': now.subtract(const Duration(hours: 1)).toIso8601String()}],
      'lessonsWaitingForAttendance': <dynamic>[]})
    ..on('$_f/installments', (o) => FakeAdapter.jsonResponse(o.queryParameters['q'] == 'yok' ? {'total': 0, 'outstanding': 0, 'items': <dynamic>[]} : {'total': 1, 'outstanding': 1000.5, 'items': [late]}))
    ..respondJson('$_f/students/s-1/account', {'installments': [next, late]})
    ..respondJson('$_f/payments', {'id': 'p'}, status: 201)
    ..on('$_f/expenses', (o) => o.method == 'POST' ? FakeAdapter.jsonResponse({'count': 1}, status: 201) : FakeAdapter.jsonResponse({'total': 1, 'sum': 15000, 'items': [
      {'id': 'e-1', 'category': 'Rent', 'amount': 15000, 'spentOn': '2026-12-01', 'description': 'Şube', 'isMonthly': true}]}));
  await cookies.saveFromResponse(Uri.parse('$baseUrl${Api.refreshPath}'), [Cookie(Api.refreshCookie, 'r-1')..path = Api.authBase]);
  await tester.pumpWidget(ProviderScope(overrides: [
    apiProvider.overrideWithValue(Api(dio: Dio(BaseOptions(baseUrl: baseUrl))..httpClientAdapter = server, cookies: cookies, appToken: () async => null)),
    updateRequiredProvider.overrideWith((ref) async => false), phoneLockProvider.overrideWithValue(lock),
  ], child: const MaxkampusApp()));
  await tester.pumpAndSettle();
  return server;
}

Finder _tab(String label) => find.descendant(of: find.byType(NavigationBar), matching: find.text(label));
Future<void> _go(WidgetTester tester, String tab) async { await tester.tap(_tab(tab)); await tester.pumpAndSettle(); }
/// Scrolls to what the list has not built yet, then taps it.
Future<void> _press(WidgetTester tester, Finder f) async {
  if (f.evaluate().isEmpty) await tester.dragUntilVisible(f, find.byType(ListView).last, const Offset(0, -150));
  await tester.ensureVisible(f); await tester.pumpAndSettle(); await tester.tap(f); await tester.pumpAndSettle(); }

void main() {
  test('amounts are read as people type them in Turkey, and never guessed', () {
    expect([for (final t in ['1250', '1.250', '1.250,5', '1250,50', '1250.50', ' 12.345.678,90 ₺', '0,01']) parseCents(t)], [125000, 125000, 125050, 125050, 125050, 1234567890, 1]);
    for (final bad in ['', '0', '-5', '1,250.50', '1.25.0', '12,345', '1.2345', 'abc', '99999999999']) { expect(parseCents(bad), isNull, reason: bad); }
  });

  test('a payment closes the oldest installments first, exactly', () {
    final items = [OpenInstallment(_due('b', 'B', 0.2, '2026-12-01')), OpenInstallment(_due('a', 'A', 0.1, '2026-11-01'))];
    expect(allocate(15, items), {'a': 10, 'b': 5});
    expect(allocate(100, items), {'a': 10, 'b': 20});
  });

  testWidgets('the summary shows the lessons, and the money only after the lock', (tester) async {
    final lock = FakeLock(answer: false);
    await _open(tester, lock);
    expect(find.text('Yoklama bekliyor'), findsOneWidget);
    expect(find.textContaining('₺'), findsNothing);
    expect(lock.asked, 0);
    await _press(tester, find.text('Tutarları göster'));
    expect(find.textContaining('₺'), findsNothing);
    lock.answer = true;
    await _press(tester, find.text('Tutarları göster'));
    expect(find.text('4.200,00 ₺'), findsOneWidget);
    await _press(tester, find.text('Geciken ödemeleri aç'));
    expect(find.text('Ali Can'), findsOneWidget);
    expect(lock.asked, 2);
  });

  testWidgets('money pages lock again after a while away and keep what was typed', (tester) async {
    final lock = FakeLock();
    final server = await _open(tester, lock);
    await _go(tester, 'Giderler');
    expect(lock.asked, 1);
    await _press(tester, find.text('Gider ekle'));
    await tester.enterText(find.byType(TextField).first, '250');
    lock.answer = false;
    final container = ProviderScope.containerOf(tester.element(find.byType(MaxkampusApp)));
    container.read(moneyLockProvider.notifier).close();
    await tester.pumpAndSettle();
    expect(find.text('Para bilgileri kilitli'), findsOneWidget);
    expect(find.text('Kaydet'), findsNothing);
    expect(lock.asked, 2);
    lock.answer = true;
    await _press(tester, find.text('Kilidi aç'));
    expect(find.text('250'), findsOneWidget);
    expect(server.requests.where((r) => r.method == 'POST' && r.path == '$_f/expenses'), isEmpty);
  });

  testWidgets('the lock waits a minute, and turning it off needs the lock', (tester) async {
    FlutterSecureStorage.setMockInitialValues({});
    final phone = FakeLock();
    var now = DateTime.utc(2026, 12, 23, 10);
    final lock = MoneyLock(phone, now: () => now);
    addTearDown(lock.dispose);
    await tester.pump();
    await lock.unlock();
    lock.didChangeAppLifecycleState(AppLifecycleState.paused);
    now = now.add(const Duration(seconds: 30));
    lock.didChangeAppLifecycleState(AppLifecycleState.resumed);
    expect(lock.state.locked, isFalse);
    lock.didChangeAppLifecycleState(AppLifecycleState.paused);
    now = now.add(const Duration(minutes: 2));
    lock.didChangeAppLifecycleState(AppLifecycleState.resumed);
    expect(lock.state.locked, isTrue);
    phone.answer = false;
    expect(await lock.set(false), isNotNull);
    expect(lock.state.on, isTrue);
    phone.answer = true;
    expect(await lock.set(false), isNull);
    lock.close();
    expect(lock.state.locked, isFalse);
    phone.supported = false;
    expect(await lock.set(true), contains('ekran kilidi yok'));
  });

  testWidgets('a payment is confirmed, written to its installment, and sent again unchanged when the answer is lost', (tester) async {
    final server = await _open(tester, FakeLock(supported: false));
    await _go(tester, 'Ödemeler');
    expect(find.text('1 taksit, toplam 1.000,50 ₺'), findsOneWidget);
    expect(find.textContaining('38 gün gecikti'), findsOneWidget);
    await _press(tester, find.text('Ali Can'));
    expect(find.text('Bu ödemeden 1.000,50 ₺', findRichText: true), findsNothing);
    expect(find.textContaining('Bu ödemeden 1.000,50 ₺'), findsOneWidget);
    server.failConnection('$_f/payments');
    await _press(tester, find.text('Kaydet'));
    expect(find.textContaining('Kasım taksiti: 1.000,50 ₺'), findsOneWidget);
    await tester.tap(find.descendant(of: find.byType(AlertDialog), matching: find.text('Kaydet')));
    await tester.pumpAndSettle();
    expect(find.textContaining('ikinci kez yazılmaz'), findsOneWidget);
    expect(tester.widgetList<TextField>(find.byType(TextField)).every((f) => f.enabled == false), isTrue);
    server.respondJson('$_f/payments', {'id': 'p'}, status: 200);
    await _press(tester, find.text('Tekrar gönder'));
    final sent = [for (final r in server.requests) if (r.path == '$_f/payments') r.data as Map];
    expect(sent.length, 2);
    expect(sent.first, sent.last);
    expect(sent.last, allOf(containsPair('studentId', 's-1'), containsPair('amount', 1000.5), containsPair('method', 1), containsPair('receivedAt', '${dateOnly(today())}T09:00:00Z')));
    expect(sent.last['allocations'], [{'installmentId': 'i-1', 'amount': 1000.5}]);
    expect(find.text('Ödeme kaydedildi.'), findsOneWidget);
  });

  testWidgets('the search narrows the list, and a read-only institution records nothing', (tester) async {
    await _open(tester, FakeLock(), readOnly: true);
    await _go(tester, 'Ödemeler');
    expect(find.text('Ödeme kaydet'), findsNothing);
    await _press(tester, find.text('Ali Can'));
    expect(find.text('Kaydet'), findsNothing);
    await tester.enterText(find.byType(TextField), 'yok');
    await tester.pump(const Duration(milliseconds: 500));
    await tester.pumpAndSettle();
    expect(find.text('Ali Can'), findsNothing);
    await _go(tester, 'Giderler');
    expect(find.text('Gider ekle'), findsNothing);
  });

  testWidgets('a monthly expense is confirmed with its total', (tester) async {
    final server = await _open(tester, FakeLock());
    await _go(tester, 'Giderler');
    expect(find.text('Toplam 15.000,00 ₺'), findsOneWidget);
    await _press(tester, find.text('Gider ekle'));
    await _press(tester, find.text('Kaydet'));
    expect(find.text('Kategoriyi seçin.'), findsOneWidget);
    await _press(tester, find.text('Reklam'));
    await tester.enterText(find.byType(TextField).first, '1.250,50');
    await _press(tester, find.text('Her ay tekrarla'));
    await _press(tester, find.byTooltip('Bir ay azalt'));
    await _press(tester, find.text('Kaydet'));
    expect(find.textContaining('11 ay boyunca her ay, toplam 13.755,50 ₺'), findsOneWidget);
    await tester.tap(find.descendant(of: find.byType(AlertDialog), matching: find.text('Kaydet')));
    await tester.pumpAndSettle();
    final sent = server.requests.lastWhere((r) => r.method == 'POST' && r.path == '$_f/expenses').data as Map;
    expect(sent, allOf(containsPair('category', 5), containsPair('amount', 1250.5), containsPair('months', 11), containsPair('spentOn', dateOnly(today()))));
    expect(find.text('Gider kaydedildi.'), findsOneWidget);
  });

  testWidgets('the money pages fit a small phone with large text and meet the guidelines', (tester) async {
    await _open(tester, FakeLock(), size: const Size(360, 640), textScale: 2);
    final handle = tester.ensureSemantics();
    Future<void> check() async {
      expect(tester.takeException(), isNull);
      await expectLater(tester, meetsGuideline(androidTapTargetGuideline));
      await expectLater(tester, meetsGuideline(textContrastGuideline));
    }
    await check();
    await _go(tester, 'Ödemeler');
    await check();
    await _press(tester, find.text('Ödeme kaydet').last);
    expect(tester.takeException(), isNull);
    await tester.tap(find.byType(BackButton));
    await tester.pumpAndSettle();
    await _go(tester, 'Giderler');
    await check();
    await _press(tester, find.text('Gider ekle'));
    await check();
    handle.dispose();
  });
}
