import 'dart:async';
import 'dart:typed_data';

import 'package:coaching_mobile/app/router.dart';
import 'package:coaching_mobile/core/api.dart';
import 'package:coaching_mobile/core/cache.dart';
import 'package:coaching_mobile/core/files.dart';
import 'package:coaching_mobile/core/push.dart';
import 'package:coaching_mobile/core/session.dart';
import 'package:coaching_mobile/core/update.dart';
import 'package:coaching_mobile/features/assignments/assignment_api.dart' show ReadyFile;
import 'package:coaching_mobile/features/messages/message_api.dart';
import 'package:coaching_mobile/features/messages/thread_screen.dart';
import 'package:coaching_mobile/features/messages/unread.dart';
import 'package:coaching_mobile/features/notices/notices_screen.dart';
import 'package:coaching_mobile/main.dart';
import 'package:coaching_mobile/ui/widgets.dart';
import 'package:cookie_jar/cookie_jar.dart';
import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:plugin_platform_interface/plugin_platform_interface.dart';
import 'package:url_launcher_platform_interface/url_launcher_platform_interface.dart';

import 'session_test.dart' show FakeAdapter, makeJwt;

const _refresh = '/api/auth/refresh-token', _revoke = '/api/auth/revoke-token';
const _cid = '11111111-1111-1111-1111-111111111111', _new = '22222222-2222-2222-2222-222222222222';
final _thread = MessageApi.threadPath(_cid);

class _Cache extends ResponseCache {
  @override
  Future<void> write(String userId, String key, dynamic json) async {}
  @override
  Future<({dynamic data, DateTime savedAt})?> read(String userId, String key) async => null;
  @override
  Future<void> clear() async => generation++;
}

class _Picker extends WorkPicker {
  List<PickedWork> next = const [];
  @override
  Future<List<PickedWork>> files() async => next;
  @override
  Future<List<PickedWork>> lost() async => const [];
}

class _Launcher extends Fake with MockPlatformInterfaceMixin implements UrlLauncherPlatform {
  _Launcher(this.opened);
  final List<String> opened;
  @override
  Future<bool> launchUrl(String url, LaunchOptions options) async { opened.add(url); return true; }
}

class _Phone implements PushPort {
  @override
  bool available = true;
  bool allowed = true;
  Json? launch;
  final log = <String>[];
  final renewed = StreamController<String>.broadcast(), tapped = StreamController<Json>.broadcast(), incoming = StreamController<({String text, Json data})>.broadcast();
  @override
  Future<bool> askPermission() async => allowed;
  @override
  Future<String?> token() async { log.add('token'); return 'phone-1'; }
  @override
  Stream<String> get newTokens => renewed.stream;
  @override
  Stream<Json> get opened => tapped.stream;
  @override
  Stream<({String text, Json data})> get arrived => incoming.stream;
  @override
  Future<Json?> launchedWith() async => launch;
  @override
  Future<void> forgetToken() async => log.add('forget');
}

Map<String, dynamic> _conversation({String id = _cid, int unread = 0, bool canSend = true, String? preview = 'Yarın görüşelim.'}) => {
      'id': id, 'kind': 'TeacherStudent', 'studentId': 's-1', 'studentName': 'Elif Kaya', 'otherUserId': 't-1', 'otherName': 'Deniz Ak', 'otherRole': 'Teacher',
      'lastMessageAt': '2026-12-16T09:00:00Z', 'lastMessagePreview': preview, 'unreadCount': unread, 'canSend': canSend};

Map<String, dynamic> _message(String id, String body, String at, {bool mine = false, bool read = false, List<Map<String, dynamic>> files = const []}) =>
    {'id': id, 'senderUserId': mine ? 's-1' : 't-1', 'senderName': mine ? 'Elif Kaya' : 'Deniz Ak', 'mine': mine, 'body': body, 'sentAt': at, 'readByOther': read, 'attachments': files};

