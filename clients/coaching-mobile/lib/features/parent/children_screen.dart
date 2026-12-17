import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';
import 'parent_api.dart';

typedef _Row = ({ChildLink link, String line, bool open});

class ChildrenScreen extends ConsumerWidget {
  const ChildrenScreen({super.key});

  Future<List<_Row>> _load(WidgetRef ref) async {
    final api = ParentApi(ref.read(apiProvider));
    return Future.wait([for (final link in await api.links()) _row(api, link)]);
  }

  static Future<_Row> _row(ParentApi api, ChildLink link) async {
    if (!link.verified) return (link: link, line: 'Çocuğunun onayını bekliyor.', open: false);
    if (!link.visible) return (link: link, line: link.hiddenText, open: false);
    try {
      return (link: link, line: (await api.week(link.studentId)).line, open: true);
    } on ApiError catch (e) {
      // Sharing was turned off a moment ago.
      return e.status == 403 ? (link: link, line: e.message, open: false) : (link: link, line: 'Durum şu an alınamadı', open: true);
    }
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) => Loader<List<_Row>>(load: () => _load(ref), isEmpty: (rows) => rows.isEmpty,
      empty: const StateMessage(icon: Icons.family_restroom_outlined, title: 'Henüz bağlı bir çocuğun yok',
          text: 'Çocuğundan bir veli kodu oluşturmasını iste ve kodu maxkoç sitesindeki veli panelinde gir. Onayladığında burada görünür.'),
      builder: (context, rows) => ListView.separated(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), itemCount: rows.length,
          separatorBuilder: (_, _) => const SizedBox(height: 10), itemBuilder: (_, i) => _ChildCard(rows[i])));
}

class _ChildCard extends StatelessWidget {
  const _ChildCard(this.row);
  final _Row row;
  @override
  Widget build(BuildContext context) {
    final c = context.colors, link = row.link;
    final content = Padding(padding: const EdgeInsets.all(16), child: Row(children: [
      ExcludeSemantics(child: CircleAvatar(radius: 24, backgroundColor: c.brandSoft,
          child: Text(link.name.characters.first, textScaler: TextScaler.noScaling, style: TextStyle(fontSize: 18, fontWeight: FontWeight.w700, color: c.brandText)))),
      const SizedBox(width: 14),
      Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Text(link.name, style: Theme.of(context).textTheme.titleMedium),
        const SizedBox(height: 2),
        Text(row.line, style: TextStyle(color: c.text2)),
      ])),
      if (row.open) Icon(Icons.chevron_right_rounded, color: c.text2),
    ]));
    return Panel(padding: EdgeInsets.zero, child: row.open
        ? InkWell(onTap: () => context.push('/cocuklarim/${Uri.encodeComponent(link.studentId)}'), child: content)
        : content);
  }
}
