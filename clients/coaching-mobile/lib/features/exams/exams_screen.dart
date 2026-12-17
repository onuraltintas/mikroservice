import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../app/theme.dart';
import '../../core/cache.dart';
import '../../core/dates.dart';
import '../../core/json.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';
import 'exam_api.dart';

class ExamsScreen extends ConsumerStatefulWidget {
  const ExamsScreen({super.key});
  @override
  ConsumerState<ExamsScreen> createState() => _ExamsScreenState();
}

class _ExamsScreenState extends ConsumerState<ExamsScreen> {
  final _loader = GlobalKey<LoaderState<Loaded<ExamOverview>>>();

  Future<Loaded<ExamOverview>> _load() => loadCached<ExamOverview>(ref.read(cacheProvider), ref.read(sessionProvider).account?.id, 'denemeler',
      ExamApi(ref.read(apiProvider)).overviewRaw, ExamOverview.fromJson);

  Future<void> _edit(String path) async {
    if (await context.push<bool>(path) == true) await _loader.currentState?.reload();
  }

  void _open(ExamRow e) => e.own ? _edit('/denemeler/${Uri.encodeComponent(e.id)}') : showModalBottomSheet<void>(context: context, isScrollControlled: true,
      useSafeArea: true, showDragHandle: true, builder: (_) => _ResultSheet(e));

  @override
  Widget build(BuildContext context) => SubPage(title: 'Denemeler', child: Loader<Loaded<ExamOverview>>(key: _loader, load: _load,
      builder: (context, loaded) {
        final d = loaded.data;
        final trend = d.trends.where((t) => t.points.length > 1).firstOrNull;
        final head = <Widget>[
          if (loaded.savedAt != null) OfflineNote(loaded.savedAt!),
          FilledButton.icon(onPressed: loaded.fromCache ? null : () => _edit('/denemeler/yeni'), icon: const Icon(Icons.add_rounded), label: const Text('Sonuç gir')),
          if (trend != null) _TrendCard(trend),
          if (d.exams.isEmpty) const Padding(padding: EdgeInsets.only(top: 24), child: StateMessage(icon: Icons.insights_outlined, title: 'Henüz deneme sonucun yok',
              text: 'Çözdüğün denemenin doğru ve yanlışlarını gir, netini ve gidişini burada gör.')),
        ];
        return ListView.separated(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), itemCount: head.length + d.exams.length,
            separatorBuilder: (_, _) => const SizedBox(height: 12),
            itemBuilder: (_, i) => i < head.length ? head[i] : _ExamCard(d.exams[i - head.length], () => _open(d.exams[i - head.length])));
      }));
}

class _ExamCard extends StatelessWidget {
  const _ExamCard(this.exam, this.onTap);
  final ExamRow exam;
  final VoidCallback onTap;
  @override
  Widget build(BuildContext context) {
    final c = context.colors, e = exam;
    return Panel(padding: EdgeInsets.zero, child: InkWell(onTap: onTap, child: Padding(padding: const EdgeInsets.all(14), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
      Text(e.title, style: Theme.of(context).textTheme.titleMedium),
      const SizedBox(height: 4),
      Wrap(spacing: 12, runSpacing: 4, children: [
        Text(dayMonth(e.date), style: TextStyle(fontSize: 14, color: c.text2)),
        if (e.examName != null) Text(e.examName!, style: TextStyle(fontSize: 14, color: c.brandText, fontWeight: FontWeight.w600)),
        Text('Giren: ${e.sourceLabel}', style: TextStyle(fontSize: 14, color: c.text2)),
      ]),
      const SizedBox(height: 6),
      Wrap(spacing: 12, runSpacing: 4, crossAxisAlignment: WrapCrossAlignment.center, children: [
        Text(e.result, style: TextStyle(fontSize: 17, fontWeight: FontWeight.w700, color: c.text, fontFeatures: const [FontFeature.tabularFigures()])),
        if (e.rank != null && e.participants != null) Text('${e.participants} kişide ${e.rank}.', style: TextStyle(color: c.text2)),
      ]),
    ]))));
  }
}

/// A result entered by the teacher or the institution: to read only.
class _ResultSheet extends StatelessWidget {
  const _ResultSheet(this.exam);
  final ExamRow exam;
  @override
  Widget build(BuildContext context) => SingleChildScrollView(padding: const EdgeInsets.fromLTRB(16, 0, 16, 24), child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Semantics(header: true, child: Text(exam.title, style: Theme.of(context).textTheme.titleLarge)),
        const SizedBox(height: 4),
        Text('${dayMonth(exam.date)}, ${exam.result}', style: TextStyle(color: context.colors.text2)),
        const SizedBox(height: 12),
        if (exam.sections.isEmpty) const Text('Bu sonuç için bölüm bilgisi girilmemiş.'),
        for (final s in exam.sections) Padding(padding: const EdgeInsets.symmetric(vertical: 8), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text('${s.name}: ${decimal(s.net)} net', style: const TextStyle(fontWeight: FontWeight.w600)),
          Text('${s.correct} doğru, ${s.wrong} yanlış, ${s.empty} boş', style: TextStyle(color: context.colors.text2)),
        ])),
      ]));
}

class _TrendCard extends StatelessWidget {
  const _TrendCard(this.trend);
  final ExamTrend trend;
  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    final first = trend.points.first, last = trend.points.last;
    final style = TextStyle(fontSize: 13, color: c.text2);
    return Panel(child: Semantics(container: true, label: '${trend.name} net gidişi: ${trend.points.map((p) => '${dayMonth(p.$1)} ${decimal(p.$2)} net').join(', ')}',
        child: ExcludeSemantics(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          Text('${trend.name} net gidişi', style: Theme.of(context).textTheme.titleMedium),
          const SizedBox(height: 12),
          SizedBox(height: 96, child: CustomPaint(painter: _TrendPainter([for (final p in trend.points) p.$2], c.brand, c.border, c.surface))),
          const SizedBox(height: 8),
          Wrap(alignment: WrapAlignment.spaceBetween, spacing: 12, children: [
            Text('${dayMonth(first.$1)}: ${decimal(first.$2)} net', style: style),
            Text('${dayMonth(last.$1)}: ${decimal(last.$2)} net', style: style.copyWith(color: c.text, fontWeight: FontWeight.w700)),
          ]),
        ]))));
  }
}

/// A net line from zero (or below it, when a net is negative).
class _TrendPainter extends CustomPainter {
  _TrendPainter(this.values, this.line, this.axis, this.hole);
  final List<double> values;
  final Color line, axis, hole;

  @override
  void paint(Canvas canvas, Size size) {
    final low = math.min(0.0, values.reduce(math.min)), high = math.max(low + 1, values.reduce(math.max));
    double y(double v) => 5 + (size.height - 10) * (1 - (v - low) / (high - low));
    final step = (size.width - 12) / (values.length - 1);
    final points = [for (final (i, v) in values.indexed) Offset(6 + i * step, y(v))];
    canvas.drawLine(Offset(0, y(0)), Offset(size.width, y(0)), Paint()..color = axis);
    canvas.drawPath(Path()..addPolygon(points, false), Paint()..color = line..style = PaintingStyle.stroke..strokeWidth = 2.5..strokeJoin = StrokeJoin.round);
    // Many exams: only the last one is marked, so the line stays readable.
    for (final p in points.length > 12 ? [points.last] : points) {
      canvas..drawCircle(p, 4.5, Paint()..color = line)..drawCircle(p, 2, Paint()..color = hole);
    }
  }

  @override
  bool shouldRepaint(_TrendPainter old) => old.values != values || old.line != line;
}
