import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';
import 'parent_api.dart';

typedef _Row = ({ChildLink link, Part<ChildAccess> access, Part<ChildFees> fees});

/// Subscription and fees of the children, for reading only: nothing is bought or paid in the app.
class FeesScreen extends ConsumerWidget {
  const FeesScreen({super.key});

  Future<List<_Row>> _load(WidgetRef ref) async {
    final api = ParentApi(ref.read(apiProvider));
    final rows = await Future.wait([for (final link in await api.links()) if (link.visible) _row(api, link)]);
    final all = [for (final r in rows) ?r];
    // Without a connection every part fails the same way: one message for the whole page.
    if (all.isNotEmpty && all.every((r) => r.fees.error != null && r.access.error != null)) throw all.first.fees.error!;
    return all;
  }

  static Future<_Row?> _row(ParentApi api, ChildLink link) async {
    try {
      final parts = await Future.wait<Object>([Part.of(api.access(link.studentId)), Part.of(api.fees(link.studentId))]);
      return (link: link, access: parts[0] as Part<ChildAccess>, fees: parts[1] as Part<ChildFees>);
    } on ApiError {
      // The child stopped sharing: nothing is shown.
      return null;
    }
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) => SubPage(title: 'Ücretler', child: Loader<List<_Row>>(load: () => _load(ref), isEmpty: (rows) => rows.isEmpty,
      empty: const StateMessage(icon: Icons.receipt_long_outlined, title: 'Gösterilecek ücret yok', text: 'Koçluk bilgisini seninle paylaşan bir çocuğun olduğunda ücretleri burada görünür.'),
      builder: (context, rows) => ListView.separated(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), itemCount: rows.length,
          separatorBuilder: (_, _) => const SizedBox(height: 12), itemBuilder: (context, i) => _card(context, rows[i]))));

  Widget _card(BuildContext context, _Row row) {
    final c = context.colors, access = row.access.value, fees = row.fees.value;
    final muted = TextStyle(color: c.text2);
    return Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Semantics(header: true, child: Text(row.link.name, style: Theme.of(context).textTheme.titleMedium)),
      const SizedBox(height: 10),
      const Text('Koçluk aboneliği', style: TextStyle(fontWeight: FontWeight.w700)),
      Text(switch (access) {
        null => 'Abonelik bilgisi yüklenemedi.',
        _ when !access.enforced => '${row.link.first} Koçluk’u şu an kullanabiliyor; bir ödeme gerekmiyor.',
        _ when access.has => [access.plan ?? 'Etkin', if (access.until != null) '${_date(istanbul(access.until!))} tarihine kadar'].join(', '),
        _ => 'Etkin bir Koçluk aboneliği yok.',
      }, style: muted),
      const SizedBox(height: 14),
      const Text('Koçluk ücretleri', style: TextStyle(fontWeight: FontWeight.w700)),
      if (fees == null)
        Text('Ücret bilgisi yüklenemedi.', style: muted)
      else if (fees.agreements.isEmpty && fees.balance <= 0)
        Text('Kayıtlı bir ücret yok.', style: muted)
      else ...[
        Text('Kalan: ${lira(fees.balance)}', style: const TextStyle(fontWeight: FontWeight.w600)),
        if (fees.overdue > 0) Text('Gecikmiş: ${lira(fees.overdue)}', style: TextStyle(fontWeight: FontWeight.w600, color: c.danger)),
        for (final a in fees.agreements) ...[
          const Divider(height: 24),
          Text(a.title, style: const TextStyle(fontWeight: FontWeight.w600)),
          Text(a.cancelled ? 'İptal edildi' : 'Toplam ${lira(a.total)}, ${a.balance > 0 ? 'kalan ${lira(a.balance)}' : 'tamamı ödendi'}', style: muted),
          if (!a.cancelled)
            for (final i in a.open)
              Padding(padding: const EdgeInsets.only(top: 6), child: Text('${_date(i.due)}: ${lira(i.balance)}${i.late ? ', gecikti' : ''}', style: TextStyle(color: i.late ? c.danger : c.text))),
        ],
        if (fees.total > fees.agreements.length) ...[const SizedBox(height: 10), Text('Diğer ücretler web’de görünür.', style: muted)],
      ],
    ]));
  }

  static String _date(DateTime d) => '${dayMonth(d)} ${d.year}';
}
