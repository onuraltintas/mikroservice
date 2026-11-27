import 'package:dio/dio.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

/// Mobil cihaz push token kayıt servisi (Android FCM / iOS APNs).
/// Uygulama giriş yaptığında cihaz token'ını site-management-service'e kaydeder;
/// çıkış yaptığında devre dışı bırakır.
class PushNotificationService {
  PushNotificationService(this._dio);

  final Dio _dio;
  final _storage = const FlutterSecureStorage();
  static const _tokenKey = 'sm_push_device_token';

  int get _platformCode {
    if (kIsWeb) return 3; // Web
    if (defaultTargetPlatform == TargetPlatform.iOS) return 2; // iOS
    return 1; // Android
  }

  /// Firebase Messaging (FCM) token'ı alındığında veya yenilendiğinde backend'e kaydeder.
  Future<void> registerDeviceToken(String pushToken, {String? deviceName}) async {
    final normalized = pushToken.trim();
    if (normalized.isEmpty) return;

    await _storage.write(key: _tokenKey, value: normalized);
    try {
      await _dio.post('/api/site-management/v1/devices/register', data: {
        'pushToken': normalized,
        'platform': _platformCode,
        'deviceName': deviceName ?? (kIsWeb ? 'Web Browser' : defaultTargetPlatform.name),
      });
    } catch (_) {
      // Çevrimdışı veya önizleme modunda sessizce atla
    }
  }

  /// Çıkış yapılırken cihazın push kaydını kapatır.
  Future<void> unregisterCurrentDevice() async {
    final token = await _storage.read(key: _tokenKey);
    if (token == null || token.isEmpty) return;

    try {
      await _dio.delete('/api/site-management/v1/devices/unregister', queryParameters: {
        'pushToken': token,
      });
    } catch (_) {
      // ignore
    }
    await _storage.delete(key: _tokenKey);
  }
}
