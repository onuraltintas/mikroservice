import 'dart:async';
import 'dart:io';

import 'package:firebase_core/firebase_core.dart';
import 'package:firebase_messaging/firebase_messaging.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../app/router.dart';
import '../app/shell.dart';
import '../features/messages/message_api.dart';
import '../features/messages/unread.dart';
import '../features/staff/homework_api.dart';
import 'api.dart';
import 'config.dart';
import 'session.dart';
import 'view.dart';

final _uuid = RegExp(r'^[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}$');

const messageType = 'CourseManagement.MessageReceived', attendanceType = 'CourseManagement.AttendanceReminder', submittedType = 'CourseManagement.AssignmentSubmitted';

/// The lesson an attendance reminder is about; its id is "institution/lesson/day".
({String workspace, String lesson, String day})? attendanceNotice(String? id) {
  final parts = (id ?? '').split('/');
  if (parts.length != 3 || !_uuid.hasMatch(parts[0]) || !_uuid.hasMatch(parts[1]) || !RegExp(r'^\d{4}-\d{2}-\d{2}$').hasMatch(parts[2])) return null;
  return (workspace: parts[0], lesson: parts[1], day: parts[2]);
}

/// Where a notice leads; null for one this app has no page for. An id that is not one is never put in a path.
/// A child's notice carries the lesson or homework id, not the child's, so it opens the children list.
String? noticeTarget(AppView? view, String type, String? id) {
  if (view == null) return null;
  final valid = id != null && _uuid.hasMatch(id);
  if (type == messageType) return valid ? '/mesajlar/$id' : '/mesajlar';
  if (view != AppView.guardian) {
    if (type == submittedType) return valid ? '/odev/$id' : null;
    final lesson = type == attendanceType ? attendanceNotice(id) : null;
    return lesson == null ? null : '/ders/${lesson.lesson}?gun=${lesson.day}';
  }
  if (type == 'CourseManagement.GuardianAnnouncement') return '/duyurular';
  return type.startsWith('CourseManagement.Guardian') ? '/cocuklar' : null;
}

/// The pages a notice belongs to, whichever view is open: one about a child is the guardian's, one about a lesson or
/// handed-in homework the staff's.
AppView? viewForNotice(ViewState state, String type) {
  if (state.canBeGuardian && type.startsWith('CourseManagement.Guardian')) return AppView.guardian;
  if (state.isGuardian && (type == attendanceType || type == submittedType)) return state.workspaces.firstOrNull?.view ?? state.view;
  return state.view;
}

/// What the app needs from the phone's push service; replaced in tests.
abstract class PushPort {
  bool get available;
  Future<bool> askPermission();
  Future<String?> token();
  Stream<String> get newTokens;

  /// The data of a notice the user tapped while the app was in the background, and of one that arrived while it was open.
  Stream<Json> get opened;
  Stream<({String text, Json data})> get arrived;
  Future<Json?> launchedWith();

  /// The phone gets nothing more under the current token.
  Future<void> forgetToken();
}

class FirebasePush implements PushPort {
  const FirebasePush();
  FirebaseMessaging get _fcm => FirebaseMessaging.instance;
  @override
  bool get available => AppConfig.firebaseConfigured && Firebase.apps.isNotEmpty;
  @override
  Future<bool> askPermission() async => (await _fcm.requestPermission()).authorizationStatus != AuthorizationStatus.denied;
  @override
  Future<String?> token() => _fcm.getToken();
  @override
  Stream<String> get newTokens => _fcm.onTokenRefresh;
  @override
  Stream<Json> get opened => FirebaseMessaging.onMessageOpenedApp.map((m) => m.data);
  @override
  Stream<({String text, Json data})> get arrived => FirebaseMessaging.onMessage.map((m) => (text: m.notification?.body ?? 'Yeni bir bildiriminiz var.', data: m.data));
  @override
  Future<Json?> launchedWith() async => (await _fcm.getInitialMessage())?.data;
  @override
  Future<void> forgetToken() => _fcm.deleteToken();
}

final pushPortProvider = Provider<PushPort>((ref) => const FirebasePush());
final pushProvider = Provider<PushController>((ref) {
  final controller = PushController(ref);
  ref.onDispose(controller.dispose);
  return controller;
});

/// Shows short messages above whatever page is open.
final messengerKey = GlobalKey<ScaffoldMessengerState>();

/// Registers this phone while someone is signed in, opens the page of a tapped notice, and stops the notices on sign-out.
class PushController {
  PushController(this._ref);
  static const devicesPath = '/api/notifications/push/devices';
  final Ref _ref;
  final _subscriptions = <StreamSubscription<dynamic>>[];
  String? _user, _registered;
  Json? _waiting;
  bool _registering = false;

  /// A new sign-in waits for this, or it would register a token that is about to be deleted.
  Future<void> _forgetting = Future.value();

  PushPort get _port => _ref.read(pushPortProvider);
  Api get _api => _ref.read(apiProvider);

  Future<void> start() async {
    if (!_port.available) return;
    _ref.read(sessionProvider.notifier).beforeSignOut = _unregister;
    _subscriptions
      ..add(_port.opened.listen(open))
      ..add(_port.arrived.listen(_arrived))
      ..add(_port.newTokens.listen((t) { if (_user != null) _send(t); }));
    _ref.listen(sessionProvider, (_, s) => _session(s), fireImmediately: true);
    _ref.listen(viewProvider, (_, _) => _openWaiting());
    _ref.listen(staffProvider, (_, _) => _openWaiting());
    try {
      if (await _port.launchedWith() case final data?) open(data);
    } catch (e) {
      debugPrint('Push launch: $e');
    }
  }

  void dispose() {
    for (final s in _subscriptions) { s.cancel(); }
  }

