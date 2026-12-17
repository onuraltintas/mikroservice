import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/cache.dart';
import '../../core/dates.dart';
import '../../core/json.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';
import '../plan/plan_api.dart';
import 'assignment_api.dart';

/// State as icon and text, never colour alone.
class WorkBadge extends StatelessWidget {
  const WorkBadge(this.state, this.label, {super.key});
  final WorkState state;
  final String label;
  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    final (icon, fg, bg) = switch (state) {
      WorkState.cancelled => (Icons.block_rounded, c.text2, c.muted),
      WorkState.graded => (Icons.grading_rounded, c.brandText, c.brandSoft),
      WorkState.submitted => (Icons.check_circle_rounded, c.brandText, c.brandSoft),
      WorkState.closed => (Icons.lock_outline_rounded, c.text2, c.muted),
      WorkState.overdue => (Icons.schedule_rounded, c.danger, c.dangerSoft),
      WorkState.open => (Icons.event_rounded, c.text2, c.muted),
    };
    return Container(padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5), decoration: BoxDecoration(color: bg, borderRadius: BorderRadius.circular(radiusControl)),
        child: Row(mainAxisSize: MainAxisSize.min, children: [
          Icon(icon, size: 16, color: fg), const SizedBox(width: 6),
          Flexible(child: Text(label, style: TextStyle(fontSize: 13, fontWeight: FontWeight.w600, color: fg))),
        ]));
  }
}

class AssignmentsScreen extends StatefulWidget {
  const AssignmentsScreen({super.key});
  @override
  State<AssignmentsScreen> createState() => _AssignmentsScreenState();
}

class _AssignmentsScreenState extends State<AssignmentsScreen> {
  static const _tabs = [('Open', 'Yapılacak'), ('Submitted', 'Teslim edilen'), (null, 'Tümü')];
  int _tab = 0;

  @override
  Widget build(BuildContext context) => Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Padding(padding: const EdgeInsets.fromLTRB(16, 12, 16, 4), child: Wrap(spacing: 8, runSpacing: 4, children: [
          for (final (i, (_, label)) in _tabs.indexed)
            ChoiceChip(label: Text(label), selected: i == _tab, onSelected: (_) => setState(() => _tab = i)),
        ])),
        Expanded(child: _AssignmentList(key: ValueKey(_tab), status: _tabs[_tab].$1)),
      ]);
}

class _AssignmentList extends ConsumerStatefulWidget {
  const _AssignmentList({super.key, required this.status});
  final String? status;
  @override
  ConsumerState<_AssignmentList> createState() => _AssignmentListState();
}

class _AssignmentListState extends ConsumerState<_AssignmentList> {
  final _loader = GlobalKey<LoaderState<Loaded<AssignmentPage>>>();
  final _more = <AssignmentItem>[];
  int _page = 1;
  bool _busy = false;

  AssignmentApi get _api => AssignmentApi(ref.read(apiProvider), ref.read(sessionProvider).account?.id ?? '');

  Future<Loaded<AssignmentPage>> _load() async {
    final first = await loadCached<AssignmentPage>(ref.read(cacheProvider), ref.read(sessionProvider).account?.id, 'odevler-${widget.status ?? 'tumu'}',
        () => _api.list(widget.status, 1), AssignmentPage.fromJson);
    _more.clear();
    _page = 1;
    return first;
  }

  Future<void> _loadMore() async {
    setState(() => _busy = true);
    try {
      final next = AssignmentPage.fromJson(await _api.list(widget.status, _page + 1));
      if (mounted) setState(() { _page++; _more.addAll(next.items); });
    } on ApiError catch (e) {
      if (mounted) toast(context, assignmentMessage(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    ref.listen<int>(studyRevisionProvider, (_, _) => _loader.currentState?.reload());
    return Loader<Loaded<AssignmentPage>>(key: _loader, load: _load,
        isEmpty: (d) => d.data.items.isEmpty,
        empty: switch (widget.status) {
          'Open' => const StateMessage(icon: Icons.assignment_turned_in_outlined, title: 'Bekleyen ödevin yok', text: 'Öğretmenin ödev verdiğinde burada görünür.'),
          'Submitted' => const StateMessage(icon: Icons.assignment_outlined, title: 'Teslim edilmiş ödev yok', text: 'Teslim ettiğin ödevleri burada bulursun.'),
          _ => const StateMessage(icon: Icons.assignment_outlined, title: 'Henüz ödevin yok', text: 'Öğretmenin ödev verdiğinde burada görünür.'),
        },
        builder: (context, loaded) {
          final items = [...loaded.data.items, ..._more];
          final more = !loaded.fromCache && _page < loaded.data.totalPages;
          return ListView.separated(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.fromLTRB(16, 8, 16, 24),
              itemCount: items.length + 2, separatorBuilder: (_, _) => const SizedBox(height: 10),
              itemBuilder: (_, i) {
                if (i == 0) return loaded.savedAt == null ? const SizedBox.shrink() : OfflineNote(loaded.savedAt!);
                if (i == items.length + 1) {
                  return more ? OutlinedButton(onPressed: _busy ? null : _loadMore, child: Text(_busy ? 'Yükleniyor' : 'Daha fazla yükle')) : const SizedBox.shrink();
                }
                return _AssignmentCard(items[i - 1]);
              });
        });
  }
}

class _AssignmentCard extends StatelessWidget {
  const _AssignmentCard(this.item);
  final AssignmentItem item;
  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    return Panel(padding: EdgeInsets.zero, child: InkWell(onTap: () => context.push('/odevler/${Uri.encodeComponent(item.id)}'),
        child: Padding(padding: const EdgeInsets.all(14), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Wrap(spacing: 8, runSpacing: 6, crossAxisAlignment: WrapCrossAlignment.center, children: [
            if (item.subject != null) Text(item.subject!, style: TextStyle(fontSize: 13, color: c.brandText, fontWeight: FontWeight.w600)),
            WorkBadge(item.state, item.stateLabel),
            if (item.state == WorkState.graded && item.score != null)
              Text(item.maxScore == null ? '${decimal(item.score!)} puan' : '${decimal(item.score!)}/${decimal(item.maxScore!)}', style: const TextStyle(fontWeight: FontWeight.w700)),
          ]),
          const SizedBox(height: 6),
          Text(item.title, style: Theme.of(context).textTheme.titleMedium),
          const SizedBox(height: 4),
          Text('Son teslim: ${istanbulDateTime(item.dueDate)}', style: TextStyle(fontSize: 14, color: c.text2)),
        ]))));
  }
}
