import 'dart:convert';
import 'dart:io';

import 'package:crypto/crypto.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:path_provider/path_provider.dart';

import 'api.dart';
import 'files.dart';

/// Data loaded from the server or, when offline, from the last saved response.
class Loaded<T> {
  const Loaded(this.data, {this.savedAt});
  final T data;
  final DateTime? savedAt;
  bool get fromCache => savedAt != null;
}

/// Saves last-seen JSON responses as files keyed by user and logical key.
class ResponseCache {
  ResponseCache([this._dir]);
  final Directory? _dir;

  /// Counts sign-outs: an answer that was asked for before one is not saved after it.
  int generation = 0;

  Future<Directory> _folder() async {
    final dir = _dir ?? Directory('${(await getApplicationSupportDirectory()).path}${Platform.pathSeparator}cache');
    if (!await dir.exists()) await dir.create(recursive: true);
    return dir;
  }

  String _fileName(String userId, String key) => sha256.convert(utf8.encode('$userId|$key')).toString();

  Future<void> write(String userId, String key, dynamic json) async {
    try {
      final dir = await _folder();
      final file = File('${dir.path}${Platform.pathSeparator}${_fileName(userId, key)}');
      await file.writeAsString(jsonEncode({'savedAt': DateTime.now().toUtc().toIso8601String(), 'data': json}));
    } catch (_) {}
  }

  Future<({dynamic data, DateTime savedAt})?> read(String userId, String key) async {
    try {
      final dir = await _folder();
      final file = File('${dir.path}${Platform.pathSeparator}${_fileName(userId, key)}');
      if (!await file.exists()) return null;
      final body = jsonDecode(await file.readAsString()) as Map<String, dynamic>;
      return (data: body['data'], savedAt: DateTime.parse(body['savedAt'] as String));
    } catch (_) {
      return null;
    }
  }

  /// Also removes files that were opened from an assignment.
  Future<void> clear() async {
    generation++;
    try {
      final opened = await openedFilesFolder();
      if (await opened.exists()) await opened.delete(recursive: true);
    } catch (_) {}
    try {
      final dir = _dir ?? Directory('${(await getApplicationSupportDirectory()).path}${Platform.pathSeparator}cache');
      if (!await dir.exists()) return;
      await for (final entry in dir.list()) {
        try {
          await entry.delete(recursive: true);
        } catch (_) {}
      }
    } catch (_) {}
  }
}

final cacheProvider = Provider<ResponseCache>((ref) => ResponseCache());

/// Fetches fresh data and caches it; on offline or 5xx errors returns the last cached copy if available.
Future<Loaded<T>> loadCached<T>(
  ResponseCache cache,
  String? userId,
  String key,
  Future<dynamic> Function() fetch,
  T Function(dynamic) parse,
) async {
  final generation = cache.generation;
  try {
    final raw = await fetch();
    final value = parse(raw);
    if (userId != null && userId.isNotEmpty && generation == cache.generation) await cache.write(userId, key, raw);
    return Loaded(value);
  } on ApiError catch (e) {
    if ((e.status == null || e.status! >= 500) && userId != null && userId.isNotEmpty) {
      final cached = await cache.read(userId, key);
      if (cached != null) {
        try {
          return Loaded(parse(cached.data), savedAt: cached.savedAt);
        } catch (_) {}
      }
    }
    rethrow;
  }
}
