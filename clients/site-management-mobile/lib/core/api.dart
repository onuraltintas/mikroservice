import 'package:cookie_jar/cookie_jar.dart';
import 'package:dio/dio.dart';
import 'package:dio_cookie_manager/dio_cookie_manager.dart';
import 'package:flutter/foundation.dart';
import 'package:path_provider/path_provider.dart';

import 'config.dart';

/// Thrown with a sentence the user can read.
class ApiError implements Exception {
  ApiError(this.message, {this.status, this.code});
  final String message;
  final int? status;
  final String? code;
  @override
  String toString() => message;
}

typedef Json = Map<String, dynamic>;

/// The site-management API over the gateway. The access token is kept in memory; the refresh token is an httpOnly cookie
/// kept by a persistent cookie jar, so the user stays signed in across restarts.
class Api {
  Api._(this._dio);

  final Dio _dio;
  String? token;
  String? propertyId;
  Future<String?> Function()? onRefresh;
  void Function()? onSignedOut;

  static bool _ours(String path) => path.startsWith('/api/site-management/') || path.startsWith('/api/notifications/push/') || path.startsWith('/api/notifications/inbox');

  static Future<Api> create() async {
    final dio = Dio(BaseOptions(baseUrl: AppConfig.apiBaseUrl, connectTimeout: const Duration(seconds: 10), receiveTimeout: const Duration(seconds: 20)));
    if (!kIsWeb) {
      // In the browser the refresh cookie is kept by the browser itself.
      final dir = await getApplicationSupportDirectory();
      dio.interceptors.add(CookieManager(PersistCookieJar(storage: FileStorage('${dir.path}/cookies'))));
    }
    final api = Api._(dio);
    dio.interceptors.add(InterceptorsWrapper(
      onRequest: (o, h) {
        // 19.12.2026: the phone's push registration (/api/notifications/push) needs the same token.
        if (api.token != null && _ours(o.path)) o.headers['Authorization'] = 'Bearer ${api.token}';
        h.next(o);
      },
      onError: (e, h) async {
        final req = e.requestOptions;
        if (e.response?.statusCode == 401 && _ours(req.path) && req.extra['retried'] != true && api.onRefresh != null) {
          final t = await api.onRefresh!();
          if (t != null) {
            req.extra['retried'] = true;
            req.headers['Authorization'] = 'Bearer $t';
            try { return h.resolve(await dio.fetch(req)); } catch (_) {}
          } else {
            api.onSignedOut?.call();
          }
        }
        h.next(e);
      },
    ));
    return api;
  }

  /// Screen tests answer the requests themselves (test_screens/).
  @visibleForTesting
  static Api forTesting(Dio dio) => Api._(dio);

  String p(String path) => '/api/site-management/v1/properties/$propertyId$path';

  Future<T> _send<T>(Future<Response<dynamic>> Function() call) async {
    try {
      final r = await call();
      return r.data as T;
    } on DioException catch (e) {
      throw _error(e);
    }
  }

  Future<dynamic> get(String path, {Map<String, dynamic>? query}) => _send(() => _dio.get(path, queryParameters: query));
  Future<dynamic> post(String path, [Object? body]) => _send(() => _dio.post(path, data: body ?? {}));
  Future<dynamic> put(String path, Object body) => _send(() => _dio.put(path, data: body));
  Future<dynamic> patch(String path, Object body) => _send(() => _dio.patch(path, data: body));
  Future<dynamic> delete(String path, [Object? body]) => _send(() => _dio.delete(path, data: body));

  Future<Uint8List> bytes(String path, {Map<String, dynamic>? query}) async {
    try {
      final r = await _dio.get<List<int>>(path, queryParameters: query, options: Options(responseType: ResponseType.bytes));
      return Uint8List.fromList(r.data ?? []);
    } on DioException catch (e) {
      throw _error(e);
    }
  }

  Future<dynamic> upload(String path, String field, List<int> data, String fileName) =>
      _send(() => _dio.post(path, data: FormData.fromMap({field: MultipartFile.fromBytes(data, filename: fileName)})));

  static ApiError _error(DioException e) {
    final status = e.response?.statusCode;
    final data = e.response?.data;
    String? message;
    String? code;
    if (data is Map) {
      message = (data['message'] ?? data['description'] ?? data['title'])?.toString();
      code = data['code']?.toString();
    }
    if (e.type == DioExceptionType.connectionError || e.type == DioExceptionType.connectionTimeout || status == null) {
      message = 'Sunucuya ulaşılamadı. İnternet bağlantınızı kontrol edin.';
    }
    message ??= switch (status) {
      402 => 'Aboneliğin süresi doldu; site salt okunur.',
      403 => 'Bu işlem için yetkiniz yok.',
      404 => 'Kayıt bulunamadı ya da yetkiniz yok.',
      _ => 'Bir sorun oluştu. Lütfen tekrar deneyin.',
    };
    return ApiError(message, status: status, code: code);
  }
}
