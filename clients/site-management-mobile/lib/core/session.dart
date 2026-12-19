import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import 'api.dart';
import 'config.dart';
import 'push.dart';
import 'reminders.dart';

/// Property roles as the API numbers them.
class Role {
  static const manager = 1, board = 2, auditor = 3, owner = 4, tenant = 5, staff = 6;
  static const labels = {1: 'Site yöneticisi', 2: 'Yönetim kurulu', 3: 'Denetçi', 4: 'Kat maliki', 5: 'Kiracı', 6: 'Personel'};
}

class SiteRef {
  SiteRef(this.id, this.name, this.roles, this.unitCount);
  final String id;
  final String name;
  final List<int> roles;
  final int unitCount;
}

@immutable
class SessionState {
  const SessionState({this.ready = false, this.token, this.profile, this.sites = const [], this.siteId});
  final bool ready;
  final String? token;
  final Json? profile;
  final List<SiteRef> sites;
  final String? siteId;

  bool get signedIn => token != null;
  bool get profileDone => profile?['isProfileCompleted'] != false;
  SiteRef? get site => sites.where((s) => s.id == siteId).firstOrNull;
  List<int> get roles => site?.roles ?? const [];
  bool has(List<int> r) => roles.any(r.contains);
  bool get isManager => has(const [Role.manager]);
  bool get isBoard => has(const [Role.manager, Role.board]);
  bool get isOversight => has(const [Role.manager, Role.board, Role.auditor]);
  bool get isAuditorOnly => has(const [Role.auditor]) && !isBoard;
  bool get isResident => has(const [Role.owner, Role.tenant]);
  bool get isStaff => has(const [Role.staff]);
  String get firstName => ((profile?['fullName'] as String?) ?? '').split(' ').first;

  SessionState copyWith({bool? ready, String? token, bool clearToken = false, Json? profile, List<SiteRef>? sites, String? siteId}) => SessionState(
        ready: ready ?? this.ready,
        token: clearToken ? null : token ?? this.token,
        profile: clearToken ? null : profile ?? this.profile,
        sites: clearToken ? const [] : sites ?? this.sites,
        siteId: siteId ?? this.siteId,
      );
}

final apiProvider = Provider<Api>((ref) => throw UnimplementedError('overridden in main'));

final sessionProvider = StateNotifierProvider<SessionController, SessionState>((ref) => SessionController(ref.read(apiProvider)));

class SessionController extends StateNotifier<SessionState> {
  SessionController(this.api) : super(const SessionState()) {
    api.onRefresh = refresh;
    api.onSignedOut = () => _signOutLocal();
  }

  final Api api;
  static const _storage = FlutterSecureStorage();
  static const _auth = '/api/auth/site-management';

  /// On start the refresh cookie may still sign the user in.
  Future<void> bootstrap() async {
    final site = await _storage.read(key: 'site');
    if (site != null) state = state.copyWith(siteId: site);
    try {
      if (kDebugMode && AppConfig.devToken.isNotEmpty) {
        api.token = AppConfig.devToken;
        state = state.copyWith(token: api.token);
        await loadAll();
      } else if (await refresh() != null) {
        await loadAll();
      }
    } catch (_) {}
    state = state.copyWith(ready: true);
  }

  Future<String?> refresh() async {
    try {
      final r = await api.post('$_auth/refresh-token') as Json;
      final t = r['accessToken'] as String?;
      api.token = t;
      state = state.copyWith(token: t);
      return t;
    } catch (_) {
      return null;
    }
  }

  Future<void> login(String email, String password) async {
    final r = await api.post('$_auth/login', {'email': email.trim(), 'password': password, 'rememberMe': true}) as Json;
    api.token = r['accessToken'] as String;
    // 19.12.2026: the token, profile and sites appear together. Signed in with no sites loaded yet, the router sent a
    // manager to the join page and left them there once the sites arrived.
    try {
      final profile = await api.get('/api/site-management/v1/me/profile') as Json;
      final sites = await _fetchSites();
      final keep = sites.any((s) => s.id == state.siteId) ? state.siteId : sites.firstOrNull?.id;
      api.propertyId = keep;
      state = state.copyWith(token: api.token, profile: profile, sites: sites, siteId: keep);
    } catch (_) {
      api.token = null;
      rethrow;
    }
  }

  Future<bool> register({required String first, required String last, required String email, required String password, String? phone, String? invite}) async {
    final r = await api.post('$_auth/register', {
      'firstName': first.trim(), 'lastName': last.trim(), 'email': email.trim(), 'password': password,
      if (phone != null && phone.trim().isNotEmpty) 'phone': phone.trim(), if (invite != null) 'inviteToken': invite, 'acceptKvkk': true,
    }) as Json;
    return r['verificationEmail'] != 'notRequired';
  }

  Future<void> forgot(String email) => api.post('$_auth/forgot-password', {'email': email.trim()});

  /// 15.12.2026: the links in the verification and reset e-mails open in the app too.
  Future<void> confirmEmail(String userId, String token) => api.post('$_auth/confirm-email', {'userId': userId, 'token': token});
  Future<void> resetPassword(String email, String token, String password) =>
      api.post('$_auth/reset-password', {'email': email.trim(), 'token': token, 'newPassword': password});

  /// 07.12.2026: an account whose e-mail is not verified yet asks for the link again (same call as the web site).
  Future<void> resendVerification(String email) => api.post('$_auth/resend-verification-email', {'email': email.trim()});

  Future<void> loadAll() async {
    final profile = await api.get('/api/site-management/v1/me/profile') as Json;
    state = state.copyWith(profile: profile);
    await loadSites();
  }

  Future<List<SiteRef>> _fetchSites() async {
    final list = (await api.get('/api/site-management/v1/properties') as List).cast<Json>();
    return list.map((p) => SiteRef(p['id'] as String, p['name'] as String, (p['userRoles'] as List).cast<int>(), p['unitCount'] as int? ?? 0)).toList();
  }

  Future<void> loadSites() async {
    final sites = await _fetchSites();
    final keep = sites.any((s) => s.id == state.siteId) ? state.siteId : sites.firstOrNull?.id;
    state = state.copyWith(sites: sites, siteId: keep);
    api.propertyId = keep;
  }

  Future<void> select(String id) async {
    state = state.copyWith(siteId: id);
    api.propertyId = id;
    await _storage.write(key: 'site', value: id);
  }

  Future<void> completeProfile(String name, String? phone) async {
    final p = await api.put('/api/site-management/v1/me/profile',
        {'fullName': name.trim(), 'phoneNumber': phone?.trim().isEmpty ?? true ? null : phone!.trim(), 'acceptKvkk': true, 'autoAcceptPendingInvitations': true}) as Json;
    state = state.copyWith(profile: p);
    await loadSites();
  }

  Future<void> logout() async {
    await Push.unregister(api);
    await DueReminders.cancelAll();
    try { await api.post('$_auth/revoke-token'); } catch (_) {}
    _signOutLocal();
  }

  void _signOutLocal() {
    api.token = null;
    state = state.copyWith(clearToken: true);
  }
}
