import 'package:firebase_app_check/firebase_app_check.dart';
import 'package:firebase_core/firebase_core.dart';
import 'package:flutter/foundation.dart';

import 'config.dart';

/// Proves to the server that a sign-in comes from this app (Firebase App Check), in place of the web site's CAPTCHA.
class AppCheck {
  static bool _ready = false;

  static Future<void> init() async {
    if (!AppConfig.firebaseConfigured) return;
    try {
      await Firebase.initializeApp(options: const FirebaseOptions(
          apiKey: AppConfig.firebaseApiKey, appId: AppConfig.firebaseAppId,
          messagingSenderId: AppConfig.firebaseSenderId, projectId: AppConfig.firebaseProjectId));
      await FirebaseAppCheck.instance.activate(
          providerAndroid: androidProvider(debugMode: kDebugMode, debugToken: AppConfig.appCheckDebugToken),
          providerApple: kDebugMode ? const AppleDebugProvider() : const AppleAppAttestWithDeviceCheckFallbackProvider());
      _ready = true;
    } catch (e) {
      debugPrint('App Check off: $e');
    }
  }

  /// Play Integrity for store builds. Debug builds, and test APKs given a registered debug token, use the debug provider:
  /// Play Integrity does not vouch for an app installed outside Google Play.
  static AndroidAppCheckProvider androidProvider({required bool debugMode, required String debugToken}) =>
      debugMode || debugToken.isNotEmpty
          ? AndroidDebugProvider(debugToken: debugToken.isEmpty ? null : debugToken)
          : const AndroidPlayIntegrityProvider();

  /// Null when it is not set up or could not be fetched; the server then decides.
  static Future<String?> token() async {
    if (!_ready) return null;
    try {
      return await FirebaseAppCheck.instance.getToken().timeout(const Duration(seconds: 10));
    } catch (e) {
      debugPrint('App Check token: $e');
      return null;
    }
  }
}
