import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/json.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';
import '../assignments/assignment_api.dart';
import '../assignments/assignments_screen.dart';
import 'parent_api.dart';

class _Page {
  const _Page(this.week, this.adherence, this.plan, this.review, this.assignments);
  final Part<ChildWeek> week;
  final Part<List<AdherenceWeek>> adherence;
  final Part<ChildPlanWeek> plan;
  final Part<ChildReview> review;
  final Part<AssignmentPage> assignments;
}

/// What a parent sees of one child: for reading only.
class ChildScreen extends ConsumerStatefulWidget {
  const ChildScreen({super.key, required this.id});
  final String id;
  @override
  ConsumerState<ChildScreen> createState() => _ChildScreenState();
}

class _ChildScreenState extends ConsumerState<ChildScreen> {
  late String _id = widget.id;
  List<ChildLink> _children = const [];

  ChildLink? get _child => _children.where((c) => c.studentId == _id).firstOrNull;

  Future<_Page> _load(String id) async {
    final api = ParentApi(ref.read(apiProvider));
    final links = await api.links();
    final child = links.where((l) => l.studentId == id && l.verified).firstOrNull;
    if (mounted) setState(() => _children = [for (final l in links) if (l.visible) l]);
    if (child == null) throw const ApiError('Bu çocukla bağlantın yok.', status: 403);
    if (!child.visible) throw ApiError(child.hiddenText, status: 403);
    final parts = await Future.wait<Object>([
      Part.of(api.week(id)), Part.of(api.adherence(id)), Part.of(api.plan(id)), Part.of(api.review(id)), Part.of(api.assignments(id, 1)),
    ]);
    final week = parts[0] as Part<ChildWeek>;
    // The connection was lost on the way: one message for the whole page.
    if (week.error case final e? when e.status == null) throw e;
    return _Page(week, parts[1] as Part<List<AdherenceWeek>>, parts[2] as Part<ChildPlanWeek>, parts[3] as Part<ChildReview>, parts[4] as Part<AssignmentPage>);
  }

  @override
  Widget build(BuildContext context) => SubPage(title: _child?.name ?? 'Çocuğum', child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        if (_children.length > 1)
          Padding(padding: const EdgeInsets.fromLTRB(16, 4, 16, 4), child: Wrap(spacing: 8, runSpacing: 4, children: [
            for (final c in _children) ChoiceChip(label: Text(c.first), selected: c.studentId == _id, onSelected: (_) => setState(() => _id = c.studentId)),
          ])),
        Expanded(child: Loader<_Page>(key: ValueKey(_id), load: () => _load(_id), builder: (context, page) {
          final name = _child?.first ?? 'Çocuğun';
          return ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.fromLTRB(16, 8, 16, 24), children: [
            _week(context, page.week),
            if (page.week.value case final w? when w.attention.isNotEmpty) _Section('Dikkat', [for (final text in w.attention) _IconLine(Icons.info_outline_rounded, text)]),
            _PlanSection(key: ObjectKey(page.plan), id: _id, name: name, first: page.plan),
            _adherence(page.adherence),
            if (page.review.value case final r? when !r.isEmpty) _review(context, r),
            _AssignmentSection(key: ObjectKey(page.assignments), id: _id, name: name, first: page.assignments),
          ]);
        })),
      ]));

  Widget _week(BuildContext context, Part<ChildWeek> part) {
    final w = part.value, c = context.colors;
    if (w == null) return const _Section('Bu hafta', [_Muted('Bu haftanın özeti şu an yüklenemedi.')]);
    return _Section('Bu hafta', [
      if (w.planned == 0)
        const _Muted('Bu hafta planlı görev yok.')
      else ...[
        Text('${w.completed}/${w.planned} görev tamamlandı', style: const TextStyle(fontSize: 18, fontWeight: FontWeight.w700)),
        const SizedBox(height: 8),
        _Bar(w.completed, w.planned),
      ],
      if (w.session != null) _IconLine(Icons.event_outlined, 'Sıradaki seans: ${w.session}'),
      if (w.exam != null) _IconLine(Icons.flag_outlined, 'Sınava kalan: ${w.exam}'),
      if (w.overdue.isNotEmpty) ...[
        const SizedBox(height: 12),
        Text('Geciken', style: TextStyle(fontWeight: FontWeight.w700, color: c.danger)),
        for (final (title, date) in w.overdue) _IconLine(Icons.schedule_rounded, '$title, ${dayLabel(date)}', color: c.danger),
      ],
    ]);
  }

  Widget _adherence(Part<List<AdherenceWeek>> part) => _Section('Son haftalar', [
        if (part.value == null)
          const _Muted('Haftalık gidişat şu an yüklenemedi.')
        else if (part.value!.every((w) => w.planned == 0))
          const _Muted('Henüz planlanmış bir hafta yok.')
        else ...[
          const _Muted('Planlanan görevlerin kaçının tamamlandığı.'),
          for (final (i, w) in part.value!.reversed.indexed)
            Padding(padding: const EdgeInsets.only(top: 12), child: MergeSemantics(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
              Wrap(alignment: WrapAlignment.spaceBetween, spacing: 12, children: [
                Text(i == 0 ? 'Bu hafta' : weekRangeLabel(w.start)),
                Text([w.planned == 0 ? 'Plan yok' : '${w.completed}/${w.planned}', if (w.minutes > 0) '${w.minutes} dk'].join(', '), style: const TextStyle(fontWeight: FontWeight.w600)),
              ]),
              const SizedBox(height: 4),
              _Bar(w.completed, w.planned),
            ]))),
        ],
      ]);

  Widget _review(BuildContext context, ChildReview r) => _Section('Öğretmenin değerlendirmesi', [
        for (final n in r.notes) ...[Text(n.note), if (n.by.isNotEmpty) _Muted(n.by), const SizedBox(height: 8)],
        if (r.decisions.isNotEmpty) const Text('Kararlar', style: TextStyle(fontWeight: FontWeight.w700)),
        for (final d in r.decisions)
          _IconLine(d.done ? Icons.check_circle_rounded : d.late ? Icons.schedule_rounded : Icons.circle_outlined,
              '${d.title}, ${d.due}, ${d.done ? 'Tamamlandı' : d.late ? 'Gecikti' : 'Açık'}', color: d.late ? context.colors.danger : null),
      ]);
}

