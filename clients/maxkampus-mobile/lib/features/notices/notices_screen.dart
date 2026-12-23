import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/json.dart';
import '../../core/push.dart';
import '../../core/session.dart';
import '../../core/view.dart';
import '../../ui/widgets.dart';

class _Notice {
  _Notice(Json j)
      : id = '${j['id']}', title = '${j['title'] ?? ''}', text = '${j['message'] ?? ''}', type = '${j['type'] ?? ''}',
        related = asText(j['relatedEntityId']), at = asTime(j['createdAt']), read = j['isRead'] == true;
  final String id, title, text, type;
  final String? related;
  final DateTime? at;
  bool read;
}

/// The list behind the phone's notices, also for someone who turned those off.
class NoticesScreen extends ConsumerStatefulWidget {
  const NoticesScreen({super.key});
  static const path = '/api/course-management/notifications', pageSize = 25;
  @override
  ConsumerState<NoticesScreen> createState() => _NoticesScreenState();
}

class _NoticesScreenState extends ConsumerState<NoticesScreen> {
  List<_Notice> _items = const [];
  int _page = 1;
  bool _more = false, _busy = false;

  Api get _api => ref.read(apiProvider);
  Future<List<_Notice>> _fetch(int page) async => [for (final n in asMaps(await _api.get(NoticesScreen.path, query: {'pageNumber': page, 'pageSize': NoticesScreen.pageSize}))) _Notice(n)];

  Future<bool> _load() async {
    final first = await _fetch(1);
    _items = first;
    _page = 1;
    _more = first.length == NoticesScreen.pageSize;
    return true;
  }

  Future<void> _run(Future<void> Function() work) async {
    setState(() => _busy = true);
    try {
      await work();
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _older() => _run(() async {
        final next = await _fetch(_page + 1);
        _page++;
        _more = next.length == NoticesScreen.pageSize;
        _items = [..._items, for (final n in next) if (!_items.any((x) => x.id == n.id)) n];
      });

  Future<void> _readAll() => _run(() async {
        await _api.post('${NoticesScreen.path}/mark-all-as-read');
        for (final n in _items) { n.read = true; }
      });

  void _tap(_Notice n) {
    if (!n.read) {
      setState(() => n.read = true);
      _api.post('${NoticesScreen.path}/${n.id}/mark-as-read').catchError((Object _) => null);
    }
    ref.read(pushProvider).open({'type': n.type, 'id': n.related});
  }

  @override
  Widget build(BuildContext context) => SubPage(title: 'Bildirimler', child: Loader<bool>(load: _load, isEmpty: (_) => _items.isEmpty,
      empty: const StateMessage(icon: Icons.notifications_none_rounded, title: 'Bildiriminiz yok', text: 'Yeni haberler burada görünür.'),
      builder: (context, _) => ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), children: [
        if (_items.any((n) => !n.read)) Align(alignment: Alignment.centerRight, child: TextButton(onPressed: _busy ? null : _readAll, child: const Text('Tümünü okundu say'))),
        for (final n in _items) Padding(padding: const EdgeInsets.only(bottom: 10), child: _card(context, n)),
        if (_more) OutlinedButton(onPressed: _busy ? null : _older, child: Text(_busy ? 'Yükleniyor' : 'Daha eski bildirimler')),
      ])));

  Widget _card(BuildContext context, _Notice n) {
    final c = context.colors;
    final leads = noticeTarget(viewForNotice(ref.read(viewProvider), n.type), n.type, n.related) != null;
    return Panel(padding: EdgeInsets.zero, child: InkWell(onTap: leads || !n.read ? () => _tap(n) : null, child: Padding(padding: const EdgeInsets.all(14), child: Row(children: [
      Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        if (!n.read) Text('Yeni', style: TextStyle(fontSize: 13, fontWeight: FontWeight.w700, color: c.brandText)),
        Text(n.title, style: const TextStyle(fontWeight: FontWeight.w700)),
        if (n.text.isNotEmpty) Text(n.text),
        if (n.at != null) Text(istanbulDateTime(n.at!), style: TextStyle(fontSize: 13, color: c.text2)),
      ])),
      if (leads) Icon(Icons.chevron_right_rounded, color: c.text2),
    ]))));
  }
}
