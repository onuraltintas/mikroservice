import 'dart:io';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:package_info_plus/package_info_plus.dart';

import 'api.dart';
import 'config.dart';
import 'session.dart';

/// Whether the server asks this version to be updated. Any doubt (no internet, an older server) counts as no.
final updateRequiredProvider = FutureProvider<bool>((ref) async =>
    askUpdate(ref.read(apiProvider), version: (await PackageInfo.fromPlatform()).version, platform: Platform.isIOS ? 'Ios' : 'Android'));

Future<bool> askUpdate(Api api, {required String version, required String platform}) async {
  try {
    final r = await api.get('/api/notifications/push/apps/${AppConfig.appKey}/version',
        query: {'platform': platform, 'version': version}, auth: false);
    return r is Map && r['updateRequired'] == true;
  } catch (_) {
    return false;
  }
}
