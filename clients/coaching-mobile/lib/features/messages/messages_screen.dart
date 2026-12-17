import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';
import 'message_api.dart';
import 'unread.dart';

/// "Öğretmen, Elif hakkında" for a parent; a student needs no child's name.
String conversationDetail(String role, String studentName, UserRole? me) => [role, if (me == UserRole.parent && studentName.isNotEmpty) '$studentName hakkında'].where((x) => x.isNotEmpty).join(', ');

String _when(DateTime at) {
  final t = istanbul(at), now = istanbulNow();
  return t.year == now.year && t.month == now.month && t.day == now.day ? clock(t.hour * 60 + t.minute) : dayLabel(t);
}

class MessagesScreen extends ConsumerStatefulWidget {
  const MessagesScreen({super.key});
  @override
  ConsumerState<MessagesScreen> createState() => _MessagesScreenState();
}

class _MessagesScreenState extends ConsumerState<MessagesScreen> {
  final _loader = GlobalKey<LoaderState<ConversationPage>>();
  final _older = <Conversation>[];
  int _page = 1;
  bool _busy = false, _end = false;

  MessageApi get _api => MessageApi(ref.read(apiProvider));

  Future<ConversationPage> _load() async {
    final first = await _api.list(1);
    if (mounted) ref.read(unreadProvider.notifier).refresh();
    _older.clear();
    _page = 1;
    _end = false;
    return first;
  }

  Future<void> _more(List<Conversation> shown) async {
    setState(() => _busy = true);
    try {
      final next = await _api.list(_page + 1);
      if (mounted) {
        setState(() {
          _page++;
          _end = next.items.isEmpty;
          _older.addAll([for (final n in next.items) if (!shown.any((x) => x.id == n.id)) n]);
        });
      }
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _open(String id) async {
    await context.push('/mesajlar/${Uri.encodeComponent(id)}');
    if (mounted) await _loader.currentState?.reload();
  }

  Future<void> _write() async {
    final id = await showModalBottomSheet<String>(context: context, isScrollControlled: true, useSafeArea: true, showDragHandle: true, builder: (_) => const _ContactSheet());
    if (id != null && mounted) await _open(id);
  }

  @override
  Widget build(BuildContext context) {
    ref.listen(messageArrivedProvider, (_, _) => _loader.currentState?.reload());
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Expanded(child: Loader<ConversationPage>(key: _loader, load: _load, isEmpty: (p) => p.items.isEmpty,
          empty: const StateMessage(icon: Icons.chat_bubble_outline_rounded, title: 'Henüz mesajın yok', text: 'Yazışmaların burada görünür. Yazmaya başlamak için “Yeni mesaj” düğmesine dokun.'),
          builder: (context, page) {
            final items = [...page.items, ..._older.where((o) => !page.items.any((p) => p.id == o.id))];
            return ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.fromLTRB(16, 16, 16, 8), children: [
              for (final c in items) Padding(padding: const EdgeInsets.only(bottom: 10), child: _ConversationCard(c, onTap: () => _open(c.id))),
              if (!_end && items.length < page.total) OutlinedButton(onPressed: _busy ? null : () => _more(items), child: Text(_busy ? 'Yükleniyor' : 'Daha eski yazışmalar')),
            ]);
          })),
      Padding(padding: const EdgeInsets.fromLTRB(16, 8, 16, 12), child: FilledButton.icon(onPressed: _write, icon: const Icon(Icons.edit_outlined), label: const Text('Yeni mesaj'))),
    ]);
  }
}

class _ConversationCard extends ConsumerWidget {
  const _ConversationCard(this.c, {required this.onTap});
  final Conversation c;
  final VoidCallback onTap;
  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final p = context.colors;
    final detail = conversationDetail(c.role, c.studentName, ref.watch(sessionProvider).account?.role);
    return Panel(padding: EdgeInsets.zero, child: InkWell(onTap: onTap, child: Padding(padding: const EdgeInsets.all(14), child: Row(children: [
      Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Text(c.name, style: Theme.of(context).textTheme.titleMedium),
        if (detail.isNotEmpty) Text(detail, style: TextStyle(fontSize: 14, color: p.text2)),
        const SizedBox(height: 4),
        Text(c.preview ?? 'Henüz mesaj yok', maxLines: 2, overflow: TextOverflow.ellipsis, style: TextStyle(fontWeight: c.unread > 0 ? FontWeight.w600 : null, color: c.unread > 0 ? p.text : p.text2)),
        if (c.lastAt != null && c.preview != null) Text(_when(c.lastAt!), style: TextStyle(fontSize: 13, color: p.text2)),
      ])),
      if (c.unread > 0) ...[const SizedBox(width: 10), CountBadge(c.unread, label: '${c.unread} okunmamış mesaj')],
    ]))));
  }
}

/// The people this user may write to.
class _ContactSheet extends ConsumerStatefulWidget {
  const _ContactSheet();
  @override
  ConsumerState<_ContactSheet> createState() => _ContactSheetState();
}

class _ContactSheetState extends ConsumerState<_ContactSheet> {
  bool _busy = false;

  Future<void> _choose(Contact c) async {
    if (c.conversationId case final id?) return Navigator.pop(context, id);
    setState(() => _busy = true);
    try {
      final id = await MessageApi(ref.read(apiProvider)).start(c);
      if (mounted) Navigator.pop(context, id);
    } on ApiError catch (e) {
      if (!mounted) return;
      setState(() => _busy = false);
      toast(context, e.message);
    }
  }

  @override
  Widget build(BuildContext context) {
    final me = ref.read(sessionProvider).account?.role;
    return SizedBox(height: MediaQuery.sizeOf(context).height * .6, child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Padding(padding: const EdgeInsets.symmetric(horizontal: 16), child: Semantics(header: true, child: Text('Kime yazacaksın?', style: Theme.of(context).textTheme.titleLarge))),
      const SizedBox(height: 8),
      Expanded(child: Loader<List<Contact>>(load: () => MessageApi(ref.read(apiProvider)).contacts(), isEmpty: (c) => c.isEmpty,
          empty: StateMessage(icon: Icons.person_off_outlined, title: 'Yazabileceğin kimse yok',
              text: me == UserRole.parent ? 'Çocuğun bir öğretmene ya da kuruma bağlandığında burada görünür.' : 'Bir öğretmene bağlandığında burada görünür.'),
          builder: (context, contacts) => ListView(physics: const AlwaysScrollableScrollPhysics(), children: [
            for (final c in contacts)
              ListTile(minTileHeight: 56, enabled: !_busy, title: Text(c.name), subtitle: Text(conversationDetail(c.role, c.studentName, me)), onTap: () => _choose(c)),
          ]))),
    ]));
  }
}
