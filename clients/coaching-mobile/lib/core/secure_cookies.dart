import 'package:cookie_jar/cookie_jar.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

const secureStorage = FlutterSecureStorage(aOptions: AndroidOptions(encryptedSharedPreferences: true));

/// Keeps the refresh cookie in the phone's protected storage, so the session is not a plain file.
class SecureCookieStorage implements Storage {
  const SecureCookieStorage([this._store = secureStorage]);
  final FlutterSecureStorage _store;
  static String _key(String key) => 'cookie:$key';

  @override
  Future<void> init(bool persistSession, bool ignoreExpires) async {}

  /// A key lost with a phone restore cannot be read: the user signs in again.
  @override
  Future<String?> read(String key) async {
    try {
      return await _store.read(key: _key(key));
    } catch (_) {
      await delete(key);
      return null;
    }
  }

  @override
  Future<void> write(String key, String value) => _store.write(key: _key(key), value: value);

  @override
  Future<void> delete(String key) async {
    try {
      await _store.delete(key: _key(key));
    } catch (_) {}
  }

  @override
  Future<void> deleteAll(List<String> keys) async {
    for (final key in keys) {
      await delete(key);
    }
  }
}
