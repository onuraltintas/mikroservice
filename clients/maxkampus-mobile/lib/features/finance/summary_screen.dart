import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../app/theme.dart';
import '../../core/dates.dart';
import '../../core/money_lock.dart';
import '../../core/view.dart';
import '../../ui/widgets.dart';
import '../guardian/guardian_api.dart' show lessonTime, money;
import '../staff/lesson_api.dart' show dayOf;
import '../staff/today_screen.dart' show StaffCard;
import 'finance_api.dart';

/// The owner's first page: money at a glance (behind the phone's lock) and today's lessons.
class SummaryScreen extends ConsumerStatefulWidget {
  const SummaryScreen({super.key});
  @override
  ConsumerState<SummaryScreen> createState() => _SummaryScreenState();
}

class _SummaryScreenState extends ConsumerState<SummaryScreen> {
  final _loader = GlobalKey<LoaderState<OwnerDay>>();

  Future<void> _open(String id, DateTime startsAt) async {
    await context.push('/ders/$id?gun=${dateOnly(dayOf(startsAt))}');
    if (mounted) _loader.currentState?.reload();
  }

  @override
  Widget build(BuildContext context) {
    final workspace = ref.watch(viewProvider).workspace;
    return Loader<OwnerDay>(key: _loader, load: () => ref.read(financeApiProvider).day(ref.read(viewProvider).workspace!.id), builder: (context, day) {
      final now = DateTime.now().toUtc(), titles = Theme.of(context).textTheme.titleMedium;
      final today = {for (final l in day.lessons) l.id};
      final waiting = [for (final w in day.waiting) if (!today.contains(w.id)) w];
      Widget title(String text) => Padding(padding: const EdgeInsets.fromLTRB(4, 16, 4, 8), child: Semantics(header: true, child: Text(text, style: titles)));
      return ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), children: [
        _money(context, day),
        title('Bugünün dersleri'),
        if (day.lessons.isEmpty) Padding(padding: const EdgeInsets.all(4), child: Text('Bugün için planlanmış ders yok.', style: TextStyle(color: context.colors.text2))),
        for (final l in day.lessons) StaffCard(title: '${lessonTime(l.startsAt, l.endsAt).split(', ').last}  ${l.courseName}',
            subtitle: [?l.groupName, if (workspace?.independent != true) ?l.teacherName, ?l.roomName].join(' · '),
            note: l.note(now), urgent: l.waits(now) || l.status == 'InProgress', onTap: () => _open(l.id, l.startsAt)),
        if (waiting.isNotEmpty) ...[
          title('Önceki günlerden yoklama bekleyenler'),
          for (final w in waiting) StaffCard(title: w.courseName, subtitle: [?w.groupName, istanbulDateTime(w.startsAt)].join(' · '), onTap: () => _open(w.id, w.startsAt)),
        ],
      ]);
    });
  }

  Widget _money(BuildContext context, OwnerDay day) {
    final muted = TextStyle(color: context.colors.text2), big = Theme.of(context).textTheme.headlineSmall;
    if (ref.watch(moneyLockProvider).locked) {
      return Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('Tahsilat ve geciken ödemeler kilitli.', style: muted),
        const SizedBox(height: 8),
        OutlinedButton.icon(onPressed: () => ref.read(moneyLockProvider.notifier).unlock(), icon: const Icon(Icons.lock_open_rounded), label: const Text('Tutarları göster')),
      ]));
    }
    return Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Text('Bu ay alınan', style: muted),
      Text(money(day.collected / 100), style: big),
      const SizedBox(height: 12),
      Text('Geciken', style: muted),
      Text(money(day.overdue / 100), style: big),
      if (day.overdueCount > 0) ...[
        Text('${day.overdueStudents} öğrenci, ${day.overdueCount} taksit', style: muted),
        const SizedBox(height: 8),
        OutlinedButton(onPressed: () => context.go('/odemeler'), child: const Text('Geciken ödemeleri aç')),
      ],
    ]));
  }
}
