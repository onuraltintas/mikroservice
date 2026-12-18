import 'dart:async';
import 'dart:typed_data';

import 'package:cookie_jar/cookie_jar.dart';
import 'package:dio/dio.dart';
import 'package:dio_cookie_manager/dio_cookie_manager.dart';

import 'app_check.dart';
import 'config.dart';
import 'secure_cookies.dart';

typedef Json = Map<String, dynamic>;

/// Thrown with a sentence the user can read.
class ApiError implements Exception {
  const ApiError(this.message, {this.status, this.code});
  final String message;
  final int? status;
  final String? code;

  /// The server was not reached or could not answer; trying again later may work.
  bool get temporary => status == null || status! >= 500 || status == 429;
  @override
  String toString() => message;
}

enum Renewal { ok, refused, unreachable }

/// The platform API. The access token stays in memory; the refresh token is an httpOnly cookie in protected storage.
class Api {
  Api({Dio? dio, CookieJar? cookies, Future<String?> Function()? appToken})
      : dio = dio ?? Dio(BaseOptions(baseUrl: AppConfig.apiBaseUrl,
            connectTimeout: const Duration(seconds: 10), receiveTimeout: const Duration(seconds: 20))),
        cookies = cookies ?? PersistCookieJar(storage: const SecureCookieStorage()),
        _appToken = appToken ?? AppCheck.token {
    this.dio.interceptors.add(CookieManager(this.cookies));
    this.dio.interceptors.add(InterceptorsWrapper(onRequest: _onRequest, onError: _onError));
  }

  final Dio dio;
  final CookieJar cookies;
  final Future<String?> Function() _appToken;
  String? token;

  /// True while a signed-in session exists (even offline before the access token is fetched).
  bool expectsSession = false;

  /// The server ended the session; the error says why.
  void Function(ApiError reason)? onSessionEnded;
  void Function(String token)? onRenewed;
  Future<Renewal>? _renewing;

  /// Changes when a session ends, so a late answer of the old session cannot touch the next one.
  int _epoch = 0;
  bool _signingOut = false;

  /// maxkampüs keeps its own refresh cookie under this path, apart from the other products.
  static const authBase = '/api/auth/course-management';
  static const loginPath = '$authBase/login';
  static const refreshPath = '$authBase/refresh-token';
  static const revokePath = '$authBase/revoke-token';
  static const mfaPath = '$authBase/mfa/verify';
  static const refreshCookie = 'eduplatform_course_management_refresh';
  static const forgotPath = '/api/auth/forgot-password';
  static const resendPath = '/api/auth/resend-verification-email';
  static const _proven = {loginPath, forgotPath, resendPath};
  static bool _isAuth(String path) => path.startsWith('/api/auth/');

  Future<void> _onRequest(RequestOptions o, RequestInterceptorHandler h) async {
    if (!_isAuth(o.path) && o.extra['noAuth'] != true) {
      if (token == null && expectsSession) {
        final r = await renew();
        if (r == Renewal.unreachable) {
          return h.reject(DioException.connectionError(requestOptions: o, reason: 'offline'));
        }
        if (r == Renewal.refused) {
          return h.reject(DioException(
            requestOptions: o,
            response: Response<dynamic>(requestOptions: o, statusCode: 401),
            type: DioExceptionType.badResponse,
          ));
        }
      }
      o.extra['epoch'] = _epoch;
      if (token != null) o.headers['Authorization'] = 'Bearer $token';
    }
    if (_proven.contains(o.path)) {
      final proof = await _appToken();
      if (proof != null) o.headers['X-Firebase-AppCheck'] = proof;
    }
    h.next(o);
  }

  Future<void> _onError(DioException e, ErrorInterceptorHandler h) async {
    final o = e.requestOptions;
    if (e.response?.statusCode != 401 || _isAuth(o.path) || o.extra['retried'] == true) return h.next(e);
    // Sent without a session (the version check): there is nothing to renew.
    if (o.headers['Authorization'] == null || o.extra['epoch'] != _epoch) return h.next(e);
    // Another request may have renewed the session while this one was on its way.
    final renewedMeanwhile = token != null && o.headers['Authorization'] != 'Bearer $token';
    if (!renewedMeanwhile && await renew() != Renewal.ok || o.extra['epoch'] != _epoch) return h.next(e);
    o.extra['retried'] = true;
    try {
      h.resolve(await dio.fetch<dynamic>(o));
    } on DioException catch (again) {
      h.next(again);
    }
  }

  /// One renewal at a time: the refresh token may be used once.
  Future<Renewal> renew() => _renewing ??= _renew().whenComplete(() => _renewing = null);

  Future<Renewal> _renew() async {
    final epoch = _epoch;
    try {
      final r = await post(refreshPath) as Json;
      if (epoch != _epoch) {
        // Arrived after the sign-out gave up waiting: its cookie must not stay behind.
        if (token == null && !_signingOut) await cookies.deleteAll();
        return Renewal.refused;
      }
      token = r['accessToken'] as String;
      onRenewed?.call(token!);
      return Renewal.ok;
    } on ApiError catch (e) {
      // Without internet, or while the server is down, the session is kept.
      if (e.temporary) return Renewal.unreachable;
      if (epoch != _epoch) return Renewal.refused;
      await forget();
      onSessionEnded?.call(e);
      return Renewal.refused;
    } on TypeError {
      return Renewal.unreachable;
    }
  }

