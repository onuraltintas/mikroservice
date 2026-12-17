import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../app/theme.dart';
import '../../core/cache.dart';
import '../../core/dates.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';
import 'plan_api.dart';
import 'task_sheet.dart';

class PlanScreen extends ConsumerStatefulWidget {
  const PlanScreen({super.key});
  @override
  ConsumerState<PlanScreen> createState() => _PlanScreenState();
}

class _PlanScreenState extends ConsumerState<PlanScreen> {
  final _loaderKey = GlobalKey<LoaderState<Loaded<Plan?>>>();
  late DateTime _selectedDay;
  late DateTime _weekStart;

  @override
  void initState() {
    super.initState();
    _selectedDay = today();
    _weekStart = weekStartOf(_selectedDay);
  }

  Future<Loaded<Plan?>> _load() {
    final userId = ref.read(sessionProvider).account?.id;
    return loadCached<Plan?>(
      ref.read(cacheProvider),
      userId,
      'plan',
      () => PlanApi(ref.read(apiProvider)).fetchActivePlanRaw(),
      parsePlanEnvelope,
    );
  }

  void _shiftWeek(int deltaDays) {
    setState(() {
      _weekStart = _weekStart.add(Duration(days: deltaDays));
      _selectedDay = _selectedDay.add(Duration(days: deltaDays));
    });
  }

  void _jumpToday() {
    final t = today();
    setState(() {
      _selectedDay = t;
      _weekStart = weekStartOf(t);
    });
  }

  void _openTask(Plan plan, PlanTask task) {
    context.push('/plan/gorev?plan=${Uri.encodeQueryComponent(plan.id)}&task=${Uri.encodeQueryComponent(task.id)}');
  }

  void _openOverdueSheet(BuildContext context, Plan plan, List<PlanTask> overdue, DateTime nowTr, DateTime todayTr) {
    showModalBottomSheet<void>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      showDragHandle: true,
      builder: (sheetContext) => DraggableScrollableSheet(
        expand: false,
        initialChildSize: 0.7,
        minChildSize: 0.4,
        maxChildSize: 0.92,
        builder: (_, controller) => Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(16, 0, 16, 12),
              child: Semantics(header: true, child: Text('Geciken görevler (${overdue.length})', style: Theme.of(context).textTheme.titleLarge)),
            ),
            Expanded(
              child: ListView.separated(
                controller: controller,
                padding: const EdgeInsets.fromLTRB(16, 0, 16, 24),
                itemCount: overdue.length,
                separatorBuilder: (_, _) => const SizedBox(height: 10),
                itemBuilder: (_, i) {
                  final task = overdue[i];
                  return _PlanTaskCard(
                    task: task,
                    nowTr: nowTr,
                    activePlan: plan.isActive,
                    datePrefix: dayLabel(task.day, todayTr),
                    onTap: () {
                      Navigator.of(sheetContext).pop();
                      _openTask(plan, task);
                    },
                  );
                },
              ),
            ),
          ],
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    ref.listen<int>(studyRevisionProvider, (_, _) => _loaderKey.currentState?.reload());
    return Loader<Loaded<Plan?>>(
      key: _loaderKey,
      load: _load,
      builder: (context, loaded) {
        final plan = loaded.data;
        if (plan == null || !plan.isActive) {
          return _noPlanView(context, loaded.savedAt);
        }
        final nowTr = istanbulNow();
        final todayTr = today();
        final counts = plan.countsByDate();
        final overdue = plan.overdueTasks(nowTr);
        final dayTasks = plan.tasksForDay(_selectedDay);
        final c = context.colors;
        final text = Theme.of(context).textTheme;

        return CustomScrollView(
          physics: const AlwaysScrollableScrollPhysics(),
          slivers: [
            SliverPadding(
              padding: const EdgeInsets.fromLTRB(16, 16, 16, 12),
              sliver: SliverToBoxAdapter(
                child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                  if (loaded.savedAt != null) ...[OfflineNote(loaded.savedAt!), const SizedBox(height: 12)],
                  _WeekStrip(
                    weekStart: _weekStart,
                    selectedDay: _selectedDay,
                    todayTr: todayTr,
                    counts: counts,
                    onPrevWeek: () => _shiftWeek(-7),
                    onNextWeek: () => _shiftWeek(7),
                    onToday: _jumpToday,
                    onSelectDay: (d) => setState(() => _selectedDay = d),
                  ),
                  if (overdue.isNotEmpty) ...[
                    const SizedBox(height: 12),
                    Panel(
                      padding: EdgeInsets.zero,
                      child: InkWell(
                        onTap: () => _openOverdueSheet(context, plan, overdue, nowTr, todayTr),
                        child: ConstrainedBox(
                          constraints: const BoxConstraints(minHeight: 52),
                          child: Padding(
                            padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 12),
                            child: Row(children: [
                              Icon(Icons.schedule_rounded, color: c.danger),
                              const SizedBox(width: 10),
                              Expanded(
                                child: Text('Geciken ${overdue.length} görev',
                                    style: TextStyle(color: c.danger, fontWeight: FontWeight.w600)),
                              ),
                              Icon(Icons.chevron_right_rounded, color: c.danger),
                            ]),
                          ),
                        ),
                      ),
                    ),
                  ],
                  const SizedBox(height: 16),
                  Semantics(header: true, child: Text(dayLabel(_selectedDay, todayTr), style: text.titleLarge)),
                ]),
              ),
            ),
            if (dayTasks.isEmpty)
              SliverPadding(
                padding: const EdgeInsets.fromLTRB(16, 0, 16, 24),
                sliver: SliverToBoxAdapter(
                  child: Panel(child: Text('Bu gün için görev yok.', style: TextStyle(color: c.text2))),
                ),
              )
            else
              SliverPadding(
                padding: const EdgeInsets.fromLTRB(16, 0, 16, 24),
                sliver: SliverList.separated(
                  itemCount: dayTasks.length,
                  separatorBuilder: (_, _) => const SizedBox(height: 10),
                  itemBuilder: (_, i) => _PlanTaskCard(
                    task: dayTasks[i],
                    nowTr: nowTr,
                    activePlan: plan.isActive,
                    onTap: () => _openTask(plan, dayTasks[i]),
                  ),
                ),
              ),
          ],
        );
      },
    );
  }

  Widget _noPlanView(BuildContext context, DateTime? savedAt) => ListView(
        physics: const AlwaysScrollableScrollPhysics(),
        padding: const EdgeInsets.all(16),
        children: [
          if (savedAt != null) ...[OfflineNote(savedAt), const SizedBox(height: 12)],
          const StateMessage(
            icon: Icons.calendar_month_outlined,
            title: 'Henüz çalışma planın yok',
            text: 'Çalışma planını web sitesinden kendin oluşturabilirsin ya da öğretmenin senin için hazırlayabilir.',
          ),
        ],
      );
}

