import 'dart:async';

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

  /// The server ended the session; the error says why.
  void Function(ApiError reason)? onSessionEnded;
  void Function(String token)? onRenewed;
  Future<Renewal>? _renewing;

  static const loginPath = '/api/auth/coaching/login';
  static const forgotPath = '/api/auth/forgot-password';
  static const resendPath = '/api/auth/resend-verification-email';
  static const _proven = {loginPath, forgotPath, resendPath};
  static bool _isAuth(String path) => path.startsWith('/api/auth/');

  Future<void> _onRequest(RequestOptions o, RequestInterceptorHandler h) async {
    if (token != null && !_isAuth(o.path)) o.headers['Authorization'] = 'Bearer $token';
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
    if (o.headers['Authorization'] == null) return h.next(e);
    // Another request may have renewed the session while this one was on its way.
    final renewedMeanwhile = token != null && o.headers['Authorization'] != 'Bearer $token';
    if (!renewedMeanwhile && await renew() != Renewal.ok) return h.next(e);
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
    try {
      final r = await post('/api/auth/refresh-token') as Json;
      token = r['accessToken'] as String;
      onRenewed?.call(token!);
      return Renewal.ok;
    } on ApiError catch (e) {
      // Without internet, or while the server is down, the session is kept.
      if (e.temporary) return Renewal.unreachable;
      await forget();
      onSessionEnded?.call(e);
      return Renewal.refused;
    } on TypeError {
      return Renewal.unreachable;
    }
  }

  Future<bool> hasSession() async {
    final saved = await cookies.loadForRequest(Uri.parse('${dio.options.baseUrl}/api/auth/refresh-token'));
    return saved.any((c) => c.name == 'eduplatform_refresh');
  }

  Future<void> forget() async {
    token = null;
    await cookies.deleteAll();
  }

  Future<dynamic> _send(Future<Response<dynamic>> Function() call) async {
    try {
      return (await call()).data;
    } on DioException catch (e) {
      throw errorOf(e);
    }
  }

  Future<dynamic> get(String path, {Json? query}) => _send(() => dio.get<dynamic>(path, queryParameters: query));
  Future<dynamic> post(String path, [Object? body]) => _send(() => dio.post<dynamic>(path, data: body ?? const <String, dynamic>{}));
  Future<dynamic> put(String path, Object body) => _send(() => dio.put<dynamic>(path, data: body));
  Future<dynamic> delete(String path, [Object? body]) => _send(() => dio.delete<dynamic>(path, data: body));

  static ApiError errorOf(DioException e) {
    final status = e.response?.statusCode;
    if (status == null) {
      return const ApiError('maxkoç’a ulaşılamadı. İnternet bağlantını kontrol edip tekrar dene.');
    }
    final data = e.response?.data;
    final body = data is Map ? data : const <String, dynamic>{};
    final said = body['message'] ?? body['description'];
    final fallback = switch (status) {
      403 => 'Bunu görmek için yetkin yok.',
      404 => 'Aradığın kayıt bulunamadı.',
      429 => 'Çok fazla deneme yapıldı. Biraz bekleyip tekrar dene.',
      >= 500 => 'maxkoç şu anda yanıt veremiyor. Biraz sonra tekrar dene.',
      _ => 'Bir sorun oluştu. Tekrar dene.',
    };
    return ApiError(said is String && said.trim().isNotEmpty && status < 500 ? said : fallback,
        status: status, code: body['code']?.toString());
  }
}
