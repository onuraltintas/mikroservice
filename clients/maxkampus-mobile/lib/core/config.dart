/// Build-time settings (flutter run --dart-define-from-file=config/firebase.json).
class AppConfig {
  static const apiBaseUrl = String.fromEnvironment('API_BASE_URL', defaultValue: 'https://maxkampus.com');
  static const webBaseUrl = String.fromEnvironment('WEB_BASE_URL', defaultValue: 'https://maxkampus.com');
  static const storeUrl = String.fromEnvironment('STORE_URL',
      defaultValue: 'https://play.google.com/store/apps/details?id=com.onalyazilim.maxkampus');

  /// This app's key in the notification service (phones, Firebase project, lowest version).
  static const appKey = 'maxkampus';

  // Firebase. Left empty the app runs without phone notices, and a server that asks for proof of the app refuses its sign-in.
  static const firebaseApiKey = String.fromEnvironment('FIREBASE_API_KEY');
  static const firebaseAppId = String.fromEnvironment('FIREBASE_APP_ID');
  static const firebaseSenderId = String.fromEnvironment('FIREBASE_SENDER_ID');
  static const firebaseProjectId = String.fromEnvironment('FIREBASE_PROJECT_ID');
  // Test APKs installed outside Google Play: a debug token registered in Firebase App Check. Never in a store build.
  static const appCheckDebugToken = String.fromEnvironment('APP_CHECK_DEBUG_TOKEN');
  static bool get firebaseConfigured =>
      firebaseApiKey.isNotEmpty && firebaseAppId.isNotEmpty && firebaseSenderId.isNotEmpty && firebaseProjectId.isNotEmpty;
}