class _Env {
  _Env({String role = 'Student'}) {
    api = Api(dio: Dio(BaseOptions(baseUrl: 'https://maxkoc.com'))..httpClientAdapter = server, cookies: cookies, appToken: () async => null);
    server
      ..respondJson(_refresh, {'accessToken': makeJwt({'sub': 's-1', 'given_name': 'Elif', 'family_name': 'Kaya', 'email': 'elif@example.com', 'role': role})})
      ..respondJson(_revoke, {'ok': true})
      ..respondJson('${MessageApi.base}/unread-count', {'count': 3})
      ..on('${MessageApi.base}/conversations', (o) => FakeAdapter.jsonResponse(o.method == 'POST' ? _conversation(id: _new, preview: null) : {'items': [_conversation(unread: 2)], 'totalCount': 1}))
      ..respondJson('${MessageApi.base}/contacts', [
        {'userId': 't-1', 'name': 'Deniz Ak', 'role': 'Teacher', 'studentId': 's-1', 'studentName': 'Elif Kaya', 'conversationId': _cid},
        {'userId': 't-2', 'name': 'Ece Yurt', 'role': 'Teacher', 'studentId': 's-1', 'studentName': 'Elif Kaya'}])
      ..on(_thread, (_) => FakeAdapter.jsonResponse({'conversation': _conversation(canSend: canSend), 'messages': messages, 'hasOlder': hasOlder, 'lastInstitutionReviewAt': reviewedAt}))
      ..on('$_thread/messages', (o) {
        messages = [...messages, _message('m-${messages.length + 1}', (o.data as Map)['body'] as String, '2026-12-17T08:00:00Z', mine: true, files: [
          for (final f in (o.data as Map)['attachmentIds'] as List) {'id': f, 'fileName': 'ders.pdf', 'contentType': 'application/pdf', 'sizeBytes': 2048}])];
        return FakeAdapter.jsonResponse(messages.last);
      })
      ..respondJson(MessageApi.threadPath(_new), {'conversation': _conversation(id: _new, preview: null), 'messages': <dynamic>[], 'hasOlder': false})
      ..respondJson(PushController.devicesPath, null, status: 200);
  }
  final server = FakeAdapter();
  final cookies = CookieJar();
  final picker = _Picker();
  final phone = _Phone();
  late final Api api;
  bool canSend = true, hasOlder = false;
  String? reviewedAt;
  List<Map<String, dynamic>> messages = [
    _message('m-1', 'Merhaba hocam', '2026-12-16T08:00:00Z', mine: true, read: true),
    _message('m-2', 'Yarın görüşelim.', '2026-12-16T09:00:00Z'),
  ];

  List<dynamic> sent(String method, String path) => [for (final r in server.requests) if (r.method == method && r.path == path) r];
}

Future<ProviderContainer> _open(WidgetTester tester, _Env env, {String? path, Size size = const Size(412, 915), double textScale = 1, ThemeMode? theme}) async {
  tester.view.physicalSize = size;
  tester.view.devicePixelRatio = 1;
  tester.platformDispatcher.textScaleFactorTestValue = textScale;
  addTearDown(() { tester.view.reset(); tester.platformDispatcher.clearTextScaleFactorTestValue(); });
  FlutterSecureStorage.setMockInitialValues({'theme': ?theme?.name});
  await env.cookies.saveFromResponse(Uri.parse('https://maxkoc.com$_refresh'), [Cookie('eduplatform_refresh', 'r-1')..path = '/']);
  await tester.pumpWidget(ProviderScope(overrides: [
    apiProvider.overrideWithValue(env.api), cacheProvider.overrideWithValue(_Cache()), updateRequiredProvider.overrideWith((ref) async => false),
    workPickerProvider.overrideWithValue(env.picker), pushPortProvider.overrideWithValue(env.phone),
  ], child: const MaxkocApp()));
  await tester.pumpAndSettle();
  final container = ProviderScope.containerOf(tester.element(find.byType(MaxkocApp)));
  if (path != null) {
    final router = container.read(routerProvider);
    path == '/mesajlar' ? router.go(path) : unawaited(router.push(path));
    await tester.pumpAndSettle();
  }
  return container;
}