class _Section extends StatelessWidget {
  const _Section(this.title, this.children);
  final String title;
  final List<Widget> children;
  @override
  Widget build(BuildContext context) => Padding(padding: const EdgeInsets.only(bottom: 12), child: Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Semantics(header: true, child: Text(title, style: Theme.of(context).textTheme.titleMedium)),
        const SizedBox(height: 8),
        ...children,
      ])));
}

class _Muted extends StatelessWidget {
  const _Muted(this.text);
  final String text;
  @override
  Widget build(BuildContext context) => Text(text, style: TextStyle(color: context.colors.text2));
}

class _IconLine extends StatelessWidget {
  const _IconLine(this.icon, this.text, {this.color});
  final IconData icon;
  final String text;
  final Color? color;
  @override
  Widget build(BuildContext context) => Padding(padding: const EdgeInsets.only(top: 8), child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Padding(padding: const EdgeInsets.only(top: 2), child: Icon(icon, size: 20, color: color ?? context.colors.brandText)),
        const SizedBox(width: 10),
        Expanded(child: Text(text)),
      ]));
}

/// The numbers stand next to it, so the screen reader skips the bar.
class _Bar extends StatelessWidget {
  const _Bar(this.value, this.max);
  final int value, max;
  @override
  Widget build(BuildContext context) => ExcludeSemantics(child: ClipRRect(borderRadius: BorderRadius.circular(4),
      child: LinearProgressIndicator(value: max == 0 ? 0 : (value / max).clamp(0, 1).toDouble(), minHeight: 8, color: context.colors.brand, backgroundColor: context.colors.border)));
}

/// The child's plan of one week; the weeks before and after are one tap away.
class _PlanSection extends ConsumerStatefulWidget {
  const _PlanSection({super.key, required this.id, required this.name, required this.first});
  final String id, name;
  final Part<ChildPlanWeek> first;
  @override
  ConsumerState<_PlanSection> createState() => _PlanSectionState();
}

class _PlanSectionState extends ConsumerState<_PlanSection> {
  late ChildPlanWeek? _week = widget.first.value;
  bool _busy = false;

