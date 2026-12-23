import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'api.dart';
import 'json.dart';
import 'secure_cookies.dart';
import 'session.dart';

/// Whose pages the app shows. An independent teacher owns their workspace, so they see the owner's pages.
enum AppView { guardian, teacher, owner }

/// An institution (or an independent teacher's own workspace) the account works in.
@immutable
class Workspace {
  const Workspace({required this.id, required this.name, required this.isOwner, this.independent = false, this.readOnly = false, this.seesPay = false});
  final String id, name;

  /// [seesPay]: a teacher whose institution shows them their own pay.
  final bool isOwner, independent, readOnly, seesPay;
  AppView get view => isOwner ? AppView.owner : AppView.teacher;
  String get roleLabel => independent ? 'Bağımsız öğretmen' : isOwner ? 'Kurum sahibi' : 'Öğretmen';

  /// A student's membership is left out: this app has no student pages.
  static List<Workspace> list(dynamic raw) => [
        for (final j in asMaps(raw))
          if (asText(j['id']) case final id? when j['role'] == 'Owner' || j['role'] == 'Teacher')
            Workspace(id: id, name: asText(j['name']) ?? 'Kurum', isOwner: j['role'] == 'Owner', independent: j['type'] == 'IndependentTeacher', readOnly: j['isReadOnly'] == true,
                seesPay: j['role'] == 'Teacher' && j['teachersSeePay'] == true),
      ];
}

enum ViewStatus { loading, ready, failed, noWorkspace }

@immutable
class ViewState {
  const ViewState(this.status, {this.view, this.workspace, this.workspaces = const [], this.canBeGuardian = false, this.error});
  final ViewStatus status;
  final AppView? view;

  /// The institution on the screen; null in the guardian view.
  final Workspace? workspace;
  final List<Workspace> workspaces;
  final bool canBeGuardian;
  final String? error;
  bool get isGuardian => view == AppView.guardian;
  bool get hasChoice => workspaces.length + (canBeGuardian ? 1 : 0) > 1;
}

/// The institutions as last read, and what the user chose on this phone (a workspace id or [guardianChoice]).
@immutable
class StaffState {
  const StaffState({this.userId, this.workspaces, this.choice, this.error});
  final String? userId, choice, error;
  final List<Workspace>? workspaces;
}

const guardianChoice = 'guardian';

/// A guardian who is also staff keeps the guardian pages until they choose an institution.
ViewState resolveView(Account? account, StaffState staff) {
  if (account == null) return const ViewState(ViewStatus.loading);
  final guardian = account.isGuardian;
  if (!account.isStaff) return ViewState(ViewStatus.ready, view: AppView.guardian, canBeGuardian: guardian);
  final mine = staff.userId == account.id;
  final workspaces = mine ? staff.workspaces : null, choice = mine ? staff.choice : null;
  ViewState asGuardian() => ViewState(ViewStatus.ready, view: AppView.guardian, workspaces: workspaces ?? const [], canBeGuardian: true);
  if (guardian && choice == guardianChoice) return asGuardian();
  if (workspaces == null) {
    if (!mine || staff.error == null) return const ViewState(ViewStatus.loading);
    return guardian ? asGuardian() : ViewState(ViewStatus.failed, error: staff.error);
  }
  final chosen = workspaces.where((w) => w.id == choice).firstOrNull;
  if (chosen == null && guardian) return asGuardian();
  final shown = chosen ?? workspaces.firstOrNull;
  if (shown == null) return const ViewState(ViewStatus.noWorkspace);
  return ViewState(ViewStatus.ready, view: shown.view, workspace: shown, workspaces: workspaces, canBeGuardian: guardian);
}

final staffProvider = StateNotifierProvider<StaffController, StaffState>((ref) {
  final controller = StaffController(ref.read(apiProvider));
  ref.listen(_accountProvider, (_, account) => controller.follow(account), fireImmediately: true);
  return controller;
});

final _accountProvider = Provider<Account?>((ref) => ref.watch(sessionProvider.select((s) => s.status == SessionStatus.signedIn ? s.account : null)));
final viewProvider = Provider<ViewState>((ref) => resolveView(ref.watch(_accountProvider), ref.watch(staffProvider)));

class StaffController extends StateNotifier<StaffState> {
  StaffController(this._api) : super(const StaffState());
  static const path = '/api/course-management/v1/me/memberships';
  static const _choiceKey = 'view';
  final Api _api;
  String? _user;

  /// Counts requests, so a late answer does not replace a newer one or another user's.
  int _request = 0;

  /// Nothing is asked for a guardian: their pages do not depend on an institution.
  void follow(Account? account) {
    final user = account != null && account.isStaff ? account.id : null;
    if (user == _user) return;
    _user = user;
    _request++;
    if (user != null) refresh();
  }

  /// Also run when the app comes back: a teacher the institution removed loses its pages. A failed try keeps the last list.
  Future<void> refresh() async {
    final user = _user, request = ++_request;
    if (user == null) return;
    bool current() => mounted && _user == user && _request == request;
    final saved = state.userId == user ? null : await _savedChoice(user);
    if (!current()) return;
    // A choice made while waiting wins over the saved one.
    String? choice() => state.userId == user ? state.choice : saved;
    if (state.userId != user) state = StaffState(userId: user, choice: saved);
    try {
      final workspaces = Workspace.list(await _api.get(path));
      if (current()) state = StaffState(userId: user, workspaces: workspaces, choice: choice());
    } catch (e) {
      if (current() && state.workspaces == null) {
        state = StaffState(userId: user, choice: choice(), error: e is ApiError ? e.message : 'Bir sorun oluştu. Tekrar deneyin.');
      }
    }
  }

  Future<void> choose(String choice) async {
    final user = _user;
    if (user == null) return;
    state = StaffState(userId: user, workspaces: state.userId == user ? state.workspaces : null, choice: choice);
    try {
      await secureStorage.write(key: _choiceKey, value: jsonEncode({'user': user, 'choice': choice}));
    } catch (_) {}
  }

  Future<String?> _savedChoice(String user) async {
    try {
      final saved = asMap(jsonDecode(await secureStorage.read(key: _choiceKey) ?? 'null'));
      return saved?['user'] == user ? asText(saved?['choice']) : null;
    } catch (_) {
      return null;
    }
  }
}
