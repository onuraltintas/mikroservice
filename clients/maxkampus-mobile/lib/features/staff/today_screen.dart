import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../app/theme.dart';
import '../../core/dates.dart';
import '../../core/view.dart';
import '../../ui/widgets.dart';
import '../guardian/guardian_api.dart' show lessonTime;
import 'lesson_api.dart';

typedef _Day = ({List<Lesson> lessons, List<WaitingLesson> waiting});

/// The teacher's lessons of one day, and past lessons still waiting for attendance.
class TodayScreen extends ConsumerStatefulWidget {
  const TodayScreen({super.key});
  @override
  ConsumerState<TodayScreen> createState() => _TodayScreenState();
}

class _TodayScreenState extends ConsumerState<TodayScreen> {
  /// Null follows today, also after midnight.
  DateTime? _chosen;
  /// A new key for each day, so another day starts with a fresh list.
  var _loader = GlobalKey<LoaderState<_Day>>();
  DateTime? _loaderDay;
  DateTime get _day => _chosen ?? today();

  void _show(DateTime day) => setState(() => _chosen = day == today() ? null : day);

  Future<void> _pick() async {
    final day = await showDatePicker(context: context, initialDate: _day,
        firstDate: DateTime.utc(today().year - 2), lastDate: DateTime.utc(today().year + 2, 12, 31));
    if (day != null && mounted) _show(DateTime.utc(day.year, day.month, day.day));
  }

  Future<_Day> _load() async {
    final id = ref.read(viewProvider).workspace!.id, api = ref.read(lessonApiProvider), day = _day;
    final lessons = api.ofDay(id, day);
    if (day != today()) return (lessons: await lessons, waiting: const <WaitingLesson>[]);
    final waiting = api.waiting(id);
    await Future.wait([lessons, waiting]);
    final all = await lessons, shown = {for (final l in all) l.id};
    return (lessons: all, waiting: [for (final w in await waiting) if (!shown.contains(w.id)) w]);
  }

  Future<void> _open(String id, DateTime startsAt) async {
    await context.push('/ders/$id?gun=${dateOnly(dayOf(startsAt))}');
    if (mounted) _loader.currentState?.reload();
  }

  @override
  Widget build(BuildContext context) {
    final day = _day;
    if (_loaderDay != day) { _loaderDay = day; _loader = GlobalKey(); }
    return Column(children: [
      Padding(padding: const EdgeInsets.fromLTRB(8, 4, 8, 0), child: Row(children: [
        IconButton(onPressed: () => _show(day.subtract(const Duration(days: 1))), icon: const Icon(Icons.chevron_left_rounded), tooltip: 'Önceki gün'),
        Expanded(child: TextButton(onPressed: _pick, child: Text(dayLabel(day), textAlign: TextAlign.center, semanticsLabel: '${dayLabel(day)}, gün seç'))),
        IconButton(onPressed: () => _show(day.add(const Duration(days: 1))), icon: const Icon(Icons.chevron_right_rounded), tooltip: 'Sonraki gün'),
      ])),
      if (_chosen != null) TextButton(onPressed: () => setState(() => _chosen = null), child: const Text('Bugüne dön')),
      Expanded(child: Loader<_Day>(key: _loader, load: _load,
          isEmpty: (d) => d.lessons.isEmpty && d.waiting.isEmpty,
          empty: StateMessage(icon: Icons.event_available_outlined, title: 'Ders yok',
              text: _chosen == null ? 'Bugün için planlanmış dersiniz yok.' : 'Bu gün için planlanmış dersiniz yok.'),
          builder: (context, data) => ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.fromLTRB(16, 8, 16, 16), children: [
            for (final lesson in data.lessons) _LessonCard(lesson, onTap: () => _open(lesson.id, lesson.startsAt)),
            if (data.lessons.isEmpty) Padding(padding: const EdgeInsets.all(4), child: Text('Bugün için planlanmış dersiniz yok.', style: TextStyle(color: context.colors.text2))),
            if (data.waiting.isNotEmpty) ...[
              Padding(padding: const EdgeInsets.fromLTRB(4, 16, 4, 8), child: Semantics(header: true,
                  child: Text('Önceki günlerden yoklama bekleyenler', style: Theme.of(context).textTheme.titleMedium))),
              for (final w in data.waiting) StaffCard(title: w.courseName, subtitle: [?w.groupName, istanbulDateTime(w.startsAt)].join(' · '),
                  onTap: () => _open(w.id, w.startsAt)),
            ],
          ]))),
    ]);
  }
}

class _LessonCard extends StatelessWidget {
  const _LessonCard(this.lesson, {required this.onTap});
  final Lesson lesson;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final step = lesson.step(DateTime.now().toUtc());
    final time = lessonTime(lesson.startsAt, lesson.endsAt).split(', ').last;
    return StaffCard(title: '$time  ${lesson.courseName}',
        subtitle: [?lesson.groupName, ?lesson.roomName, '${lesson.students.length} öğrenci'].join(' · '),
        note: stepText(step), urgent: step == LessonStep.needsAttendance || step == LessonStep.needsCompletion || step == LessonStep.running, onTap: onTap);
  }
}

String? stepText(LessonStep step) => switch (step) {
      LessonStep.upcoming => null,
      LessonStep.running => 'Ders sürüyor',
      LessonStep.needsAttendance => 'Yoklama bekliyor',
      LessonStep.needsCompletion => 'Tamamlanmayı bekliyor',
      LessonStep.completed => 'Tamamlandı',
      LessonStep.cancelled => 'İptal edildi',
    };

/// One row of a staff list: a title, details and what is waiting.
class StaffCard extends StatelessWidget {
  const StaffCard({super.key, required this.title, required this.subtitle, required this.onTap, this.note, this.urgent = false});
  final String title, subtitle;
  final String? note;
  final bool urgent;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) => Padding(padding: const EdgeInsets.only(bottom: 10), child: Panel(padding: EdgeInsets.zero,
      child: ListTile(minTileHeight: 64, contentPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 4),
          title: Text(title, style: const TextStyle(fontWeight: FontWeight.w700)),
          subtitle: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text(subtitle),
            if (note != null) Text(note!, style: TextStyle(fontWeight: FontWeight.w600, color: urgent ? context.colors.brandText : context.colors.text2)),
          ]),
          trailing: Icon(Icons.chevron_right_rounded, color: context.colors.text2), onTap: onTap)));
}
