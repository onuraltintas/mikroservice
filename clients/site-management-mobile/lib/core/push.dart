import 'dart:io';

import 'package:firebase_core/firebase_core.dart';
import 'package:firebase_messaging/firebase_messaging.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter_local_notifications/flutter_local_notifications.dart';

import 'api.dart';
import 'config.dart';

/// Registers this phone for push (FCM) when Firebase is configured at build time; otherwise does nothing.
/// Phones are kept by notification-service for every product (28.11.2026); this app's key there is "site-takip".
class Push {
  static const app = 'site-takip';
  static const _devices = '/api/notifications/push/devices';
  static bool _ready = false;
  static String? _token;
  static void Function(String link)? _onOpen;
  static final _local = FlutterLocalNotificationsPlugin();

  /// 15.12.2026: the phone's notification channels. The server names one in data["channel"]; each rings and vibrates,
  /// and each can be muted on its own in the phone's settings.
  static const channels = <(String id, String name, String description)>[
    ('odemeler', 'Ödemeler ve hatırlatmalar', 'Yeni borç, vade hatırlatması, ödemenin alınması'),
    ('yonetim', 'Yönetim', 'Bekleyen havaleler, yeni üyeler ve yönetime gelen bildirimler'),
    ('talepler', 'Talepler', 'Arıza ve istek bildirimlerindeki gelişmeler'),
    ('duyurular', 'Duyurular', 'Site yönetiminin duyuruları'),
    ('kapi', 'Güvenlik ve kapı', 'Kargo ve ziyaretçi haberleri'),
  ];

  static String channelFor(Map<String, dynamic> data) {
    final c = data['channel'];
    return c is String && channels.any((x) => x.$1 == c) ? c : 'yonetim';
  }

  static Future<void> _initLocal() async {
    if (kIsWeb || !Platform.isAndroid) return;
    try {
      await _local.initialize(
        settings: const InitializationSettings(android: AndroidInitializationSettings('@mipmap/ic_launcher')),
        onDidReceiveNotificationResponse: (r) { final l = r.payload; if (l != null && l.isNotEmpty) _onOpen?.call(l); });
      final android = _local.resolvePlatformSpecificImplementation<AndroidFlutterLocalNotificationsPlugin>();
      for (final (id, name, description) in channels) {
        await android?.createNotificationChannel(AndroidNotificationChannel(id, name,
          description: description, importance: Importance.high, playSound: true, enableVibration: true));
      }
    } catch (e) {
      debugPrint('Local notifications off: $e');
    }
  }

  /// Opens the phone's notification settings for this app (sound, vibration and each channel).
  static Future<void> openSettings() async {
    try { await _local.openAppNotificationSettings(); } catch (_) {}
  }

  static Future<void> init() async {
    await _initLocal();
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
    _onOpen = onOpen;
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
    // While the app is open Firebase shows nothing, so the message is put up here, in its channel, with sound.
    FirebaseMessaging.onMessage.listen((m) {
      final n = m.notification;
      if (n == null || !Platform.isAndroid) return;
      final channel = channelFor(m.data);
      final name = channels.firstWhere((c) => c.$1 == channel).$2;
      _local.show(id: m.hashCode & 0x7fffffff, title: n.title, body: n.body, payload: m.data['link'] as String?,
        notificationDetails: NotificationDetails(android: AndroidNotificationDetails(channel, name,
          importance: Importance.high, priority: Priority.high, styleInformation: BigTextStyleInformation(n.body ?? ''))));
    });
    final initial = await fcm.getInitialMessage();
    final l = initial?.data['link'];
    if (l is String) onOpen(l);
    final launch = await _local.getNotificationAppLaunchDetails();
    final ll = launch?.notificationResponse?.payload;
    if ((launch?.didNotificationLaunchApp ?? false) && ll != null && ll.isNotEmpty) onOpen(ll);
  }

  /// On sign-out the phone stops receiving this user's notifications.
  static Future<void> unregister(Api api) async {
    final t = _token;
    if (!_ready || t == null) return;
    try { await api.delete(_devices, {'app': app, 'token': t}); } catch (_) {}
  }
}
