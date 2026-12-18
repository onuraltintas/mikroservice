import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/dates.dart';
import '../../ui/widgets.dart';
import 'guardian_api.dart';

/// What the institutions sent this guardian. Opening one marks it read.
class AnnouncementsScreen extends ConsumerStatefulWidget {
  const AnnouncementsScreen({super.key});
  @override
  ConsumerState<AnnouncementsScreen> createState() => _AnnouncementsScreenState();
}

class _AnnouncementsScreenState extends ConsumerState<AnnouncementsScreen> {
  final _open = <String>{};

  /// Null while the institution has announcements switched off.
  Future<List<Announcement>?> _load() async {
    try {
      return await ref.read(guardianApiProvider).announcements();
    } on ApiError catch (e) {
      if (e.status == 404) return null;
      rethrow;
    }
  }

  void _toggle(Announcement a) {
    setState(() => _open.contains(a.id) ? _open.remove(a.id) : _open.add(a.id));
    if (!a.read) {
      setState(() => a.read = true);
      ref.read(guardianApiProvider).markAnnouncementRead(a.id).catchError((Object _) {});
    }
  }

  @override
  Widget build(BuildContext context) => Loader<List<Announcement>?>(
      load: _load,
      isEmpty: (list) => list == null || list.isEmpty,
      empty: const StateMessage(icon: Icons.campaign_outlined, title: 'Duyuru yok', text: 'Kurumun gönderdiği duyurular burada görünür.'),
      builder: (context, list) => ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), children: [
        for (final a in list!) Padding(padding: const EdgeInsets.only(bottom: 10), child: _card(a)),
      ]));

  Widget _card(Announcement a) {
    final c = context.colors;
    final open = _open.contains(a.id);
    return Panel(padding: EdgeInsets.zero, child: InkWell(onTap: () => _toggle(a), child: Padding(padding: const EdgeInsets.all(14),
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Row(children: [
            if (!a.read) Padding(padding: const EdgeInsets.only(right: 8), child: Text('Yeni', style: TextStyle(fontSize: 13, fontWeight: FontWeight.w700, color: c.brandText))),
            Expanded(child: Text(a.title, style: const TextStyle(fontWeight: FontWeight.w700))),
            Icon(open ? Icons.expand_less_rounded : Icons.expand_more_rounded, color: c.text2, semanticLabel: open ? 'Kapat' : 'Aç'),
          ]),
          Text([a.workspaceName, if (a.sentAt != null) istanbulDateTime(a.sentAt!)].join(' · '), style: TextStyle(fontSize: 13, color: c.text2)),
          if (a.studentNames.isNotEmpty) Text(a.studentNames.join(', '), style: TextStyle(fontSize: 13, color: c.text2)),
          if (open) ...[const SizedBox(height: 8), SelectableText(a.body)],
        ]))));
  }
}