class _WeekStrip extends StatelessWidget {
  const _WeekStrip({
    required this.weekStart,
    required this.selectedDay,
    required this.todayTr,
    required this.counts,
    required this.onPrevWeek,
    required this.onNextWeek,
    required this.onToday,
    required this.onSelectDay,
  });

  final DateTime weekStart, selectedDay, todayTr;
  final Map<String, int> counts;
  final VoidCallback onPrevWeek, onNextWeek, onToday;
  final ValueChanged<DateTime> onSelectDay;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    final text = Theme.of(context).textTheme;
    final selectedKey = dateOnly(selectedDay);
    final todayKey = dateOnly(todayTr);

    return Panel(
      padding: const EdgeInsets.fromLTRB(12, 8, 12, 12),
      child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Row(children: [
          IconButton(
            onPressed: onPrevWeek,
            icon: const Icon(Icons.chevron_left_rounded),
            tooltip: 'Önceki hafta',
            constraints: const BoxConstraints(minWidth: 48, minHeight: 48),
          ),
          Expanded(
            child: Text(weekRangeLabel(weekStart), textAlign: TextAlign.center, style: text.titleMedium),
          ),
          IconButton(
            onPressed: onNextWeek,
            icon: const Icon(Icons.chevron_right_rounded),
            tooltip: 'Sonraki hafta',
            constraints: const BoxConstraints(minWidth: 48, minHeight: 48),
          ),
        ]),
        Align(
          alignment: Alignment.centerRight,
          child: TextButton(onPressed: onToday, child: const Text('Bugün')),
        ),
        const SizedBox(height: 4),
        LayoutBuilder(
          builder: (_, box) {
            final cellMinWidth = math.max(48.0, (box.maxWidth - 12) / 7);
            return SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              child: Row(
                children: [
                  for (var i = 0; i < 7; i++) ...[
                    if (i > 0) const SizedBox(width: 2),
                    Builder(builder: (_) {
                      final day = weekStart.add(Duration(days: i));
                      final key = dateOnly(day);
                      final selected = key == selectedKey;
                      final isToday = key == todayKey;
                      final count = counts[key] ?? 0;
                      final bg = selected ? c.brand : (isToday ? c.brandSoft : c.muted);
                      final fg = selected ? c.onBrand : (isToday ? c.brandText : c.text);
                      final subFg = selected ? c.onBrand : c.text2;
                      return Semantics(
                        button: true,
                        selected: selected,
                        label: '${dayLabel(day, todayTr)}, $count görev',
                        child: Material(
                          color: bg,
                          borderRadius: BorderRadius.circular(radiusControl),
                          clipBehavior: Clip.antiAlias,
                          child: InkWell(
                            onTap: () => onSelectDay(day),
                            child: ConstrainedBox(
                              constraints: BoxConstraints(minWidth: cellMinWidth, minHeight: 56),
                              child: Padding(
                                padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 8),
                                child: Column(mainAxisSize: MainAxisSize.min, children: [
                                  Text(shortWeekday(day.weekday), style: TextStyle(fontSize: 12, color: subFg, fontWeight: FontWeight.w600)),
                                  const SizedBox(height: 2),
                                  Text('${day.day}', style: TextStyle(fontSize: 15, color: fg, fontWeight: FontWeight.w700)),
                                  const SizedBox(height: 4),
                                  if (count > 0)
                                    Row(mainAxisSize: MainAxisSize.min, children: [
                                      Container(
                                        width: 6,
                                        height: 6,
                                        decoration: BoxDecoration(color: selected ? c.onBrand : c.brand, shape: BoxShape.circle),
                                      ),
                                      const SizedBox(width: 3),
                                      Text('$count', style: TextStyle(fontSize: 11, color: subFg, fontWeight: FontWeight.w600)),
                                    ])
                                  else
                                    const SizedBox(height: 14),
                                ]),
                              ),
                            ),
                          ),
                        ),
                      );
                    }),
                  ],
                ],
              ),
            );
          },
        ),
      ]),
    );
  }
}