  Future<bool> hasSession() async {
    final saved = await cookies.loadForRequest(Uri.parse('${dio.options.baseUrl}$refreshPath'));
    return saved.any((c) => c.name == refreshCookie);
  }

  /// From here on nothing is sent or renewed for this session.
  void _close() {
    _epoch++;
    token = null;
    expectsSession = false;
  }

  Future<void> forget() async {
    _close();
    await cookies.deleteAll();
  }

  /// Ends the session here at once and on the server if it can be told within a few seconds.
  Future<void> signOut() async {
    _close();
    _signingOut = true;
    try {
      // A renewal on its way brings the newest cookie: that one has to be revoked.
      await _renewing?.timeout(const Duration(seconds: 5));
    } catch (_) {}
    try {
      await post(revokePath).timeout(const Duration(seconds: 5));
    } catch (_) {}
    _signingOut = false;
    await forget();
  }

  Future<dynamic> _send(Future<Response<dynamic>> Function() call) async {
    try {
      return (await call()).data;
    } on DioException catch (e) {
      throw errorOf(e);
    }
  }

  Future<dynamic> get(String path, {Json? query, bool auth = true}) =>
      _send(() => dio.get<dynamic>(path, queryParameters: query, options: auth ? null : Options(extra: const {'noAuth': true})));
  /// For lists whose totals come in headers (X-Unread-Count).
  Future<({dynamic data, Headers headers})> getWithHeaders(String path, {Json? query}) async {
    try {
      final r = await dio.get<dynamic>(path, queryParameters: query);
      return (data: r.data, headers: r.headers);
    } on DioException catch (e) {
      throw errorOf(e);
    }
  }
  Future<dynamic> post(String path, [Object? body, Map<String, String>? headers]) =>
      _send(() => dio.post<dynamic>(path, data: body ?? const <String, dynamic>{}, options: Options(headers: headers)));
  Future<dynamic> put(String path, Object body) => _send(() => dio.put<dynamic>(path, data: body));
  Future<dynamic> delete(String path, [Object? body]) => _send(() => dio.delete<dynamic>(path, data: body));

  /// Sends a file as it is. The server scans it for viruses before answering, so the wait is long.
  Future<dynamic> putBytes(String path, Uint8List bytes, {required String contentType, Map<String, String> headers = const {}, void Function(double)? onProgress, CancelToken? cancel}) =>
      _sendBytes('PUT', path, bytes, contentType, headers, null, onProgress, cancel);
  Future<dynamic> postBytes(String path, Uint8List bytes, {required String contentType, Json? query, void Function(double)? onProgress, CancelToken? cancel}) =>
      _sendBytes('POST', path, bytes, contentType, const {}, query, onProgress, cancel);

  Future<dynamic> _sendBytes(String method, String path, Uint8List bytes, String contentType, Map<String, String> headers, Json? query, void Function(double)? onProgress, CancelToken? cancel) =>
      _send(() => dio.request<dynamic>(path, data: bytes, queryParameters: query, cancelToken: cancel,
          options: Options(method: method, contentType: contentType, headers: {...headers, Headers.contentLengthHeader: bytes.length},
              sendTimeout: const Duration(minutes: 3), receiveTimeout: const Duration(seconds: 90)),
          onSendProgress: (sent, total) { if (total > 0) onProgress?.call(sent / total); }));

  Future<Uint8List> getBytes(String path) async => Uint8List.fromList(await _send(() => dio.get<List<int>>(path,
      options: Options(responseType: ResponseType.bytes, receiveTimeout: const Duration(minutes: 2)))) as List<int>);

  static ApiError errorOf(DioException e) {
    final status = e.response?.statusCode;
    if (status == null) {
      return const ApiError('maxkampüs’e ulaşılamadı. İnternet bağlantınızı kontrol edip tekrar deneyin.');
    }
    final data = e.response?.data;
    final body = data is Map ? data : const <String, dynamic>{};
    String? pick(dynamic v) => v is String && v.trim().isNotEmpty ? v : null;
    final said = pick(body['message']) ?? pick(body['description']) ?? pick(body['error']);
    final fallback = switch (status) {
      403 => 'Bunu görmek için yetkiniz yok.',
      404 => 'Aradığınız kayıt bulunamadı.',
      429 => 'Çok fazla deneme yapıldı. Biraz bekleyip tekrar deneyin.',
      >= 500 => 'maxkampüs şu anda yanıt veremiyor. Biraz sonra tekrar deneyin.',
      _ => 'Bir sorun oluştu. Tekrar deneyin.',
    };
    return ApiError(said != null && status < 500 ? said : fallback,
        status: status, code: body['code']?.toString());
  }
}
