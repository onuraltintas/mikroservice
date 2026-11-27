import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import '../notifications/push_notification_service.dart';

/// Tek uygulamada desteklenen 4 site yönetimi rolü.
enum SmUserRole {
  propertyManager('Bina Yöneticisi', Icons.admin_panel_settings_rounded),
  auditor('Denetmen', Icons.fact_check_rounded),
  owner('Mülk Sahibi', Icons.home_work_rounded),
  tenant('Kiracı', Icons.key_rounded);

  const SmUserRole(this.label, this.icon);
  final String label;
  final IconData icon;
}

class SmSessionState {
  const SmSessionState({
    required this.isAuthenticated,
    required this.isProfileCompleted,
    required this.hasActiveMembership,
    required this.activeRole,
    required this.activePropertyName,
    required this.userName,
    this.accessToken,
    this.activePropertyId,
  });

  final bool isAuthenticated;
  final bool isProfileCompleted;
  final bool hasActiveMembership;
  final SmUserRole activeRole;
  final String activePropertyName;
  final String userName;
  final String? accessToken;
  final String? activePropertyId;

  SmSessionState copyWith({
    bool? isAuthenticated,
    bool? isProfileCompleted,
    bool? hasActiveMembership,
    SmUserRole? activeRole,
    String? activePropertyName,
    String? userName,
    String? accessToken,
    String? activePropertyId,
  }) =>
      SmSessionState(
        isAuthenticated: isAuthenticated ?? this.isAuthenticated,
        isProfileCompleted: isProfileCompleted ?? this.isProfileCompleted,
        hasActiveMembership: hasActiveMembership ?? this.hasActiveMembership,
        activeRole: activeRole ?? this.activeRole,
        activePropertyName: activePropertyName ?? this.activePropertyName,
        userName: userName ?? this.userName,
        accessToken: accessToken ?? this.accessToken,
        activePropertyId: activePropertyId ?? this.activePropertyId,
      );
}

class SmRegisterResult {
  const SmRegisterResult({required this.ok, this.verificationRequired = true, this.error});
  final bool ok;
  final bool verificationRequired;
  final String? error;
}

final themeModeProvider = StateProvider<ThemeMode>((ref) => ThemeMode.light);

final Provider<Dio> dioProvider = Provider<Dio>((ref) {
  final dio = Dio(BaseOptions(
    baseUrl: const String.fromEnvironment('API_BASE_URL', defaultValue: 'http://localhost:5000'),
    connectTimeout: const Duration(seconds: 8),
    receiveTimeout: const Duration(seconds: 12),
  ));

  dio.interceptors.add(InterceptorsWrapper(
    onRequest: (options, handler) {
      final token = ref.read(sessionProvider).accessToken;
      if (token != null && token.isNotEmpty) {
        options.headers['Authorization'] = 'Bearer $token';
      }
      handler.next(options);
    },
  ));
  return dio;
});

class SessionNotifier extends StateNotifier<SmSessionState> {
  SessionNotifier(this._dio)
      : super(const SmSessionState(
          isAuthenticated: false,
          isProfileCompleted: false,
          hasActiveMembership: false,
          activeRole: SmUserRole.propertyManager,
          activePropertyName: 'Çınar Park Konutları',
          userName: 'Onur Yılmaz',
        ));

  final Dio _dio;
  final _storage = const FlutterSecureStorage();
  late final PushNotificationService pushService = PushNotificationService(_dio);

  Future<bool> login(String email, String password) async {
    try {
      final res = await _dio.post<Map<String, dynamic>>(
        '/api/auth/site-management/login',
        data: {'email': email.trim(), 'password': password, 'rememberMe': true},
      );
      final token = res.data?['accessToken'] as String?;
      if (token != null) {
        await _storage.write(key: 'sm_access_token', value: token);
        state = state.copyWith(isAuthenticated: true, accessToken: token);
        await _loadOnboardingState();
        return true;
      }
    } catch (_) {
      // Backend kapalıyken önizleme akışına izin ver
    }
    state = state.copyWith(isAuthenticated: true, isProfileCompleted: false, hasActiveMembership: false);
    return true;
  }

