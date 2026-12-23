import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'api.dart';
import 'cache.dart';
import 'secure_cookies.dart';

/// Guardians, and staff: teachers and institution owners. Which of the two a staff account is depends on the institution (view.dart).
enum UserRole { guardian, staff }

/// Who the access token belongs to. No roles: an account this app has no screens for (a student).
@immutable
class Account {
  const Account({required this.id, required this.firstName, required this.lastName, required this.email, required this.roles});
  final String id, firstName, lastName, email;
  final Set<UserRole> roles;
  bool get isGuardian => roles.contains(UserRole.guardian);
  bool get isStaff => roles.contains(UserRole.staff);
  String get fullName => '$firstName $lastName'.trim();

  Json toJson() => {'id': id, 'firstName': firstName, 'lastName': lastName, 'email': email, 'roles': [for (final r in roles) r.name]};

  static Account? fromJson(Json j) {
    // Versions before staff sign-in saved a single 'role'.
    final id = j['id'], names = j['roles'] is List ? j['roles'] as List : [j['role']];
    final roles = {for (final r in UserRole.values) if (names.contains(r.name)) r};
    if (id is! String || id.isEmpty || roles.isEmpty) return null;
    return Account(
        id: id,
        firstName: j['firstName'] is String ? j['firstName'] as String : '',
        lastName: j['lastName'] is String ? j['lastName'] as String : '',
        email: j['email'] is String ? j['email'] as String : '',
        roles: roles);
  }

  static Account? fromToken(String token) {
    try {
      final claims = jsonDecode(utf8.decode(base64Url.decode(base64Url.normalize(token.split('.')[1])))) as Json;
      final raw = claims['role'] ?? claims['roles'] ?? claims['http://schemas.microsoft.com/ws/2008/06/identity/claims/role'];
      final roles = raw is List ? raw.map((r) => '$r').toSet() : {'$raw'};
      String text(List<String> keys) => keys.map((k) => claims[k]).whereType<String>().firstOrNull ?? '';
      final id = text(['sub', 'id']);
      if (id.isEmpty) return null;
      return Account(
          id: id, firstName: text(['given_name', 'firstName']), lastName: text(['family_name', 'lastName']), email: text(['email', 'unique_name']),
          roles: {
            if (roles.contains('CourseGuardian')) UserRole.guardian,
            if (roles.contains('CourseTeacher') || roles.contains('CourseInstitutionOwner')) UserRole.staff,
          });
    } catch (_) {
      return null;
    }
  }
}

enum SessionStatus { starting, unreachable, signedOut, signedIn }

@immutable
class SessionState {
  const SessionState(this.status, {this.account, this.notice});
  final SessionStatus status;
  final Account? account;

  /// Why the session ended, shown on the sign-in screen.
  final String? notice;
}

/// The answer to a right password: signed in, or a second step with this challenge.
sealed class SignInStep {
  const SignInStep();
}

class SignedIn extends SignInStep {
  const SignedIn();
}

class NeedsCode extends SignInStep {
  const NeedsCode(this.challenge);
  final String challenge;
}

/// Minimal key-value storage for persisting the signed-in account for offline cold starts.
abstract class AccountStore {
  Future<String?> read(String key);
  Future<void> write(String key, String value);
  Future<void> delete(String key);
}

class _SecureAccountStore implements AccountStore {
  const _SecureAccountStore();
  @override
  Future<String?> read(String key) => secureStorage.read(key: key);
  @override
  Future<void> write(String key, String value) => secureStorage.write(key: key, value: value);
  @override
  Future<void> delete(String key) => secureStorage.delete(key: key);
}

final apiProvider = Provider<Api>((ref) => throw UnimplementedError('overridden in main'));
final sessionProvider = StateNotifierProvider<SessionController, SessionState>(
    (ref) => SessionController(ref.read(apiProvider), onForget: () => ref.read(cacheProvider).clear()));

class SessionController extends StateNotifier<SessionState> {
  SessionController(this.api, {Future<void> Function()? onForget, AccountStore? store})
      : _onForget = onForget,
        _store = store ?? const _SecureAccountStore(),
        super(const SessionState(SessionStatus.starting)) {
    api.onRenewed = _apply;
    api.onSessionEnded = (reason) {
      api.expectsSession = false;
      _cleaning = Future.wait([_deleteAccount(), _clearCache()]);
      state = SessionState(SessionStatus.signedOut,
          notice: _explained.contains(reason.code) ? reason.message : 'Oturumunuz sona erdi. Tekrar giriş yapın.');
    };
  }

  final Api api;
  final Future<void> Function()? _onForget;
  final AccountStore _store;

  /// Runs while the session is still open, e.g. to stop this phone's notices.
  Future<void> Function()? beforeSignOut;

