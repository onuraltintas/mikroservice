import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/json.dart';
import '../../core/session.dart';
import '../../core/view.dart';
import '../../ui/widgets.dart';
import '../guardian/guardian_api.dart' show money;

@immutable
class PayLine {
  PayLine(Json j) : kind = '${j['kind']}', rate = asDouble(j['rate']) ?? 0, quantity = asDouble(j['quantity']) ?? 0, amount = asDouble(j['amount']) ?? 0;
  final String kind;

  /// [quantity]: lessons, hours, the money collected, or the days of the month a monthly pay was in force.
  final double rate, quantity, amount;

  String text(DateTime month) {
    final days = DateTime.utc(month.year, month.month + 1, 0).day;
    return switch (kind) {
      'PerLesson' => '${decimal(quantity)} ders × ${money(rate)}',
      'PerHour' => '${decimal(quantity)} saat × ${money(rate)}',
      'Percent' => 'Alınan ${money(quantity)} × %${decimal(rate)}',
      'Monthly' => quantity >= days ? 'Sabit aylık ${money(rate)}' : 'Sabit aylık ${money(rate)}, $days günün ${decimal(quantity)} günü',
      _ => 'Hakediş',
    };
  }
}

/// A teacher's own month: what it comes to, what was paid and how it was worked out.
@immutable
class PayStatement {
  PayStatement(Json j)
      : earned = asDouble(j['earned']) ?? 0, paid = asDouble(j['paid']) ?? 0, remaining = asDouble(j['remaining']) ?? 0,
        lines = [for (final l in asMaps(j['lines'])) PayLine(l)],
        lessons = [for (final l in asMaps(j['lessons'])) (startsAt: asTime(l['startsAt'])!, minutes: asInt(l['minutes']) ?? 0, course: '${l['courseName'] ?? ''}', group: asText(l['groupName']))],
        payments = [for (final p in asMaps(j['payments'])) (amount: asDouble(p['amount']) ?? 0, paidOn: parseDay('${p['paidOn']}'))];
  final double earned, paid, remaining;
  final List<PayLine> lines;
  final List<({DateTime startsAt, int minutes, String course, String? group})> lessons;
  final List<({double amount, DateTime paidOn})> payments;
}

/// Öğretmenin hakedişi (mobil personel planı M5): read-only, and only while the institution shows it.
class PayScreen extends ConsumerStatefulWidget {
  const PayScreen({super.key});
  @override
  ConsumerState<PayScreen> createState() => _PayScreenState();
}

class _PayScreenState extends ConsumerState<PayScreen> {
  /// The institution the page was opened in, also under a page of another one.
  late final String _workspace;
  late DateTime _month = _thisMonth;
  DateTime get _thisMonth => DateTime.utc(today().year, today().month);

  @override
  void initState() {
    super.initState();
    _workspace = ref.read(viewProvider).workspace!.id;
  }

  Future<PayStatement> _load() async {
    try {
      final raw = asMap(await ref.read(apiProvider).get('/api/course-management/v1/workspaces/$_workspace/me/pay', query: {'month': dateOnly(_month).substring(0, 7)}));
      return PayStatement(asMap(raw?['statement']) ?? const {});
    } on ApiError catch (e) {
      if (e.status != 404) rethrow;
      // 403 also takes a statement that is already shown off the screen.
      throw const ApiError('Kurum hakedişleri öğretmenlere göstermiyor.', status: 403);
    }
  }

  void _move(int months) => setState(() => _month = DateTime.utc(_month.year, _month.month + months));

  @override
  Widget build(BuildContext context) => SubPage(title: 'Hakedişim', child: Column(children: [
        Padding(padding: const EdgeInsets.fromLTRB(8, 4, 8, 0), child: Row(children: [
          IconButton(onPressed: () => _move(-1), icon: const Icon(Icons.chevron_left_rounded), tooltip: 'Önceki ay'),
          Expanded(child: Semantics(liveRegion: true, child: Text(monthYear(_month), textAlign: TextAlign.center, style: Theme.of(context).textTheme.titleMedium))),
          IconButton(onPressed: _month.isBefore(_thisMonth) ? () => _move(1) : null, icon: const Icon(Icons.chevron_right_rounded), tooltip: 'Sonraki ay'),
        ])),
        Expanded(child: Loader<PayStatement>(key: ValueKey(_month), load: _load, builder: _statement)),
      ]));

  Widget _statement(BuildContext context, PayStatement s) {
    final muted = TextStyle(color: context.colors.text2), titles = Theme.of(context).textTheme.titleMedium;
    const bold = TextStyle(fontWeight: FontWeight.w700);
    Widget row(String label, String value, {TextStyle? style}) => Padding(padding: const EdgeInsets.symmetric(vertical: 4), child: Row(
        crossAxisAlignment: CrossAxisAlignment.start, children: [Expanded(child: Text(label)), const SizedBox(width: 12), Flexible(child: Text(value, textAlign: TextAlign.end, style: style))]));
    Widget section(String title, List<Widget> children) => Padding(padding: const EdgeInsets.only(top: 16), child: Panel(child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch, children: [Semantics(header: true, child: Text(title, style: titles)), const SizedBox(height: 4), ...children])));
    return ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), children: [
      Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        // Paid more than earned: an advance, not a debt of the institution.
        Text(s.remaining < 0 ? 'Fazla ödenen (avans)' : 'Kalan', style: muted),
        Text(money(s.remaining.abs()), style: Theme.of(context).textTheme.headlineSmall),
        const SizedBox(height: 8),
        row('Hakediş', money(s.earned), style: bold),
        row('Ödenen', money(s.paid), style: bold),
      ])),
      section('Hesap', [
        for (final line in s.lines) row(line.text(_month), money(line.amount), style: bold),
        if (s.lines.isEmpty) Text('Bu ay için hakediş kuralı yok.', style: muted),
      ]),
      if (s.payments.isNotEmpty) section('Ödemeler', [for (final p in s.payments) row('${dayMonth(p.paidOn)} ${p.paidOn.year}', money(p.amount), style: bold)]),
      if (s.lessons.isNotEmpty) section('Tamamlanan dersler (${s.lessons.length})', [
        for (final l in s.lessons) row('${l.course}, ${l.group ?? 'birebir'}\n${istanbulDateTime(l.startsAt)}', '${l.minutes} dk'),
      ]),
      const SizedBox(height: 16),
      Text('Bir yanlışlık görürseniz kurumunuza bildirin; hakediş ve ödemeleri kurum kaydeder.', style: muted),
    ]);
  }
}
