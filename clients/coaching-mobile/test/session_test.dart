import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:coaching_mobile/app/router.dart';
import 'package:coaching_mobile/core/api.dart';
import 'package:coaching_mobile/core/session.dart';
import 'package:coaching_mobile/core/update.dart';
import 'package:cookie_jar/cookie_jar.dart';
import 'package:dio/dio.dart';
import 'package:flutter_test/flutter_test.dart';

const _baseUrl = 'https://maxkoc.com';
const _msRoleClaim = 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role';

String makeJwt(Map<String, dynamic> claims) {
  String encode(Map<String, dynamic> value) => base64Url.encode(utf8.encode(jsonEncode(value))).replaceAll('=', '');
  return '${encode({'alg': 'none', 'typ': 'JWT'})}.${encode(claims)}.sig';
}

class RecordedRequest {
  RecordedRequest({required this.method, required this.path, required this.uri, required this.headers, required this.data});
  final String method;
  final String path;
  final Uri uri;
  final Map<String, dynamic> headers;
  final Object? data;
}

typedef AdapterHandler = FutureOr<ResponseBody> Function(RequestOptions options);

class FakeAdapter implements HttpClientAdapter {
  final List<RecordedRequest> requests = [];
  final Map<String, List<AdapterHandler>> _queues = {};
  final Map<String, AdapterHandler> _defaults = {};

  void on(String path, AdapterHandler handler) => _defaults[path] = handler;

  void enqueue(String path, AdapterHandler handler) => (_queues[path] ??= []).add(handler);

  void respondJson(String path, Object? body, {int status = 200, List<String>? setCookies, bool once = false}) {
    FutureOr<ResponseBody> handler(RequestOptions _) => jsonResponse(body, status: status, setCookies: setCookies);
    if (once) {
      enqueue(path, handler);
    } else {
      on(path, handler);
    }
  }

  void failConnection(String path, {bool once = false}) {
    FutureOr<ResponseBody> handler(RequestOptions o) => throw DioException.connectionError(requestOptions: o, reason: 'offline');
    if (once) {
      enqueue(path, handler);
    } else {
      on(path, handler);
    }
  }

  static ResponseBody jsonResponse(Object? body, {int status = 200, List<String>? setCookies}) => ResponseBody.fromString(
        jsonEncode(body),
        status,
        headers: {
          Headers.contentTypeHeader: [Headers.jsonContentType],
          if (setCookies != null) HttpHeaders.setCookieHeader: setCookies,
        },
      );

  @override
  Future<ResponseBody> fetch(RequestOptions options, Stream<Uint8List>? requestStream, Future<void>? cancelFuture) async {
    requests.add(RecordedRequest(
      method: options.method,
      path: options.path,
      uri: options.uri,
      headers: Map<String, dynamic>.from(options.headers),
      data: options.data is Map ? Map<String, dynamic>.from(options.data as Map) : options.data,
    ));
    final queue = _queues[options.path];
    if (queue != null && queue.isNotEmpty) {
      return await queue.removeAt(0)(options);
    }
    final handler = _defaults[options.path];
    if (handler != null) {
      return await handler(options);
    }
    return jsonResponse({'message': 'Unexpected path: ${options.path}'}, status: 404);
  }

  @override
  void close({bool force = false}) {}
}

({Api api, FakeAdapter adapter, CookieJar cookies}) createApi({String? appToken = 'app-check-token'}) {
  final adapter = FakeAdapter();
  final dio = Dio(BaseOptions(baseUrl: _baseUrl))..httpClientAdapter = adapter;
  final cookies = CookieJar();
  final api = Api(dio: dio, cookies: cookies, appToken: () async => appToken);
  return (api: api, adapter: adapter, cookies: cookies);
}

Future<void> seedRefreshCookie(CookieJar cookies, [String value = 'refresh-1']) async {
  await cookies.saveFromResponse(
    Uri.parse('$_baseUrl/api/auth/refresh-token'),
    [Cookie('eduplatform_refresh', value)..path = '/'],
  );
}