  void _session(SessionState s) {
    if (s.status == SessionStatus.signedIn) {
      if (_user != s.account?.id) {
        _user = s.account?.id;
        _registered = null;
        register();
      }
      _openWaiting();
    } else if (s.status == SessionStatus.signedOut) {
      _user = _registered = null;
      _waiting = null;
      // Also covers a session the server ended and a sign-out without internet: done again at the next start.
      _forgetting = _port.forgetToken().timeout(const Duration(seconds: 10)).catchError((Object e) => debugPrint('Push token kept: $e'));
    }
  }

  /// Asked again when the app comes back, in case the first try had no internet.
  Future<void> register() async {
    if (!_port.available || _user == null || _registered != null || _registering) return;
    _registering = true;
    try {
      await _forgetting;
      if (await _port.askPermission()) {
        if (await _port.token() case final t?) await _send(t);
      }
    } catch (e) {
      debugPrint('Push registration: $e');
    } finally {
      _registering = false;
    }
  }

  Future<void> _send(String token) async {
    final user = _user;
    if (user == null) return;
    try {
      await _api.post(devicesPath, {'app': AppConfig.appKey, 'token': token, 'platform': Platform.isIOS ? 2 : 1, 'deviceName': Platform.operatingSystem});
      if (_user == user) _registered = token;
    } on ApiError catch (e) {
      debugPrint('Push registration: $e');
    }
  }

  Future<void> _unregister() async {
    final token = _registered;
    if (token == null) return;
    try {
      await _api.delete(devicesPath, {'app': AppConfig.appKey, 'token': token}).timeout(const Duration(seconds: 3));
    } catch (_) {}
  }

  void _arrived(({String text, Json data}) notice) {
    if (_user == null) return;
    if (notice.data['type'] == messageType) {
      _ref.read(messageArrivedProvider.notifier).state++;
      _ref.read(unreadProvider.notifier).refresh();
      // The message appears in the open conversation by itself.
      if (_location == _target(notice.data)) return;
    }
    messengerKey.currentState
      ?..hideCurrentSnackBar()
      ..showSnackBar(SnackBar(content: Text(notice.text), persist: false, duration: const Duration(seconds: 6),
          action: _target(notice.data) == null ? null : SnackBarAction(label: 'Aç', onPressed: () => open(notice.data))));
  }

  String? _target(Json data) => noticeTarget(viewForNotice(_ref.read(viewProvider), '${data['type'] ?? ''}'), '${data['type'] ?? ''}', data['id'] is String ? data['id'] as String : null);
  String get _location {
    final matches = _ref.read(routerProvider).routerDelegate.currentConfiguration;
    return matches.isEmpty ? '' : matches.last.matchedLocation;
  }

  /// The institutions are read after the sign-in; before that it is not known where a notice belongs.
  bool get _ready {
    final session = _ref.read(sessionProvider), staff = _ref.read(staffProvider);
    if (session.status != SessionStatus.signedIn || _ref.read(viewProvider).status != ViewStatus.ready) return false;
    return session.account?.isStaff != true || staff.userId == session.account?.id && (staff.workspaces != null || staff.error != null);
  }

  /// Opens the page now, or when the app is ready if the notice started it.
  void open(Json data) {
    if (_ready) { unawaited(_go(data)); } else { _waiting = data; }
  }

  void _openWaiting() {
    final data = _waiting;
    if (data == null || !_ready) return;
    _waiting = null;
    // The router leaves the start screen in this frame; the page goes on top of the first tab.
    WidgetsBinding.instance.addPostFrameCallback((_) => _go(data));
    WidgetsBinding.instance.scheduleFrame();
  }

  Future<void> _go(Json data) async {
    final user = _user;
    if (_target(data) == null) return;
    final home = await _home('${data['type'] ?? ''}', data['id'] is String ? data['id'] as String : null);
    if (_user != user || !_ready) return;
    final staff = _ref.read(staffProvider.notifier);
    if (home != null && home != _current) unawaited(staff.choose(home));
    final target = _target(data);
    if (target == null || target == _location) return;
    final router = _ref.read(routerProvider);
    // A page goes on top, so Back returns to where the user was; a tab takes its own place.
    tabsOf(_ref.read(viewProvider).view).any((t) => t.path == target) ? router.go(target) : unawaited(router.push(target));
  }

  /// The choice on the screen: an institution's id or [guardianChoice].
  String? get _current {
    final view = _ref.read(viewProvider);
    return view.isGuardian ? guardianChoice : view.workspace?.id;
  }

  /// Whose pages the notice opens: [guardianChoice], an institution's id, or null to stay. A message or homework carries only its
  /// own id, so someone with several places is asked for in each, the one on the screen first.
  Future<String?> _home(String type, String? id) async {
    final view = _ref.read(viewProvider);
    if (type.startsWith('CourseManagement.Guardian')) return view.canBeGuardian ? guardianChoice : null;
    if (type == attendanceType) {
      final workspace = attendanceNotice(id)?.workspace;
      return view.workspaces.any((w) => w.id == workspace) ? workspace : null;
    }
    if (type != messageType && type != submittedType || id == null || !_uuid.hasMatch(id)) return null;
    final places = [for (final w in view.workspaces) w.id, if (view.canBeGuardian && type == messageType) guardianChoice];
    if (places.length < 2) return places.firstOrNull;
    if (places.remove(_current)) places.insert(0, _current!);
    for (final place in places) {
      try {
        if (type == messageType) {
          final list = await MessageApi(_api, workspaceId: place == guardianChoice ? null : place).conversations();
          if (list.any((c) => c.id == id && !c.reviewOnly)) return place;
        } else {
          await HomeworkApi(_api).students(place, id);
          return place;
        }
      } on ApiError catch (_) {}
    }
    return null;
  }
}
