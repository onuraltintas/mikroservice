import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/cache.dart';
import '../../core/dates.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';
import 'parent_api.dart';

/// What the child's institution announced to the parents. Reading the list marks it as read on the server.
class AnnouncementsScreen extends ConsumerStatefulWidget {
  const AnnouncementsScreen({super.key});
  @override
  ConsumerState<AnnouncementsScreen> createState() => _AnnouncementsScreenState();
}

class _AnnouncementsScreenState extends ConsumerState<AnnouncementsScreen> {
  final _older = <Announcement>[];
  int _page = 1;
  bool _busy = false, _end = false;

  Future<Loaded<AnnouncementPage>> _load() async {
    final first = await loadCached<AnnouncementPage>(ref.read(cacheProvider), ref.read(sessionProvider).account?.id, 'duyurular',
        () => ParentApi(ref.read(apiProvider)).announcements(1), AnnouncementPage.fromJson);
    _older.clear();
    _page = 1;
    _end = false;
    return first;
  }

  Future<void> _more(List<Announcement> shown) async {
    setState(() => _busy = true);
    try {
      final next = AnnouncementPage.fromJson(await ParentApi(ref.read(apiProvider)).announcements(_page + 1));
      if (mounted) {
        setState(() {
          _page++;
          _end = next.items.isEmpty;
          // One sent in between moves the pages by one: a repeated row is left out.
          _older.addAll([for (final n in next.items) if (!shown.any((x) => x.id == n.id)) n]);
        });
      }
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => Loader<Loaded<AnnouncementPage>>(load: _load, isEmpty: (d) => d.data.items.isEmpty,
      empty: const StateMessage(icon: Icons.campaign_outlined, title: 'Henüz duyuru yok', text: 'Kurum bir duyuru gönderdiğinde burada görünür.'),
      builder: (context, loaded) {
        final items = [...loaded.data.items, ..._older];
        final more = !loaded.fromCache && !_end && items.length < loaded.data.total;
        return ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), children: [
          if (loaded.savedAt != null) Padding(padding: const EdgeInsets.only(bottom: 10), child: OfflineNote(loaded.savedAt!)),
          for (final a in items) Padding(padding: const EdgeInsets.only(bottom: 10), child: _card(context, a)),
          if (more) OutlinedButton(onPressed: _busy ? null : () => _more(items), child: Text(_busy ? 'Yükleniyor' : 'Daha eski duyurular')),
        ]);
      });

  Widget _card(BuildContext context, Announcement a) => Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        if (a.isNew) Text('Yeni', style: TextStyle(fontSize: 13, fontWeight: FontWeight.w700, color: context.colors.brandText)),
        Semantics(header: true, child: Text(a.title, style: Theme.of(context).textTheme.titleMedium)),
        const SizedBox(height: 4),
        Text(a.body),
        const SizedBox(height: 8),
        Text([a.institution, if (a.sentAt != null) istanbulDateTime(a.sentAt!)].where((x) => x.isNotEmpty).join(', '), style: TextStyle(fontSize: 14, color: context.colors.text2)),
      ]));
}