class _PlanTaskCard extends StatelessWidget {
  const _PlanTaskCard({
    required this.task,
    required this.nowTr,
    required this.activePlan,
    required this.onTap,
    this.datePrefix,
  });

  final PlanTask task;
  final DateTime nowTr;
  final bool activePlan;
  final VoidCallback onTap;
  final String? datePrefix;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    final text = Theme.of(context).textTheme;
    final timeText = task.plannedStartMinute != null ? clock(task.plannedStartMinute!) : 'Saati yok';

    return Panel(
      padding: EdgeInsets.zero,
      child: InkWell(
        onTap: onTap,
        child: ConstrainedBox(
          constraints: const BoxConstraints(minHeight: 56),
          child: Padding(
            padding: const EdgeInsets.all(14),
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Wrap(spacing: 8, runSpacing: 6, crossAxisAlignment: WrapCrossAlignment.center, children: [
                if (datePrefix != null)
                  Text(datePrefix!, style: TextStyle(fontSize: 13, color: c.danger, fontWeight: FontWeight.w600)),
                if (task.lessonName != null && task.lessonName!.trim().isNotEmpty)
                  Text(task.lessonName!, style: TextStyle(fontSize: 13, color: c.brandText, fontWeight: FontWeight.w600)),
                if (task.kindLabel != null)
                  Container(
                    padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
                    decoration: BoxDecoration(color: c.muted, borderRadius: BorderRadius.circular(radiusControl)),
                    child: Text(task.kindLabel!, style: TextStyle(fontSize: 12, color: c.text2, fontWeight: FontWeight.w600)),
                  ),
                TaskStatusBadge(task: task, nowTr: nowTr, activePlan: activePlan),
              ]),
              const SizedBox(height: 6),
              Text(task.title, style: text.titleMedium),
              const SizedBox(height: 6),
              Wrap(spacing: 12, runSpacing: 4, children: [
                _MetaChip(icon: Icons.access_time_rounded, text: timeText),
                _MetaChip(icon: Icons.timer_outlined, text: '${task.plannedMinutes} dk'),
                if (task.plannedQuestions != null) _MetaChip(icon: Icons.help_outline_rounded, text: '${task.plannedQuestions} soru'),
              ]),
              if (task.resourceText != null) ...[
                const SizedBox(height: 6),
                Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Padding(padding: const EdgeInsets.only(top: 2), child: Icon(Icons.menu_book_outlined, size: 16, color: c.text2)),
                  const SizedBox(width: 6),
                  Expanded(child: Text(task.resourceText!, style: TextStyle(fontSize: 14, color: c.text2))),
                ]),
              ],
            ]),
          ),
        ),
      ),
    );
  }
}

class _MetaChip extends StatelessWidget {
  const _MetaChip({required this.icon, required this.text});
  final IconData icon;
  final String text;
  @override
  Widget build(BuildContext context) => Row(mainAxisSize: MainAxisSize.min, children: [
        Icon(icon, size: 16, color: context.colors.text2),
        const SizedBox(width: 4),
        Flexible(child: Text(text, style: TextStyle(fontSize: 14, color: context.colors.text2))),
      ]);
}