void main() {
  group('Yazışmalar', () {
    testWidgets('the tab shows how many are unread and the list opens a conversation', (tester) async {
      final env = _Env();
      await _open(tester, env, path: '/mesajlar');
      expect(find.descendant(of: find.byType(NavigationBar), matching: find.text('3')), findsOneWidget);
      expect(find.text('Yarın görüşelim.'), findsOneWidget);
      env.server.respondJson('${MessageApi.base}/unread-count', {'count': 0});
      await tester.tap(find.text('Deniz Ak'));
      await tester.pumpAndSettle();
      expect(find.text('Merhaba hocam'), findsOneWidget);
      await tester.tap(find.byType(BackButton));
      await tester.pumpAndSettle();
      expect(find.byType(CountBadge), findsOneWidget, reason: 'only the list row, as the stand-in server still says 2 there');
    });

    testWidgets('a new conversation starts with a chosen person', (tester) async {
      final env = _Env();
      await _open(tester, env, path: '/mesajlar');
      await tester.tap(find.text('Yeni mesaj'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Ece Yurt'));
      await tester.pumpAndSettle();
      expect(env.sent('POST', '${MessageApi.base}/conversations').single.data, {'otherUserId': 't-2', 'studentId': 's-1'});
      expect(find.text('Henüz mesaj yok. İlk mesajı sen yaz.'), findsOneWidget);
    });

    testWidgets('a parent sees which child a conversation is about', (tester) async {
      await _open(tester, _Env(role: 'Parent'), path: '/mesajlar');
      expect(find.text('Öğretmen, Elif Kaya hakkında'), findsOneWidget);
    });
  });

  group('Yazışma', () {
    testWidgets('a message is sent once and appears', (tester) async {
      final env = _Env();
      await _open(tester, env, path: '/mesajlar/$_cid');
      expect(find.textContaining('okundu'), findsOneWidget);
      await tester.enterText(find.byType(TextField), '  Tamam  ');
      await tester.pump();
      await tester.tap(find.byTooltip('Gönder'));
      await tester.pumpAndSettle();
      expect(env.sent('POST', '$_thread/messages').single.data, {'body': 'Tamam', 'attachmentIds': <String>[]});
      expect(find.text('Tamam'), findsOneWidget);
      expect(tester.widget<TextField>(find.byType(TextField)).controller!.text, isEmpty);
    });

    testWidgets('when the answer is lost but the message arrived, it is not offered again', (tester) async {
      final env = _Env();
      await _open(tester, env, path: '/mesajlar/$_cid');
      env.server.enqueue('$_thread/messages', (o) {
        env.messages = [...env.messages, _message('m-9', 'Tamam', '2026-12-17T08:00:00Z', mine: true)];
        throw DioException.connectionError(requestOptions: o, reason: 'lost');
      });
      await tester.enterText(find.byType(TextField), 'Tamam');
      await tester.pump();
      await tester.tap(find.byTooltip('Gönder'));
      await tester.pumpAndSettle();
      expect(tester.widget<TextField>(find.byType(TextField)).controller!.text, isEmpty);
      expect(find.text('Tamam'), findsOneWidget);
      expect(find.byType(ErrorNote), findsNothing);
    });

    testWidgets('a message that did not arrive stays in the box with the reason', (tester) async {
      final env = _Env();
      await _open(tester, env, path: '/mesajlar/$_cid');
      env.server.failConnection('$_thread/messages', once: true);
      await tester.enterText(find.byType(TextField), 'Tamam');
      await tester.pump();
      await tester.tap(find.byTooltip('Gönder'));
      await tester.pumpAndSettle();
      expect(tester.widget<TextField>(find.byType(TextField)).controller!.text, 'Tamam');
      expect(find.byType(ErrorNote), findsOneWidget);
    });

    testWidgets('a file is sent as it is and goes with the message', (tester) async {
      final env = _Env()..picker.next = [PickedWork('ders notu.pdf', Uint8List.fromList([1, 2, 3]))];
      env.server.respondJson('$_thread/attachments', {'id': 'f-1', 'fileName': 'ders notu.pdf', 'contentType': 'application/pdf', 'sizeBytes': 3});
      await _open(tester, env, path: '/mesajlar/$_cid');
      await tester.tap(find.byTooltip('Dosya ekle'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Dosya seç'));
      await tester.pumpAndSettle();
      final upload = env.sent('POST', '$_thread/attachments').single;
      expect(upload.uri.queryParameters['fileName'], 'ders notu.pdf');
      expect(upload.headers[Headers.contentTypeHeader], 'application/pdf');
      expect(find.text('Eklendi'), findsOneWidget);
      await tester.tap(find.byTooltip('Gönder'));
      await tester.pumpAndSettle();
      expect((env.sent('POST', '$_thread/messages').single.data as Map)['attachmentIds'], ['f-1']);
      expect(find.text('Eklendi'), findsNothing);
      expect(find.text('ders.pdf, 2 KB'), findsOneWidget);
    });

    test('a name the phone made up is replaced, a real one is kept', () {
      final png = Uint8List.fromList([0x89, 0x50, 0x4E, 0x47]);
      String name(String from) => ReadyFile.from(PickedWork(from, png), 2, prefix: 'foto').name;
      expect(name('scaled_1000000032.png'), 'foto-2.png');
      expect(name('image_picker_8F2A.png'), 'foto-2.png');
      expect(name('scaled_IMG_2026.png'), 'IMG_2026.png');
      expect(name('12. soru.png'), '12. soru.png');
    });

    testWidgets('a sixth file is refused', (tester) async {
      final env = _Env()..picker.next = [for (var i = 0; i < 6; i++) PickedWork('d$i.pdf', Uint8List.fromList([1]))];
      env.server.respondJson('$_thread/attachments', {'id': 'f', 'fileName': 'd.pdf', 'contentType': 'application/pdf', 'sizeBytes': 1});
      await _open(tester, env, path: '/mesajlar/$_cid');
      await tester.tap(find.byTooltip('Dosya ekle'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Dosya seç'));
      await tester.pumpAndSettle();
      expect(env.sent('POST', '$_thread/attachments'), hasLength(5));
      expect(find.text('Bir mesaja en fazla 5 dosya ekleyebilirsin.'), findsOneWidget);
    });

    testWidgets('older messages are asked for with the first one’s own time', (tester) async {
      final env = _Env()..hasOlder = true;
      await _open(tester, env, path: '/mesajlar/$_cid');
      env.server.enqueue(_thread, (_) => FakeAdapter.jsonResponse({'conversation': _conversation(), 'messages': [_message('m-0', 'En eski', '2026-12-15T08:00:00.1234567Z')], 'hasOlder': false}));
      await tester.tap(find.text('Daha eski mesajlar'));
      await tester.pumpAndSettle();
      expect(env.sent('GET', _thread).last.uri.queryParameters['before'], '2026-12-16T08:00:00Z');
      expect(find.text('En eski'), findsOneWidget);
      expect(find.text('Daha eski mesajlar'), findsNothing);
      await tester.pump(ThreadScreen.refreshEvery);
      await tester.pumpAndSettle();
      expect(find.text('Daha eski mesajlar'), findsNothing, reason: 'the refresh does not bring the button back');
    });

    testWidgets('a closed conversation says so and an institution’s review is told', (tester) async {
      final env = _Env()..canSend = false..reviewedAt = '2026-12-16T10:00:00Z';
      await _open(tester, env, path: '/mesajlar/$_cid');
      expect(find.text('Bu yazışma kapandı, yeni mesaj gönderilemez.'), findsOneWidget);
      expect(find.byType(TextField), findsNothing);
      expect(find.textContaining('Kurum yönetimi bu yazışmayı'), findsOneWidget);
    });

    testWidgets('new messages appear by themselves and an unsent text asks before leaving', (tester) async {
      final env = _Env();
      await _open(tester, env, path: '/mesajlar/$_cid');
      env.messages = [...env.messages, _message('m-3', 'Geç kalma', '2026-12-17T07:00:00Z')];
      await tester.pump(ThreadScreen.refreshEvery);
      await tester.pumpAndSettle();
      expect(find.text('Geç kalma'), findsOneWidget);
      await tester.enterText(find.byType(TextField), 'Yarım');
      await tester.pump();
      await tester.tap(find.byType(BackButton));
      await tester.pumpAndSettle();
      expect(find.text('Mesaj gönderilmeden çıkılsın mı?'), findsOneWidget);
      await tester.tap(find.text('Çık'));
      await tester.pumpAndSettle();
      expect(find.byType(ThreadScreen), findsNothing);
    });
  });

  group('Telefon bildirimi', () {
    test('each kind leads to its page, and only a real id is put in a path', () {
      const s = UserRole.student, p = UserRole.parent;
      expect(noticeTarget(s, 'CoachingMessage', _cid), '/mesajlar/$_cid');
      expect(noticeTarget(p, 'CoachingMessage', '../ucretler'), '/mesajlar');
      expect(noticeTarget(s, 'AssignmentDueReminder', _cid), '/odevler/$_cid');
      expect(noticeTarget(s, 'SessionReminder', _cid), '/seanslar');
      expect(noticeTarget(s, 'ExamResultAdded', _cid), '/denemeler');
      expect(noticeTarget(s, 'GoalCreated', _cid), '/hedef');
      expect(noticeTarget(s, 'StudyPlanReminder', _cid), '/plan');
      expect(noticeTarget(p, 'ParentAssignmentGraded', _cid), '/cocuklarim/$_cid');
      expect(noticeTarget(p, 'ParentWeeklySummary', null), '/cocuklarim');
      expect(noticeTarget(p, 'ParentAnnouncement', _cid), '/duyurular');
      expect(noticeTarget(p, 'FeeOverdueReminder', _cid), '/ucretler');
      expect(noticeTarget(s, 'FeeOverdueReminder', _cid), isNull);
      expect(noticeTarget(s, 'SubscriptionExpiring', _cid), isNull);
    });

    testWidgets('the phone is registered after sign-in, also with a later token', (tester) async {
      final env = _Env();
      await _open(tester, env);
      final first = env.sent('POST', PushController.devicesPath).single.data as Map;
      expect((first['app'], first['token']), ('maxkoc', 'phone-1'));
      env.phone.renewed.add('phone-2');
      await tester.pumpAndSettle();
      expect((env.sent('POST', PushController.devicesPath).last.data as Map)['token'], 'phone-2');
    });

    testWidgets('a refused permission registers nothing', (tester) async {
      final env = _Env()..phone.allowed = false;
      await _open(tester, env);
      expect(env.sent('POST', PushController.devicesPath), isEmpty);
    });

    testWidgets('a notice that starts the app opens its page, and Back returns to the first tab', (tester) async {
      final env = _Env()..phone.launch = {'type': 'CoachingMessage', 'id': _cid};
      await _open(tester, env);
      expect(find.byType(ThreadScreen), findsOneWidget);
      await tester.tap(find.byType(BackButton));
      await tester.pumpAndSettle();
      expect(find.byType(NavigationBar), findsOneWidget);
    });

    testWidgets('a tapped notice opens its page while the app is in the background', (tester) async {
      final env = _Env();
      await _open(tester, env);
      env.phone.tapped.add({'type': 'CoachingMessage', 'id': _cid});
      await tester.pumpAndSettle();
      expect(find.byType(ThreadScreen), findsOneWidget);
      env.phone.tapped.add({'type': 'CoachingMessage', 'id': _cid});
      await tester.pumpAndSettle();
      expect(find.byType(ThreadScreen, skipOffstage: false), findsOneWidget, reason: 'not opened twice');
    });

    testWidgets('a message that arrives in its open conversation is shown there, without a bar', (tester) async {
      final env = _Env();
      await _open(tester, env, path: '/mesajlar/$_cid');
      env.messages = [...env.messages, _message('m-3', 'Geç kalma', '2026-12-17T07:00:00Z')];
      env.phone.incoming.add((text: 'Yeni bir mesaj var.', data: {'type': 'CoachingMessage', 'id': _cid}));
      await tester.pumpAndSettle();
      expect(find.text('Geç kalma'), findsOneWidget);
      expect(find.byType(SnackBar), findsNothing);
    });

    testWidgets('elsewhere a bar offers to open it', (tester) async {
      final env = _Env();
      final container = await _open(tester, env);
      env.server.respondJson('${MessageApi.base}/unread-count', {'count': 4});
      env.phone.incoming.add((text: 'Yeni bir mesaj var.', data: {'type': 'CoachingMessage', 'id': _cid}));
      await tester.pumpAndSettle();
      expect(container.read(unreadProvider), 4);
      await tester.tap(find.text('Aç'));
      await tester.pumpAndSettle();
      expect(find.byType(ThreadScreen), findsOneWidget);
    });

    testWidgets('sign-out removes the phone while the session is still open', (tester) async {
      final env = _Env();
      final container = await _open(tester, env);
      env.phone.log.clear();
      unawaited(container.read(sessionProvider.notifier).signOut());
      await tester.pumpAndSettle();
      final removal = env.sent('DELETE', PushController.devicesPath).single;
      expect(removal.data, {'app': 'maxkoc', 'token': 'phone-1'});
      expect(removal.headers['Authorization'], startsWith('Bearer '));
      final order = [for (final r in env.server.requests) r.path];
      expect(order.lastIndexOf(PushController.devicesPath), lessThan(order.lastIndexOf(_revoke)));
      expect(env.phone.log, ['forget']);
      expect(container.read(unreadProvider), 0);
    });

    testWidgets('sign-out without internet still stops this phone’s notices', (tester) async {
      final env = _Env();
      final container = await _open(tester, env);
      env.phone.log.clear();
      env.server..failConnection(PushController.devicesPath)..failConnection(_revoke);
      unawaited(container.read(sessionProvider.notifier).signOut());
      await tester.pumpAndSettle();
      expect(container.read(sessionProvider).status, SessionStatus.signedOut);
      expect(env.phone.log, ['forget']);
    });
  });

  testWidgets('the Ben tab opens the privacy texts and says how an account is deleted', (tester) async {
    final opened = <String>[];
    UrlLauncherPlatform.instance = _Launcher(opened);
    final container = await _open(tester, _Env());
    container.read(routerProvider).go('/ben');
    await tester.pumpAndSettle();
    for (final label in ['Gizlilik politikası', 'KVKK aydınlatma metni']) {
      await tester.scrollUntilVisible(find.text(label), 200, scrollable: find.byType(Scrollable).last);
      await tester.tap(find.text(label));
      await tester.pumpAndSettle();
    }
    expect(opened, ['https://maxkoc.com/legal/privacy', 'https://maxkoc.com/legal/kvkk']);
    expect(find.textContaining('silinmesini istersen'), findsOneWidget);
  });

  testWidgets('the notice list marks a tapped one as read and opens its page', (tester) async {
    final env = _Env();
    env.server
      ..respondJson(NoticesScreen.path, [
        {'id': 'n-1', 'title': 'Yeni mesaj: Deniz Ak', 'message': 'Deniz Ak sana mesaj gönderdi.', 'type': 'CoachingMessage', 'relatedEntityId': _cid, 'createdAt': '2026-12-16T09:00:00Z', 'isRead': false}])
      ..respondJson('${NoticesScreen.path}/n-1/mark-as-read', {});
    await _open(tester, env, path: '/bildirimler');
    await tester.tap(find.text('Yeni mesaj: Deniz Ak'));
    await tester.pumpAndSettle();
    expect(env.sent('POST', '${NoticesScreen.path}/n-1/mark-as-read'), hasLength(1));
    expect(find.byType(ThreadScreen), findsOneWidget);
  });

  for (final theme in [ThemeMode.light, ThemeMode.dark]) {
    for (final path in ['/mesajlar', '/mesajlar/$_cid', '/bildirimler']) {
      testWidgets('$path fits a small phone with large text (${theme.name})', (tester) async {
        final handle = tester.ensureSemantics();
        final env = _Env();
        env.server.respondJson(NoticesScreen.path, [
          {'id': 'n-1', 'title': 'Yeni mesaj: Deniz Ak', 'message': 'Deniz Ak sana mesaj gönderdi.', 'type': 'CoachingMessage', 'relatedEntityId': _cid, 'createdAt': '2026-12-16T09:00:00Z', 'isRead': false}]);
        await _open(tester, env, path: path, size: const Size(360, 640), textScale: 2, theme: theme);
        expect(tester.takeException(), isNull);
        await expectLater(tester, meetsGuideline(androidTapTargetGuideline));
        await expectLater(tester, meetsGuideline(labeledTapTargetGuideline));
        await expectLater(tester, meetsGuideline(textContrastGuideline));
        handle.dispose();
      });
    }
  }
}