  /// Removal of the last user's data; the next sign-in waits for it.
  Future<void> _cleaning = Future.value();
  static const _accountKey = 'account';
  static const notForThisApp = 'Bu uygulama veliler, öğretmenler ve kurum sahipleri için. '
      'Daveti yeni kabul ettiyseniz bir kez maxkampus.com’dan giriş yapıp tekrar deneyin.';
  static const _explained = {'Auth.NoRoleForProduct', 'Auth.ProductAccessDenied', 'Auth.UserInactive'};

  /// On start the saved session is renewed; without internet a saved account opens offline mode, otherwise unreachable.
  Future<void> start() async {
    state = const SessionState(SessionStatus.starting);
    try {
      if (!await api.hasSession()) {
        api.expectsSession = false;
        await _deleteAccount();
        state = const SessionState(SessionStatus.signedOut);
      } else if (await api.renew() == Renewal.unreachable) {
        final saved = await _loadAccount();
        if (saved != null) {
          api.expectsSession = true;
          state = SessionState(SessionStatus.signedIn, account: saved);
        } else {
          state = const SessionState(SessionStatus.unreachable);
        }
      }
    } catch (_) {
      state = const SessionState(SessionStatus.signedOut);
    }
  }

  Future<SignInStep> signIn(String email, String password) async {
    await _cleaning;
    final r = await api.post(Api.loginPath, {'email': email.trim(), 'password': password, 'rememberMe': true}) as Json;
    if (r['requiresMfa'] == true) {
      final challenge = r['mfaChallengeToken'];
      if (r['mfaEnrollmentRequired'] == true || challenge is! String) {
        throw const ApiError('Hesabınız için iki adımlı doğrulama kurulmalı. maxkampus.com’dan bir kez giriş yapıp kurulumu tamamlayın.');
      }
      return NeedsCode(challenge);
    }
    return _accept(r);
  }

  Future<SignInStep> verifyCode(String challenge, String code, {bool recovery = false}) async => _accept(await api.post(Api.mfaPath,
      {'challengeToken': challenge, if (recovery) 'recoveryCode': code.trim() else 'code': code.trim()}) as Json);

  Future<SignInStep> _accept(Json r) async {
    final token = r['accessToken'];
    final account = token is String ? Account.fromToken(token) : null;
    if (account == null) throw const ApiError('Giriş tamamlanamadı. Tekrar deneyin.');
    if (account.roles.isEmpty) {
      await _endOnServer();
      throw const ApiError(notForThisApp);
    }
    api.token = token as String;
    api.expectsSession = true;
    await _saveAccount(account);
    state = SessionState(SessionStatus.signedIn, account: account);
    return const SignedIn();
  }

  void _apply(String token) {
    final account = Account.fromToken(token);
    if (account == null || account.roles.isEmpty) {
      _cleaning = _endOnServer();
      state = const SessionState(SessionStatus.signedOut, notice: notForThisApp);
    } else {
      api.expectsSession = true;
      _saveAccount(account);
      state = SessionState(SessionStatus.signedIn, account: account);
    }
  }

  /// The product picks the maxkampüs e-mail and link.
  Future<void> forgotPassword(String email) => api.post(Api.forgotPath, {'email': email.trim(), 'product': 'course-management'});
  Future<void> resendVerification(String email) => api.post(Api.resendPath, {'email': email.trim(), 'product': 'course-management'});

  Future<void> signOut() async {
    await _revokeAndForget();
    state = const SessionState(SessionStatus.signedOut);
    await (_cleaning = _clearCache());
  }

  /// The session is removed from the phone even when the server cannot be told.
  Future<void> _endOnServer() async {
    await _revokeAndForget();
    await _clearCache();
  }

  Future<void> _revokeAndForget() async {
    // Without this step the token goes at once, so a renewal under way cannot bring the user back.
    if (beforeSignOut case final run?) {
      try {
        await run();
      } catch (_) {}
    }
    await api.signOut();
    await _deleteAccount();
  }

  Future<void> _saveAccount(Account account) async {
    try {
      await _store.write(_accountKey, jsonEncode(account.toJson()));
    } catch (_) {}
  }

  Future<Account?> _loadAccount() async {
    try {
      final raw = await _store.read(_accountKey);
      if (raw == null || raw.isEmpty) return null;
      final decoded = jsonDecode(raw);
      return decoded is Map ? Account.fromJson(Map<String, dynamic>.from(decoded)) : null;
    } catch (_) {
      return null;
    }
  }

  Future<void> _deleteAccount() async {
    try {
      await _store.delete(_accountKey);
    } catch (_) {}
  }

  Future<void> _clearCache() async {
    try {
      await _onForget?.call();
    } catch (_) {}
  }
}
