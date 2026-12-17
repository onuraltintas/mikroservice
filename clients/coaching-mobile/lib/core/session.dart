import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'api.dart';

enum UserRole { student, parent }

/// Who the access token belongs to. Null role: an account this app has no screens for (teacher, institution).
@immutable
class Account {
  const Account({required this.id, required this.firstName, required this.lastName, required this.email, required this.role});
  final String id, firstName, lastName, email;
  final UserRole? role;
  String get fullName => '$firstName $lastName'.trim();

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
          role: roles.contains('Student') ? UserRole.student : roles.contains('Parent') ? UserRole.parent : null);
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

final apiProvider = Provider<Api>((ref) => throw UnimplementedError('overridden in main'));
final sessionProvider = StateNotifierProvider<SessionController, SessionState>((ref) => SessionController(ref.read(apiProvider)));

class SessionController extends StateNotifier<SessionState> {
  SessionController(this.api) : super(const SessionState(SessionStatus.starting)) {
    api.onRenewed = _apply;
    api.onSessionEnded = (reason) => state = SessionState(SessionStatus.signedOut,
        notice: _explained.contains(reason.code) ? reason.message : 'Oturumun sona erdi. Tekrar giriş yap.');
  }

  final Api api;
  static const notForThisApp = 'Bu uygulama öğrenciler ve veliler için. Öğretmen ve kurum panelleri web sitesinden açılır.';
  static const _explained = {'Auth.NoRoleForProduct', 'Auth.ProductAccessDenied', 'Auth.UserInactive'};

  /// On start the saved session is renewed; without internet it is kept and the user may try again.
  Future<void> start() async {
    state = const SessionState(SessionStatus.starting);
    try {
      if (!await api.hasSession()) {
        state = const SessionState(SessionStatus.signedOut);
      } else if (await api.renew() == Renewal.unreachable) {
        state = const SessionState(SessionStatus.unreachable);
      }
    } catch (_) {
      state = const SessionState(SessionStatus.signedOut);
    }
  }

  Future<SignInStep> signIn(String email, String password) async {
    final r = await api.post(Api.loginPath, {'email': email.trim(), 'password': password, 'rememberMe': true}) as Json;
    if (r['requiresMfa'] == true) {
      final challenge = r['mfaChallengeToken'];
      if (r['mfaEnrollmentRequired'] == true || challenge is! String) {
        throw const ApiError('Hesabın için iki adımlı doğrulama kurulmalı. Web sitesinden bir kez giriş yapıp kurulumu tamamla.');
      }
      return NeedsCode(challenge);
    }
    return _accept(r);
  }

  Future<SignInStep> verifyCode(String challenge, String code, {bool recovery = false}) async => _accept(await api.post('/api/auth/mfa/verify',
      {'challengeToken': challenge, if (recovery) 'recoveryCode': code.trim() else 'code': code.trim()}) as Json);

  Future<SignInStep> _accept(Json r) async {
    final token = r['accessToken'];
    final account = token is String ? Account.fromToken(token) : null;
    if (account == null) throw const ApiError('Giriş tamamlanamadı. Tekrar dene.');
    if (account.role == null) {
      await _endOnServer();
      throw const ApiError(notForThisApp);
    }
    api.token = token as String;
    state = SessionState(SessionStatus.signedIn, account: account);
    return const SignedIn();
  }

  void _apply(String token) {
    final account = Account.fromToken(token);
    if (account?.role == null) {
      _endOnServer();
      state = const SessionState(SessionStatus.signedOut, notice: notForThisApp);
    } else {
      state = SessionState(SessionStatus.signedIn, account: account);
    }
  }

  /// The product picks the maxkoç e-mail and link.
  Future<void> forgotPassword(String email) => api.post(Api.forgotPath, {'email': email.trim(), 'product': 'coaching'});
  Future<void> resendVerification(String email) => api.post(Api.resendPath, {'email': email.trim(), 'product': 'coaching'});

  Future<void> signOut() async {
    await _endOnServer();
    state = const SessionState(SessionStatus.signedOut);
  }

  /// The session is removed from the phone even when the server cannot be told.
  Future<void> _endOnServer() async {
    try {
      await api.post('/api/auth/revoke-token');
    } catch (_) {}
    await api.forget();
  }
}