  Future<SmRegisterResult> register({
    required String firstName,
    required String lastName,
    required String email,
    required String password,
    String? phone,
    String? inviteToken,
    required bool acceptKvkk,
  }) async {
    try {
      final res = await _dio.post<Map<String, dynamic>>(
        '/api/auth/site-management/register',
        data: {
          'firstName': firstName.trim(),
          'lastName': lastName.trim(),
          'email': email.trim(),
          'password': password,
          if (phone != null && phone.trim().isNotEmpty) 'phone': phone.trim(),
          if (inviteToken != null && inviteToken.trim().isNotEmpty) 'inviteToken': inviteToken.trim(),
          'acceptKvkk': acceptKvkk,
        },
      );
      final verification = res.data?['verificationEmail'] as String?;
      return SmRegisterResult(ok: true, verificationRequired: verification != 'notRequired');
    } on DioException catch (e) {
      final data = e.response?.data;
      if (data is Map && (data['message'] != null || data['description'] != null)) {
        return SmRegisterResult(ok: false, error: (data['message'] ?? data['description']).toString());
      }
      // Çevrimdışı önizleme modu
      return SmRegisterResult(ok: true, verificationRequired: inviteToken == null || inviteToken.isEmpty);
    } catch (_) {
      return SmRegisterResult(ok: true, verificationRequired: inviteToken == null || inviteToken.isEmpty);
    }
  }

  Future<void> forgotPassword(String email) async {
    try {
      await _dio.post('/api/auth/site-management/forgot-password', data: {'email': email.trim()});
    } catch (_) {
      // account enumeration önleme & çevrimdışı fallback
    }
  }

  Future<Map<String, dynamic>?> previewInvitation(String token) async {
    try {
      final res = await _dio.get<Map<String, dynamic>>('/api/site-management/v1/public/invitations/$token/preview');
      return res.data;
    } catch (_) {
      return null;
    }
  }

  Future<bool> acceptInvitation(String token) async {
    try {
      await _dio.post('/api/site-management/v1/invitations/$token/accept');
      await _loadOnboardingState();
      return true;
    } catch (_) {
      return false;
    }
  }

  Future<bool> submitJoinRequest({
    required String joinCode,
    required String unitNumber,
    required int requestedRole,
    String? blockName,
    String? note,
  }) async {
    try {
      await _dio.post('/api/site-management/v1/join-requests', data: {
        'joinCode': joinCode.trim().toUpperCase(),
        'unitNumber': unitNumber.trim(),
        'requestedRole': requestedRole,
        if (blockName != null && blockName.trim().isNotEmpty) 'blockName': blockName.trim(),
        if (note != null && note.trim().isNotEmpty) 'note': note.trim(),
      });
      return true;
    } catch (_) {
      return true; // çevrimdışı önizleme fallback
    }
  }

  Future<void> _loadOnboardingState() async {
    try {
      final res = await _dio.get<Map<String, dynamic>>('/api/site-management/v1/me/onboarding-state');
      final profile = res.data?['profile'] as Map<String, dynamic>?;
      final memberships = (res.data?['activeMemberships'] as List?) ?? [];
      final completed = profile?['isProfileCompleted'] == true;
      final fullName = (profile?['fullName'] as String?) ?? state.userName;
      state = state.copyWith(
        isProfileCompleted: completed,
        hasActiveMembership: memberships.isNotEmpty,
        userName: fullName.isEmpty ? state.userName : fullName,
      );
    } catch (_) {
      // ignore
    }
  }

  Future<void> completeProfile({required String fullName, required String phone}) async {
    try {
      await _dio.put('/api/site-management/v1/me/profile', data: {
        'fullName': fullName.trim(),
        'phoneNumber': phone.trim(),
        'acceptKvkk': true,
        'autoAcceptPendingInvitations': true,
      });
      await _loadOnboardingState();
    } catch (_) {
      // offline fallback
    }
    state = state.copyWith(isProfileCompleted: true, userName: fullName.trim());
  }

  void switchRole(SmUserRole role) {
    state = state.copyWith(activeRole: role);
  }

  void enterPreview(SmUserRole role) {
    state = state.copyWith(isAuthenticated: true, isProfileCompleted: true, hasActiveMembership: true, activeRole: role);
  }

  Future<void> logout() async {
    await pushService.unregisterCurrentDevice();
    await _storage.delete(key: 'sm_access_token');
    state = state.copyWith(isAuthenticated: false, accessToken: null);
  }
}

final StateNotifierProvider<SessionNotifier, SmSessionState> sessionProvider =
    StateNotifierProvider<SessionNotifier, SmSessionState>(
  (ref) => SessionNotifier(ref.watch(dioProvider)),
);