void main() {
  group('Account.fromToken', () {
    test('parses student role and Turkish names', () {
      final token = makeJwt({
        'sub': 'stu-1',
        'given_name': 'Çağrı',
        'family_name': 'Öztürk',
        'email': 'cagri@example.com',
        'role': 'Student',
      });
      final account = Account.fromToken(token);
      expect(account, isNotNull);
      expect(account!.id, 'stu-1');
      expect(account.firstName, 'Çağrı');
      expect(account.lastName, 'Öztürk');
      expect(account.fullName, 'Çağrı Öztürk');
      expect(account.email, 'cagri@example.com');
      expect(account.role, UserRole.student);
    });

    test('parses parent role in a list and under Microsoft claim URL', () {
      final fromList = Account.fromToken(makeJwt({
        'id': 'par-1',
        'firstName': 'Şebnem',
        'lastName': 'Güneş',
        'roles': ['Member', 'Parent'],
      }));
      expect(fromList?.role, UserRole.parent);
      expect(fromList?.fullName, 'Şebnem Güneş');

      final fromMsClaim = Account.fromToken(makeJwt({
        'sub': 'par-2',
        _msRoleClaim: 'Parent',
      }));
      expect(fromMsClaim?.role, UserRole.parent);
    });

    test('returns null role for teacher account', () {
      final account = Account.fromToken(makeJwt({'sub': 't-1', 'role': 'Teacher'}));
      expect(account, isNotNull);
      expect(account!.role, isNull);
    });

    test('returns null for broken tokens or missing id', () {
      expect(Account.fromToken('not-a-jwt'), isNull);
      expect(Account.fromToken('a.!!!.c'), isNull);
      expect(Account.fromToken(makeJwt({'role': 'Student'})), isNull);
    });
  });

  group('Api headers and refresh', () {
    test('sends X-Firebase-AppCheck only on login, forgot, resend and omits when null', () async {
      final env = createApi(appToken: 'proof-123');
      env.api.token = 'access-1';
      for (final path in [Api.loginPath, Api.forgotPath, Api.resendPath, '/api/auth/refresh-token', '/api/coaching/me']) {
        env.adapter.respondJson(path, {'ok': true});
      }

      await env.api.post(Api.loginPath, {'email': 'a@b.com'});
      await env.api.post(Api.forgotPath, {'email': 'a@b.com'});
      await env.api.post(Api.resendPath, {'email': 'a@b.com'});
      await env.api.post('/api/auth/refresh-token');
      await env.api.get('/api/coaching/me');

      expect(env.adapter.requests[0].headers['X-Firebase-AppCheck'], 'proof-123');
      expect(env.adapter.requests[1].headers['X-Firebase-AppCheck'], 'proof-123');
      expect(env.adapter.requests[2].headers['X-Firebase-AppCheck'], 'proof-123');
      expect(env.adapter.requests[3].headers.containsKey('X-Firebase-AppCheck'), isFalse);
      expect(env.adapter.requests[4].headers.containsKey('X-Firebase-AppCheck'), isFalse);

      // Authorization is omitted for /api/auth paths and sent elsewhere.
      for (var i = 0; i < 4; i++) {
        expect(env.adapter.requests[i].headers.containsKey('Authorization'), isFalse);
      }
      expect(env.adapter.requests[4].headers['Authorization'], 'Bearer access-1');

      final noToken = createApi(appToken: null);
      noToken.adapter.respondJson(Api.loginPath, {'ok': true});
      await noToken.api.post(Api.loginPath, {'email': 'a@b.com'});
      expect(noToken.adapter.requests.single.headers.containsKey('X-Firebase-AppCheck'), isFalse);
    });

    test('two parallel 401 GETs trigger one refresh and both retry with new token', () async {
      final env = createApi();
      env.api.token = 'old-token';
      final refreshGate = Completer<void>();

      env.adapter.on('/api/items/1', (o) {
        if (o.headers['Authorization'] == 'Bearer new-token') {
          return FakeAdapter.jsonResponse({'id': 1});
        }
        return FakeAdapter.jsonResponse({'code': 'Auth.Expired'}, status: 401);
      });
      env.adapter.on('/api/items/2', (o) {
        if (o.headers['Authorization'] == 'Bearer new-token') {
          return FakeAdapter.jsonResponse({'id': 2});
        }
        return FakeAdapter.jsonResponse({'code': 'Auth.Expired'}, status: 401);
      });
      env.adapter.on('/api/auth/refresh-token', (_) async {
        await refreshGate.future;
        return FakeAdapter.jsonResponse({'accessToken': 'new-token'});
      });

      final future1 = env.api.get('/api/items/1');
      final future2 = env.api.get('/api/items/2');
      await Future<void>.delayed(const Duration(milliseconds: 20));
      refreshGate.complete();

      final results = await Future.wait([future1, future2]);
      expect(results, [{'id': 1}, {'id': 2}]);

      final refreshes = env.adapter.requests.where((r) => r.path == '/api/auth/refresh-token');
      expect(refreshes.length, 1);

      final retries = env.adapter.requests.where((r) => r.headers['Authorization'] == 'Bearer new-token');
      expect(retries.map((r) => r.path).toSet(), {'/api/items/1', '/api/items/2'});
    });

    test('refresh 400 Auth.InvalidToken returns refused, clears cookies, signs out with notice', () async {
      final env = createApi();
      await seedRefreshCookie(env.cookies);
      final controller = SessionController(env.api);
      env.adapter.respondJson('/api/auth/refresh-token', {'code': 'Auth.InvalidToken'}, status: 400);

      final result = await env.api.renew();
      expect(result, Renewal.refused);
      expect(await env.api.hasSession(), isFalse);
      expect(controller.state.status, SessionStatus.signedOut);
      expect(controller.state.notice, isNotNull);
      expect(controller.state.notice, isNotEmpty);
    });

    test('refresh connection error or 503 returns unreachable and keeps cookie', () async {
      final env = createApi();
      await seedRefreshCookie(env.cookies);

      env.adapter.failConnection('/api/auth/refresh-token', once: true);
      expect(await env.api.renew(), Renewal.unreachable);
      expect(await env.api.hasSession(), isTrue);

      env.adapter.respondJson('/api/auth/refresh-token', {'message': 'busy'}, status: 503, once: true);
      expect(await env.api.renew(), Renewal.unreachable);
      expect(await env.api.hasSession(), isTrue);
    });
  });

  group('SessionController', () {
    test('start without cookie signs out with no requests', () async {
      final env = createApi();
      final controller = SessionController(env.api);

      await controller.start();
      expect(controller.state.status, SessionStatus.signedOut);
      expect(env.adapter.requests, isEmpty);
    });

    test('start with cookie signs in on ok refresh', () async {
      final env = createApi();
      await seedRefreshCookie(env.cookies);
      final token = makeJwt({'sub': 's-1', 'role': 'Student'});
      env.adapter.respondJson('/api/auth/refresh-token', {'accessToken': token});
      final controller = SessionController(env.api);

      await controller.start();
      expect(controller.state.status, SessionStatus.signedIn);
      expect(controller.state.account?.id, 's-1');
    });

    test('start offline sets unreachable, keeps cookie, then recovers when online', () async {
      final env = createApi();
      await seedRefreshCookie(env.cookies);
      final token = makeJwt({'sub': 's-2', 'role': 'Student'});
      env.adapter.failConnection('/api/auth/refresh-token', once: true);
      env.adapter.respondJson('/api/auth/refresh-token', {'accessToken': token}, once: true);
      final controller = SessionController(env.api);

      await controller.start();
      expect(controller.state.status, SessionStatus.unreachable);
      expect(await env.api.hasSession(), isTrue);

      await controller.start();
      expect(controller.state.status, SessionStatus.signedIn);
      expect(controller.state.account?.id, 's-2');
    });

    test('signIn sends rememberMe true, handles MFA, enrollment required, and teacher rejection', () async {
      final env = createApi();
      final controller = SessionController(env.api);
      final studentToken = makeJwt({'sub': 's-1', 'role': 'Student'});
      final teacherToken = makeJwt({'sub': 't-1', 'role': 'Teacher'});

      env.adapter.respondJson(
        Api.loginPath,
        {'accessToken': studentToken},
        setCookies: ['eduplatform_refresh=r-login; Path=/; HttpOnly'],
        once: true,
      );
      final signedIn = await controller.signIn('  ali@example.com ', 'secret');
      expect(signedIn, isA<SignedIn>());
      expect(env.adapter.requests.last.data, {'email': 'ali@example.com', 'password': 'secret', 'rememberMe': true});
      expect(await env.api.hasSession(), isTrue);

      env.adapter.respondJson(Api.loginPath, {'requiresMfa': true, 'mfaChallengeToken': 'ch-1'}, once: true);
      final mfa = await controller.signIn('ali@example.com', 'secret');
      expect(mfa, isA<NeedsCode>());
      expect((mfa as NeedsCode).challenge, 'ch-1');

      env.adapter.respondJson(Api.loginPath, {'requiresMfa': true, 'mfaEnrollmentRequired': true}, once: true);
      await expectLater(controller.signIn('ali@example.com', 'secret'), throwsA(isA<ApiError>()));

      // Teacher account is rejected, revoke-token is called, and session is not signed in.
      final teacherEnv = createApi();
      final teacherController = SessionController(teacherEnv.api);
      teacherEnv.adapter.respondJson(Api.loginPath, {'accessToken': teacherToken});
      teacherEnv.adapter.respondJson('/api/auth/revoke-token', {'ok': true});
      await expectLater(
        teacherController.signIn('hoca@example.com', 'secret'),
        throwsA(isA<ApiError>().having((e) => e.message, 'message', SessionController.notForThisApp)),
      );
      expect(teacherEnv.adapter.requests.any((r) => r.path == '/api/auth/revoke-token'), isTrue);
      expect(teacherController.state.status, isNot(SessionStatus.signedIn));
    });

    test('verifyCode sends only code or only recoveryCode', () async {
      final env = createApi();
      final controller = SessionController(env.api);
      final token = makeJwt({'sub': 's-1', 'role': 'Student'});
      env.adapter.respondJson('/api/auth/mfa/verify', {'accessToken': token});

      await controller.verifyCode('ch-1', ' 123456 ');
      final codeBody = env.adapter.requests.last.data as Map<String, dynamic>;
      expect(codeBody, {'challengeToken': 'ch-1', 'code': '123456'});
      expect(codeBody.containsKey('recoveryCode'), isFalse);

      await controller.verifyCode('ch-1', ' REC-999 ', recovery: true);
      final recoveryBody = env.adapter.requests.last.data as Map<String, dynamic>;
      expect(recoveryBody, {'challengeToken': 'ch-1', 'recoveryCode': 'REC-999'});
      expect(recoveryBody.containsKey('code'), isFalse);
    });

    test('signOut clears cookies even when server is unreachable', () async {
      final env = createApi();
      await seedRefreshCookie(env.cookies);
      env.api.token = 'access-1';
      env.adapter.failConnection('/api/auth/revoke-token');
      final controller = SessionController(env.api);

      await controller.signOut();
      expect(await env.api.hasSession(), isFalse);
      expect(env.api.token, isNull);
      expect(controller.state.status, SessionStatus.signedOut);
    });

    test('forgotPassword sends product coaching', () async {
      final env = createApi();
      env.adapter.respondJson(Api.forgotPath, {'ok': true});
      final controller = SessionController(env.api);

      await controller.forgotPassword('  ali@example.com ');
      expect(env.adapter.requests.last.path, Api.forgotPath);
      expect(env.adapter.requests.last.data, {'email': 'ali@example.com', 'product': 'coaching'});
    });
  });

  group('Api.errorOf, askUpdate, redirectFor', () {
    test('Api.errorOf exposes 400 message and hides 500 message', () {
      final req = RequestOptions(path: '/api/test');
      final err400 = Api.errorOf(DioException(
        requestOptions: req,
        response: Response(requestOptions: req, statusCode: 400, data: {'message': 'Geçersiz istek.'}),
      ));
      expect(err400.message, 'Geçersiz istek.');
      expect(err400.status, 400);

      final err500 = Api.errorOf(DioException(
        requestOptions: req,
        response: Response(requestOptions: req, statusCode: 500, data: {'message': 'NullReferenceException'}),
      ));
      expect(err500.message, isNot(contains('NullReferenceException')));
      expect(err500.status, 500);
    });

    test('askUpdate calls maxkoc version path and handles true, false, error', () async {
      final env = createApi();
      const path = '/api/notifications/push/apps/maxkoc/version';

      env.adapter.respondJson(path, {'updateRequired': true}, once: true);
      expect(await askUpdate(env.api, version: '0.1.0', platform: 'Android'), isTrue);
      expect(env.adapter.requests.last.path, path);

      env.adapter.respondJson(path, {'updateRequired': false}, once: true);
      expect(await askUpdate(env.api, version: '0.1.0', platform: 'Android'), isFalse);

      env.adapter.failConnection(path, once: true);
      expect(await askUpdate(env.api, version: '0.1.0', platform: 'Android'), isFalse);
    });

    test('a 401 without a session neither renews nor says the session ended', () async {
      final env = createApi();
      final controller = SessionController(env.api);
      await controller.start();
      env.adapter.respondJson('/api/notifications/push/apps/maxkoc/version', {}, status: 401);

      expect(await askUpdate(env.api, version: '0.1.0', platform: 'Android'), isFalse);
      expect(env.adapter.requests.map((r) => r.path), isNot(contains('/api/auth/refresh-token')));
      expect(controller.state.notice, isNull);
    });

    test('redirectFor routes according to session, role, and updateRequired', () {
      const student = Account(id: '1', firstName: 'A', lastName: 'B', email: 'a@b.com', role: UserRole.student);
      const parent = Account(id: '2', firstName: 'C', lastName: 'D', email: 'c@d.com', role: UserRole.parent);

      expect(redirectFor(const SessionState(SessionStatus.starting), '/giris'), '/acilis');
      expect(redirectFor(const SessionState(SessionStatus.starting), '/acilis'), isNull);

      expect(redirectFor(const SessionState(SessionStatus.unreachable), '/bugun'), '/baglanti-yok');
      expect(redirectFor(const SessionState(SessionStatus.unreachable), '/baglanti-yok'), isNull);

      expect(redirectFor(const SessionState(SessionStatus.signedOut), '/giris'), isNull);
      expect(redirectFor(const SessionState(SessionStatus.signedOut), '/sifremi-unuttum'), isNull);
      expect(redirectFor(const SessionState(SessionStatus.signedOut), '/bugun'), '/giris');

      expect(redirectFor(const SessionState(SessionStatus.signedIn, account: student), '/cocuklarim'), '/bugun');
      expect(redirectFor(const SessionState(SessionStatus.signedIn, account: parent), '/plan'), '/cocuklarim');

      expect(redirectFor(const SessionState(SessionStatus.signedIn, account: student), '/bugun', updateRequired: true), '/guncelle');
      expect(redirectFor(const SessionState(SessionStatus.signedOut), '/guncelle', updateRequired: true), isNull);
    });
  });
}
