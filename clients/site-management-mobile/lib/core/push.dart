import 'dart:io';

import 'package:firebase_core/firebase_core.dart';
import 'package:firebase_messaging/firebase_messaging.dart';
import 'package:flutter/foundation.dart';

import 'api.dart';
import 'config.dart';

/// Registers this phone for push (FCM) when Firebase is configured at build time; otherwise does nothing.
class Push {
  static bool _ready = false;

  static Future<void> init() async {
    if (!AppConfig.pushConfigured || kIsWeb) return;
    try {
      await Firebase.initializeApp(options: const FirebaseOptions(
        apiKey: AppConfig.firebaseApiKey, appId: AppConfig.firebaseAppId,
        messagingSenderId: AppConfig.firebaseSenderId, projectId: AppConfig.firebaseProjectId));
      _ready = true;
    } catch (e) {
      debugPrint('Push off: $e');
    }
  }

  /// After sign-in: ask permission, send the token, and keep it fresh.
  static Future<void> register(Api api, void Function(String link) onOpen) async {
    if (!_ready) return;
    final fcm = FirebaseMessaging.instance;
    final perm = await fcm.requestPermission();
    if (perm.authorizationStatus == AuthorizationStatus.denied) return;
    Future<void> send(String? t) async {
      if (t == null) return;
      try {
        await api.post('/api/site-management/v1/devices/register',
            {'pushToken': t, 'platform': Platform.isIOS ? 2 : 1, 'deviceName': Platform.operatingSystem});
      } catch (_) {}
    }
    await send(await fcm.getToken());
    fcm.onTokenRefresh.listen(send);
    FirebaseMessaging.onMessageOpenedApp.listen((m) { final l = m.data['link']; if (l is String) onOpen(l); });
    final initial = await fcm.getInitialMessage();
    final l = initial?.data['link'];
    if (l is String) onOpen(l);
  }
}
