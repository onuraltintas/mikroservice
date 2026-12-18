import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:cookie_jar/cookie_jar.dart';
import 'package:dio/dio.dart';
import 'package:maxkampus_mobile/core/api.dart';

const baseUrl = 'https://maxkampus.com';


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
  final dio = Dio(BaseOptions(baseUrl: baseUrl))..httpClientAdapter = adapter;
  final cookies = CookieJar();
  final api = Api(dio: dio, cookies: cookies, appToken: () async => appToken);
  return (api: api, adapter: adapter, cookies: cookies);
}