  Future<void> _go(int weeks) async {
    setState(() => _busy = true);
    try {
      final next = await ParentApi(ref.read(apiProvider)).plan(widget.id, _week!.start.add(Duration(days: 7 * weeks)));
      if (mounted) setState(() => _week = next);
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final w = _week, c = context.colors;
    if (w == null) return const _Section('Haftalık plan', [_Muted('Plan şu an yüklenemedi.')]);
    if (!w.active) return _Section('Haftalık plan', [_Muted('${widget.name} için yayında bir çalışma planı yok.')]);
    return _Section('Haftalık plan', [
      Row(children: [
        IconButton(onPressed: _busy ? null : () => _go(-1), tooltip: 'Önceki hafta', icon: const Icon(Icons.chevron_left_rounded)),
        Expanded(child: Semantics(liveRegion: true, child: Text(weekRangeLabel(w.start), textAlign: TextAlign.center, style: const TextStyle(fontWeight: FontWeight.w600)))),
        IconButton(onPressed: _busy ? null : () => _go(1), tooltip: 'Sonraki hafta', icon: const Icon(Icons.chevron_right_rounded)),
      ]),
      if (w.tasks.isEmpty) const _Muted('Bu hafta için planlanmış çalışma yok.'),
      for (var i = 0; i < 7; i++)
        if (w.tasks.where((t) => t.date == w.start.add(Duration(days: i))).toList() case final day when day.isNotEmpty) ...[
          const SizedBox(height: 12),
          Text(dayLabel(day.first.date, w.today), style: const TextStyle(fontWeight: FontWeight.w700)),
          for (final t in day) _task(t, w.today, c),
        ],
    ]);
  }

  Widget _task(ChildTask t, DateTime today, Palette c) {
    final late = !t.done && t.date.isBefore(today);
    final (icon, state, color) = t.done ? (Icons.check_circle_rounded, 'Tamamlandı', c.brandText) : late ? (Icons.schedule_rounded, 'Gecikti', c.danger) : (Icons.circle_outlined, 'Bekliyor', c.text2);
    return MergeSemantics(child: Padding(padding: const EdgeInsets.only(top: 8), child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
      Padding(padding: const EdgeInsets.only(top: 2), child: Icon(icon, size: 20, color: color)),
      const SizedBox(width: 10),
      Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Text(t.title, style: const TextStyle(fontWeight: FontWeight.w600)),
        Text('${t.detail}, ${t.time}', style: TextStyle(fontSize: 14, color: c.text2)),
        Text(state, style: TextStyle(fontSize: 14, fontWeight: FontWeight.w600, color: color)),
      ])),
    ])));
  }
}

class _AssignmentSection extends ConsumerStatefulWidget {
  const _AssignmentSection({super.key, required this.id, required this.name, required this.first});
  final String id, name;
  final Part<AssignmentPage> first;
  @override
  ConsumerState<_AssignmentSection> createState() => _AssignmentSectionState();
}

class _AssignmentSectionState extends ConsumerState<_AssignmentSection> {
  late final _items = [...?widget.first.value?.items];
  int _page = 1;
  bool _busy = false;

  Future<void> _more() async {
    setState(() => _busy = true);
    try {
      final next = await ParentApi(ref.read(apiProvider)).assignments(widget.id, _page + 1);
      if (mounted) {
        setState(() {
          _page++;
          _items.addAll([for (final n in next.items) if (!_items.any((x) => x.id == n.id)) n]);
        });
      }
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => _Section('Ödevler', [
        if (widget.first.value == null)
          const _Muted('Ödevler şu an yüklenemedi.')
        else if (_items.isEmpty)
          _Muted('${widget.name} için henüz ödev yok.'),
        for (final (i, a) in _items.indexed) ...[
          if (i > 0) const Divider(height: 24),
          MergeSemantics(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text(a.title, style: const TextStyle(fontWeight: FontWeight.w600)),
            _Muted([?a.subject, 'son teslim ${istanbulDateTime(a.dueDate)}'].join(', ')),
            const SizedBox(height: 6),
            Wrap(spacing: 8, runSpacing: 6, crossAxisAlignment: WrapCrossAlignment.center, children: [
              WorkBadge(a.state, a.stateLabel),
              if (a.score != null) Text(a.maxScore == null ? '${decimal(a.score!)} puan' : '${decimal(a.score!)}/${decimal(a.maxScore!)}', style: const TextStyle(fontWeight: FontWeight.w700)),
            ]),
            if (a.feedback != null) ...[const SizedBox(height: 6), Text('Öğretmenin yorumu: ${a.feedback}')],
          ])),
        ],
        if (_page < (widget.first.value?.totalPages ?? 1)) ...[
          const SizedBox(height: 12),
          OutlinedButton(onPressed: _busy ? null : _more, child: Text(_busy ? 'Yükleniyor' : 'Daha fazla ödev')),
        ],
      ]);
}
