/// Build-time settings (flutter run --dart-define=...).
class AppConfig {
  /// Gateway address; production is the site's own domain.
  static const apiBaseUrl = String.fromEnvironment('API_BASE_URL', defaultValue: 'https://onalsitetakip.com');
  static const webBaseUrl = String.fromEnvironment('WEB_BASE_URL', defaultValue: 'https://onalsitetakip.com');

  // Firebase (push). Left empty: the app runs without push.
  static const firebaseApiKey = String.fromEnvironment('FIREBASE_API_KEY');
  static const firebaseAppId = String.fromEnvironment('FIREBASE_APP_ID');
  static const firebaseSenderId = String.fromEnvironment('FIREBASE_SENDER_ID');
  static const firebaseProjectId = String.fromEnvironment('FIREBASE_PROJECT_ID');
  static bool get pushConfigured => firebaseApiKey.isNotEmpty && firebaseAppId.isNotEmpty && firebaseProjectId.isNotEmpty;

  /// Debug builds only: a ready access token, for running against a local API without the identity service.
  static const devToken = String.fromEnvironment('DEV_TOKEN');
}
