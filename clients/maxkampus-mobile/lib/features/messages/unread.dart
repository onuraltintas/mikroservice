import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api.dart';
import '../../core/session.dart';
import '../../core/view.dart';
import 'message_api.dart';

/// How many of the guardian's conversations have something unread: the number on the Mesajlar tab.
final unreadProvider = StateNotifierProvider<UnreadController, int>((ref) {
  final controller = UnreadController(ref.read(apiProvider));
  ref.listen(_guardianProvider, (_, user) => controller.follow(user), fireImmediately: true);
  return controller;
});

final _guardianProvider = Provider<String?>((ref) => ref.watch(viewProvider).isGuardian ? ref.watch(sessionProvider).account?.id : null);

/// Goes up when a message notice arrives while the app is open, so an open conversation or list reads again.
final messageArrivedProvider = StateProvider<int>((ref) => 0);

class UnreadController extends StateNotifier<int> {
  UnreadController(this._api) : super(0);
  final Api _api;
  String? _user;

  void follow(String? user) {
    if (user == _user) return;
    _user = user;
    if (state != 0) Future.microtask(() { if (mounted && _user == user) state = 0; });
    if (user != null) refresh();
  }

  /// A count that cannot be read leaves the last one; an answer for an earlier user is dropped.
  Future<void> refresh() async {
    final user = _user;
    if (user == null) return;
    try {
      final count = await MessageApi(_api).unread();
      if (mounted && _user == user) state = count;
    } on ApiError catch (_) {}
  }
}
