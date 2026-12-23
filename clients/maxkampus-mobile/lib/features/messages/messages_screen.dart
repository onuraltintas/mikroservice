import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/view.dart';
import '../../ui/widgets.dart';
import '../guardian/guardian_api.dart';
import 'message_api.dart';
import 'staff_new_message_screen.dart';
import 'unread.dart';

/// The guardian's or the staff member's conversations, newest first, and the way to start one.
class MessagesScreen extends ConsumerStatefulWidget {
  const MessagesScreen({super.key});
  @override
  ConsumerState<MessagesScreen> createState() => _MessagesScreenState();
}

class _MessagesScreenState extends ConsumerState<MessagesScreen> {
  final _loader = GlobalKey<LoaderState<List<Conversation>?>>();
  late final MessageApi _api = ref.read(messageApiProvider);

  /// Null while messaging is switched off on the server.
  Future<List<Conversation>?> _load() async {
    try {
      final list = await _api.conversations();
      ref.read(unreadProvider.notifier).refresh();
      // The owner opens a teacher's conversation in the web panel, with a reason.
      return [for (final c in list) if (!c.reviewOnly) c];
    } on ApiError catch (e) {
      if (e.status == 404) return null;
      rethrow;
    }
  }

  Future<void> _open(String id) async {
    await context.push('/mesajlar/$id');
    _loader.currentState?.reload();
  }

  Future<void> _new() async {
    final id = await Navigator.of(context).push<String>(MaterialPageRoute(builder: (_) => _api.staff ? const StaffNewMessageScreen() : const NewMessageScreen(), fullscreenDialog: true));
    if (id != null && mounted) await _open(id);
  }

  @override
  Widget build(BuildContext context) {
    ref.listen(messageArrivedProvider, (_, _) => _loader.currentState?.reload());
    final workspace = ref.watch(viewProvider).workspace;
    return Scaffold(
        backgroundColor: Colors.transparent,
        floatingActionButton: workspace?.readOnly == true ? null : FloatingActionButton.extended(onPressed: _new, icon: const Icon(Icons.edit_outlined), label: const Text('Yeni mesaj')),
        body: Loader<List<Conversation>?>(key: _loader, load: _load,
            isEmpty: (list) => list == null || list.isEmpty,
            empty: StateMessage(icon: Icons.chat_bubble_outline_rounded, title: 'Henüz mesaj yok',
                text: _api.staff ? 'Öğrencilerinizin velilerine buradan yazabilirsiniz.' : 'Çocuğunuzla ilgili kuruma ya da öğretmene buradan yazabilirsiniz.'),
            builder: (context, list) => ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.fromLTRB(16, 16, 16, 96), children: [
              for (final c in list!) Padding(padding: const EdgeInsets.only(bottom: 10), child: Panel(padding: EdgeInsets.zero, child: ListTile(
                  minTileHeight: 64, contentPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 4),
                  title: Row(children: [
                    Expanded(child: Text(c.counterpart, style: const TextStyle(fontWeight: FontWeight.w700))),
                    if (c.unread) CountBadge(1, label: 'Okunmamış mesaj var'),
                  ]),
                  subtitle: Text([c.studentName, if (workspace?.isOwner == true && !workspace!.independent) c.institution ? 'Kurum adına' : 'Öğretmen olarak', if (c.lastMessageAt != null) istanbulDateTime(c.lastMessageAt!)].join(' · ')),
                  trailing: Icon(Icons.chevron_right_rounded, color: context.colors.text2),
                  onTap: () => _open(c.id)))),
            ])));
  }
}

/// Picks the child and who to write to, and sends the first message. Pops with the new conversation's id.
class NewMessageScreen extends ConsumerStatefulWidget {
  const NewMessageScreen({super.key});
  @override
  ConsumerState<NewMessageScreen> createState() => _NewMessageScreenState();
}

class _NewMessageScreenState extends ConsumerState<NewMessageScreen> {
  final _body = TextEditingController();
  final _conversationId = newId(), _messageId = newId();
  List<Child> _children = const [];
  List<Target> _targets = const [];
  Child? _child;
  Target? _target;
  bool _busy = false, _loadingTargets = false;
  String? _error;

  @override
  void dispose() {
    _body.dispose();
    super.dispose();
  }

  Future<List<Child>> _load() async {
    _children = await ref.read(guardianApiProvider).children();
    if (_children.length == 1 && _child == null) await _choose(_children.single);
    return _children;
  }

  Future<void> _choose(Child child) async {
    setState(() { _child = child; _target = null; _targets = const []; _loadingTargets = true; _error = null; });
    try {
      final targets = await ref.read(messageApiProvider).targets(child.id);
      if (mounted && _child == child) setState(() { _targets = targets; _target = targets.length == 1 ? targets.single : null; });
    } on ApiError catch (e) {
      if (mounted) setState(() => _error = messageProblem(e));
    } finally {
      if (mounted) setState(() => _loadingTargets = false);
    }
  }

  Future<void> _send() async {
    final body = _body.text.trim();
    if (_child == null || _target == null) return setState(() => _error = 'Öğrenciyi ve kime yazacağınızı seçin.');
    if (body.isEmpty) return setState(() => _error = 'Mesajınızı yazın.');
    FocusScope.of(context).unfocus();
    setState(() { _busy = true; _error = null; });
    try {
      final thread = await ref.read(messageApiProvider).start(id: _conversationId, messageId: _messageId, child: _child!.id, target: _target!, body: body);
      if (mounted) Navigator.of(context).pop(thread.conversation.id);
    } on ApiError catch (e) {
      if (mounted) setState(() => _error = messageProblem(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => SubPage(title: 'Yeni mesaj', child: Loader<List<Child>>(load: _load,
      isEmpty: (c) => c.isEmpty,
      empty: const StateMessage(icon: Icons.family_restroom_outlined, title: 'Bağlı öğrenci yok', text: 'Mesaj yazabilmek için kurumun sizi bir öğrenciye bağlaması gerekir.'),
      builder: (context, children) => ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), children: [
        Text('Öğrenci', style: Theme.of(context).textTheme.titleMedium),
        const SizedBox(height: 8),
        Wrap(spacing: 8, runSpacing: 8, children: [
          for (final c in children) ChoiceChip(label: Text(c.name), selected: _child?.id == c.id, onSelected: _busy ? null : (_) => _choose(c)),
        ]),
        if (_child != null) ...[
          const SizedBox(height: 20),
          Text('Kime', style: Theme.of(context).textTheme.titleMedium),
          const SizedBox(height: 8),
          if (_loadingTargets) const LinearProgressIndicator(semanticsLabel: 'Yükleniyor')
          else if (_targets.isEmpty) Text('Bu öğrenci için yazabileceğiniz kimse yok.', style: TextStyle(color: context.colors.text2))
          else Wrap(spacing: 8, runSpacing: 8, children: [
            for (final t in _targets) ChoiceChip(label: Text(t.label), selected: _target == t, onSelected: _busy ? null : (_) => setState(() => _target = t)),
          ]),
        ],
        const SizedBox(height: 20),
        TextField(controller: _body, minLines: 5, maxLines: 10, maxLength: maxMessageLength, textCapitalization: TextCapitalization.sentences,
            decoration: const InputDecoration(labelText: 'Mesaj', alignLabelWithHint: true)),
        const SizedBox(height: 8),
        if (_error != null) ...[ErrorNote(_error!), const SizedBox(height: 12)],
        BusyButton(label: 'Gönder', busy: _busy, onPressed: _send),
      ])));
}
