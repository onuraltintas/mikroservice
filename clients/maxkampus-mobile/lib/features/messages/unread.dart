import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api.dart';
import '../../core/session.dart';
import '../../core/view.dart';
import 'message_api.dart';

/// How many conversations of the pages on the screen have something unread: the number on the Mesajlar tab.
final unreadProvider = StateNotifierProvider<UnreadController, int>((ref) {
  final controller = UnreadController(ref.read(apiProvider));
  ref.listen(_inboxProvider, (_, inbox) => controller.follow(inbox), fireImmediately: true);
  return controller;
});

typedef Inbox = ({String user, String? workspace});

final _inboxProvider = Provider<Inbox?>((ref) {
  final view = ref.watch(viewProvider), user = ref.watch(sessionProvider).account?.id;
  return view.status == ViewStatus.ready && user != null ? (user: user, workspace: view.workspace?.id) : null;
});

/// Goes up when a message notice arrives while the app is open, so an open conversation or list reads again.
final messageArrivedProvider = StateProvider<int>((ref) => 0);

class UnreadController extends StateNotifier<int> {
  UnreadController(this._api) : super(0);
  final Api _api;
  Inbox? _inbox;

  void follow(Inbox? inbox) {
    if (inbox == _inbox) return;
    _inbox = inbox;
    if (state != 0) Future.microtask(() { if (mounted && _inbox == inbox) state = 0; });
    if (inbox != null) refresh();
  }

  /// A count that cannot be read leaves the last one; an answer for an earlier user or institution is dropped.
  Future<void> refresh() async {
    final inbox = _inbox;
    if (inbox == null) return;
    try {
      final count = await MessageApi(_api, workspaceId: inbox.workspace).unread();
      if (mounted && _inbox == inbox) state = count;
    } on ApiError catch (_) {}
  }
}
