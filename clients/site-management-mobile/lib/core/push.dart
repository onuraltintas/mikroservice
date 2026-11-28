import 'dart:io';

import 'package:firebase_core/firebase_core.dart';
import 'package:firebase_messaging/firebase_messaging.dart';
import 'package:flutter/foundation.dart';

import 'api.dart';
import 'config.dart';

/// Registers this phone for push (FCM) when Firebase is configured at build time; otherwise does nothing.
/// Phones are kept by notification-service for every product (28.11.2026); this app's key there is "site-takip".
class Push {
  static const app = 'site-takip';
  static const _devices = '/api/notifications/push/devices';
  static bool _ready = false;
  static String? _token;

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
      _token = t;
      try {
        await api.post(_devices, {'app': app, 'token': t, 'platform': Platform.isIOS ? 2 : 1, 'deviceName': Platform.operatingSystem});
      } catch (_) {}
    }
    await send(await fcm.getToken());
    fcm.onTokenRefresh.listen(send);
    FirebaseMessaging.onMessageOpenedApp.listen((m) { final l = m.data['link']; if (l is String) onOpen(l); });
    final initial = await fcm.getInitialMessage();
    final l = initial?.data['link'];
    if (l is String) onOpen(l);
  }

  /// On sign-out the phone stops receiving this user's notifications.
  static Future<void> unregister(Api api) async {
    final t = _token;
    if (!_ready || t == null) return;
    try { await api.delete(_devices, {'app': app, 'token': t}); } catch (_) {}
  }
}
