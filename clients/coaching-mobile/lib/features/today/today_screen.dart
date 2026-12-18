import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/cache.dart';
import '../../core/dates.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';
import '../plan/plan_api.dart';
import '../plan/task_sheet.dart';

@immutable
class TodayItem {
  const TodayItem({
    required this.kind,
    required this.recordId,
    required this.title,
    required this.date,
    this.startMinute,
    this.minutes,
    this.planId,
    this.weekStart,
    this.dueAt,
    this.lessonName,
    this.resourceText,
  });

  final String kind, recordId, title, date;
  final int? startMinute, minutes;
  final String? planId, weekStart, lessonName, resourceText;
  final DateTime? dueAt;

  DateTime? get day => date.isNotEmpty ? parseDay(date) : null;

  factory TodayItem.fromJson(Json j) => TodayItem(
      kind: '${j['kind'] ?? 'study'}',
      recordId: '${j['recordId'] ?? j['id'] ?? ''}',
      title: '${j['title'] ?? ''}',
      date: '${j['date'] ?? ''}',
      startMinute: _asInt(j['startMinute']),
      minutes: _asInt(j['minutes']),
      planId: _asStr(j['planId']),
      weekStart: _asStr(j['weekStart']),
      dueAt: j['dueAt'] is String ? DateTime.tryParse(j['dueAt'] as String) : null,
      lessonName: _asStr(j['lessonName']),
      resourceText: _asStr(j['resourceText']));
}

@immutable
class NextStepData {
  const NextStepData({required this.item, required this.overdue});
  final TodayItem item;
  final bool overdue;

  factory NextStepData.fromJson(Json j) => NextStepData(
      item: TodayItem.fromJson(Map<String, dynamic>.from(j['item'] as Map)),
      overdue: j['overdue'] == true);
}

@immutable
class ExamCountdown {
  const ExamCountdown({required this.name, required this.date, required this.daysLeft, required this.source});
  final String name, date, source;
  final int daysLeft;

  bool get isEstimated => source == 'Estimated';

  factory ExamCountdown.fromJson(Json j) => ExamCountdown(
      name: '${j['name'] ?? ''}',
      date: '${j['date'] ?? ''}',
      daysLeft: _asInt(j['daysLeft']) ?? 0,
      source: '${j['source'] ?? ''}');
}

@immutable
class StreakInfo {
  const StreakInfo({required this.currentStreak, required this.longestStreak, required this.activeToday});
  final int currentStreak, longestStreak;
  final bool activeToday;

  factory StreakInfo.fromJson(Json j) => StreakInfo(
      currentStreak: _asInt(j['currentStreak']) ?? 0,
      longestStreak: _asInt(j['longestStreak']) ?? 0,
      activeToday: j['activeToday'] == true);
}

@immutable
class WeekProgress {
  const WeekProgress({required this.weekStart, required this.planned, required this.completed});
  final String weekStart;
  final int planned, completed;

  double get ratio => planned <= 0 ? 0 : (completed / planned).clamp(0.0, 1.0);

  factory WeekProgress.fromJson(Json j) => WeekProgress(
      weekStart: '${j['weekStart'] ?? ''}',
      planned: _asInt(j['planned']) ?? 0,
      completed: _asInt(j['completed']) ?? 0);
}

@immutable
class GoalSummary {
  const GoalSummary({required this.goalId, required this.title, required this.examCode, this.targetNet, this.latestNet, this.remainingNet});
  final String goalId, title, examCode;
  final double? targetNet, latestNet, remainingNet;

  factory GoalSummary.fromJson(Json j) => GoalSummary(
      goalId: '${j['goalId'] ?? ''}',
      title: '${j['title'] ?? ''}',
      examCode: '${j['examCode'] ?? ''}',
      targetNet: _asDouble(j['targetNet']),
      latestNet: _asDouble(j['latestNet']),
      remainingNet: _asDouble(j['remainingNet']));
}

@immutable
class NextSession {
  const NextSession({required this.id, required this.title, required this.scheduledDate, required this.durationMinutes, this.meetingLink});
  final String id, title;
  final DateTime scheduledDate;
  final int durationMinutes;
  final String? meetingLink;

  Uri? get httpsLink {
    final raw = meetingLink?.trim();
    if (raw == null || raw.isEmpty) return null;
    final uri = Uri.tryParse(raw);
    return uri != null && uri.scheme == 'https' && uri.host.isNotEmpty ? uri : null;
  }

  factory NextSession.fromJson(Json j) => NextSession(
      id: '${j['id'] ?? ''}',
      title: '${j['title'] ?? ''}',
      scheduledDate: DateTime.tryParse('${j['scheduledDate'] ?? ''}') ?? DateTime.now().toUtc(),
      durationMinutes: _asInt(j['durationMinutes']) ?? 0,
      meetingLink: _asStr(j['meetingLink']));
}

@immutable
class TodayData {
  const TodayData({
    required this.todayDate,
    required this.timeZoneId,
    this.nextStep,
    required this.items,
    required this.overdue,
    required this.todayCount,
    required this.overdueCount,
    required this.upcomingCount,
    this.exam,
    required this.streak,
    required this.week,
    this.goal,
    required this.weeklyReviewNeeded,
    this.nextSession,
    required this.hasActivePlan,
  });

  final DateTime todayDate;
  final String timeZoneId;
  final NextStepData? nextStep;
  final List<TodayItem> items, overdue;
  final int todayCount, overdueCount, upcomingCount;
  final ExamCountdown? exam;
  final StreakInfo streak;
  final WeekProgress week;
  final GoalSummary? goal;
  final bool weeklyReviewNeeded, hasActivePlan;
  final NextSession? nextSession;

  factory TodayData.fromJson(dynamic raw) {
    if (raw is! Map) throw const ApiError('Bugün bilgisi okunamadı.');
    final j = Map<String, dynamic>.from(raw);
    final todayStr = _asStr(j['today']);
    return TodayData(
        todayDate: todayStr != null && todayStr.isNotEmpty ? parseDay(todayStr) : today(),
        timeZoneId: '${j['timeZoneId'] ?? 'Europe/Istanbul'}',
        nextStep: j['nextStep'] is Map && (j['nextStep'] as Map)['item'] is Map
            ? NextStepData.fromJson(Map<String, dynamic>.from(j['nextStep'] as Map))
            : null,
        items: _itemList(j['items']),
        overdue: _itemList(j['overdue']),
        todayCount: _asInt(j['todayCount']) ?? 0,
        overdueCount: _asInt(j['overdueCount']) ?? 0,
        upcomingCount: _asInt(j['upcomingCount']) ?? 0,
        exam: j['exam'] is Map ? ExamCountdown.fromJson(Map<String, dynamic>.from(j['exam'] as Map)) : null,
        streak: j['streak'] is Map
            ? StreakInfo.fromJson(Map<String, dynamic>.from(j['streak'] as Map))
            : const StreakInfo(currentStreak: 0, longestStreak: 0, activeToday: false),
        week: j['week'] is Map
            ? WeekProgress.fromJson(Map<String, dynamic>.from(j['week'] as Map))
            : const WeekProgress(weekStart: '', planned: 0, completed: 0),
        goal: j['goal'] is Map ? GoalSummary.fromJson(Map<String, dynamic>.from(j['goal'] as Map)) : null,
        weeklyReviewNeeded: j['weeklyReview'] is Map && (j['weeklyReview'] as Map)['needed'] == true,
        nextSession: j['nextSession'] is Map ? NextSession.fromJson(Map<String, dynamic>.from(j['nextSession'] as Map)) : null,
        hasActivePlan: j['hasActivePlan'] == true);
  }
}

List<TodayItem> _itemList(dynamic raw) => [
      for (final x in (raw is List ? raw : const []))
        if (x is Map) TodayItem.fromJson(Map<String, dynamic>.from(x)),
    ];

int? _asInt(dynamic v) => v is num ? v.toInt() : (v is String ? int.tryParse(v) : null);
double? _asDouble(dynamic v) => v is num ? v.toDouble() : (v is String ? double.tryParse(v) : null);
String? _asStr(dynamic v) => v is String && v.trim().isNotEmpty ? v : null;

class TodayScreen extends ConsumerStatefulWidget {
  const TodayScreen({super.key});
  @override
  ConsumerState<TodayScreen> createState() => _TodayScreenState();
}

class _TodayScreenState extends ConsumerState<TodayScreen> {
  final _loaderKey = GlobalKey<LoaderState<Loaded<TodayData>>>();
  bool _upcomingOpen = false, _upcomingLoading = false;
  List<TodayItem>? _upcomingItems;
  String? _upcomingError;

  Future<Loaded<TodayData>> _load() async {
    final userId = ref.read(sessionProvider).account?.id;
    final res = await loadCached<TodayData>(
      ref.read(cacheProvider),
      userId,
      'today',
      () => ref.read(apiProvider).get('/api/coaching/students/me/today'),
      TodayData.fromJson,
    );
    // Reset lazily loaded upcoming items on refresh so they stay fresh when reopened.
    if (mounted && _upcomingItems != null) {
      if (_upcomingOpen) {
        _loadUpcoming();
      } else {
        setState(() { _upcomingItems = null; _upcomingError = null; });
      }
    }
    return res;
  }

  Future<void> _loadUpcoming() async {
    setState(() { _upcomingLoading = true; _upcomingError = null; });
    try {
      final res = await ref.read(apiProvider).get(
          '/api/coaching/study-planning/daily-agenda',
          query: const {'mode': 'upcoming', 'pageNumber': 1});
      final rawItems = res is Map
          ? (res['items'] ?? (res['data'] is Map ? (res['data'] as Map)['items'] : null))
          : null;
      if (mounted) {
        setState(() {
          _upcomingItems = _itemList(rawItems);
          _upcomingLoading = false;
        });
      }
    } on ApiError catch (e) {
      if (mounted) setState(() { _upcomingError = e.message; _upcomingLoading = false; });
    } catch (_) {
      if (mounted) setState(() { _upcomingError = 'Bir sorun oluştu. Tekrar dene.'; _upcomingLoading = false; });
    }
  }

  void _toggleUpcoming() {
    setState(() => _upcomingOpen = !_upcomingOpen);
    if (_upcomingOpen && _upcomingItems == null && !_upcomingLoading) {
      _loadUpcoming();
    }
  }

  void _openItem(TodayItem item) {
    if (item.kind == 'study' && item.planId != null && item.planId!.isNotEmpty) {
      context.push('/plan/gorev?plan=${Uri.encodeQueryComponent(item.planId!)}&task=${Uri.encodeQueryComponent(item.recordId)}');
    } else if (item.kind == 'assignment' && item.recordId.isNotEmpty) {
      context.push('/odevler/${Uri.encodeComponent(item.recordId)}');
    }
  }

  void _completeStudyItem(TodayItem item, bool offline) {
    if (item.planId == null || item.planId!.isEmpty) return;
    showTaskCompletionSheet(
      context,
      ref,
      planId: item.planId!,
      taskId: item.recordId,
      fallbackTitle: item.title,
      fallbackMinutes: item.minutes,
      offline: offline,
    );
  }

  @override
  Widget build(BuildContext context) {
    ref.listen<int>(studyRevisionProvider, (_, _) => _loaderKey.currentState?.reload());
    return Loader<Loaded<TodayData>>(
      key: _loaderKey,
      load: _load,
      builder: (context, loaded) {
        final data = loaded.data;
        final offline = loaded.fromCache;
        final c = context.colors;
        final text = Theme.of(context).textTheme;
        // The next step has its own card, so the lists below leave it out.
        final next = data.nextStep?.item;
        bool notNext(TodayItem x) => next == null || x.kind != next.kind || x.recordId != next.recordId;
        final items = data.items.where(notNext).toList();
        final overdue = data.overdue.where(notNext).toList();
        final overdueTitle = overdue.length < data.overdue.length ? 'Diğer gecikenler' : 'Gecikenler';

        return ListView(
          physics: const AlwaysScrollableScrollPhysics(),
          padding: const EdgeInsets.all(16),
          children: [
            if (loaded.savedAt != null) ...[OfflineNote(loaded.savedAt!), const SizedBox(height: 12)],
            _TopSummary(exam: data.exam, streak: data.streak, week: data.week),
            if (data.nextStep != null) ...[
              const SizedBox(height: 16),
              _NextStepCard(
                step: data.nextStep!,
                todayDate: data.todayDate,
                onTap: () => _openItem(data.nextStep!.item),
                onComplete: () => _completeStudyItem(data.nextStep!.item, offline),
              ),
            ],
            if (!data.hasActivePlan) ...[
              const SizedBox(height: 16),
              Panel(
                child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Row(children: [
                    Icon(Icons.calendar_month_outlined, color: c.brandText),
                    const SizedBox(width: 8),
                    Expanded(child: Text('Henüz çalışma planın yok', style: text.titleMedium)),
                  ]),
                  const SizedBox(height: 6),
                  Text(
                    'Çalışma planını web sitesinden kendin oluşturabilirsin ya da öğretmenin senin için hazırlayabilir.',
                    style: TextStyle(color: c.text2),
                  ),
                ]),
              ),
            ],
            if (data.hasActivePlan || items.isNotEmpty) ...[
              const SizedBox(height: 20),
              Semantics(
                header: true,
                child: Text(items.isEmpty ? 'Bugün' : 'Bugün (${items.length})', style: text.titleLarge),
              ),
              const SizedBox(height: 10),
              if (items.isEmpty)
                Panel(
                  child: Row(children: [
                    Icon(Icons.check_circle_outline_rounded, color: c.brandText),
                    const SizedBox(width: 10),
                    Expanded(child: Text(data.nextStep == null ? 'Bugün için iş kalmadı' : 'Bugün için başka iş yok')),
                  ]),
                )
              else
                for (var i = 0; i < items.length; i++) ...[
                  if (i > 0) const SizedBox(height: 10),
                  _TodayItemCard(
                    item: items[i],
                    todayDate: data.todayDate,
                    onTap: () => _openItem(items[i]),
                    onComplete: () => _completeStudyItem(items[i], offline),
                  ),
                ],
            ],
            if (overdue.isNotEmpty) ...[
              const SizedBox(height: 20),
              Semantics(
                header: true,
                child: Text('$overdueTitle (${overdue.length})', style: text.titleLarge?.copyWith(color: c.danger)),
              ),
              const SizedBox(height: 10),
              for (var i = 0; i < overdue.length; i++) ...[
                if (i > 0) const SizedBox(height: 10),
                _TodayItemCard(
                  item: overdue[i],
                  todayDate: data.todayDate,
                  showDate: true,
                  overdueMark: true,
                  onTap: () => _openItem(overdue[i]),
                  onComplete: () => _completeStudyItem(overdue[i], offline),
                ),
              ],
            ],
            if (data.upcomingCount > 0) ...[
              const SizedBox(height: 20),
              _UpcomingSection(
                count: data.upcomingCount,
                open: _upcomingOpen,
                loading: _upcomingLoading,
                items: _upcomingItems,
                error: _upcomingError,
                todayDate: data.todayDate,
                onToggle: _toggleUpcoming,
                onRetry: _loadUpcoming,
                onTapItem: _openItem,
                onCompleteItem: (item) => _completeStudyItem(item, offline),
              ),
            ],
            if (data.nextSession != null) ...[
              const SizedBox(height: 20),
              _NextSessionCard(session: data.nextSession!, todayDate: data.todayDate),
            ],
            const SizedBox(height: 8),
          ],
        );
      },
    );
  }
}

class _TopSummary extends StatelessWidget {
  const _TopSummary({required this.exam, required this.streak, required this.week});
  final ExamCountdown? exam;
  final StreakInfo streak;
  final WeekProgress week;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    final text = Theme.of(context).textTheme;
    return Panel(
      child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Wrap(spacing: 12, runSpacing: 10, crossAxisAlignment: WrapCrossAlignment.center, children: [
          if (exam != null)
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
              decoration: BoxDecoration(color: c.brandSoft, borderRadius: BorderRadius.circular(radiusControl)),
              child: Column(crossAxisAlignment: CrossAxisAlignment.start, mainAxisSize: MainAxisSize.min, children: [
                if (exam!.name.trim().isNotEmpty)
                  Text(exam!.name, style: TextStyle(fontSize: 13, color: c.brandText, fontWeight: FontWeight.w600)),
                Text(
                  exam!.isEstimated
                      ? 'Sınavına ${exam!.daysLeft} gün, tahmini tarih'
                      : 'Sınavına ${exam!.daysLeft} gün',
                  style: text.titleMedium?.copyWith(color: c.brandText),
                ),
              ]),
            ),
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
            decoration: BoxDecoration(color: c.muted, borderRadius: BorderRadius.circular(radiusControl)),
            child: Row(mainAxisSize: MainAxisSize.min, children: [
              Icon(Icons.local_fire_department_rounded, size: 20, color: c.brandText),
              const SizedBox(width: 6),
              Flexible(
                child: Text('${streak.currentStreak} gün seri',
                    style: TextStyle(color: c.text, fontWeight: FontWeight.w600)),
              ),
            ]),
          ),
        ]),
        const SizedBox(height: 14),
        Text('Bu hafta: ${week.completed} / ${week.planned} görev',
            style: TextStyle(color: c.text2, fontWeight: FontWeight.w600)),
        const SizedBox(height: 8),
        ClipRRect(
          borderRadius: BorderRadius.circular(radiusControl),
          child: LinearProgressIndicator(
            value: week.ratio,
            minHeight: 8,
            backgroundColor: c.muted,
            color: c.brand,
          ),
        ),
      ]),
    );
  }
}

class _NextStepCard extends StatelessWidget {
  const _NextStepCard({
    required this.step,
    required this.todayDate,
    required this.onTap,
    required this.onComplete,
  });

  final NextStepData step;
  final DateTime todayDate;
  final VoidCallback onTap, onComplete;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    final cs = Theme.of(context).colorScheme;
    final item = step.item;
    final canTap = item.kind == 'study' || item.kind == 'assignment';
    final canComplete = item.kind == 'study' && item.planId != null && item.planId!.isNotEmpty;

    return DecoratedBox(
      decoration: BoxDecoration(
        borderRadius: BorderRadius.circular(radiusCard),
        boxShadow: c.shadow,
        border: Border.all(color: c.honey, width: 2),
      ),
      child: Material(
        color: c.surface,
        borderRadius: BorderRadius.circular(radiusCard),
        clipBehavior: Clip.antiAlias,
        child: InkWell(
          onTap: canTap ? onTap : null,
          child: Padding(
            padding: const EdgeInsets.all(16),
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Wrap(spacing: 8, runSpacing: 6, crossAxisAlignment: WrapCrossAlignment.center, children: [
                Container(
                  padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
                  decoration: BoxDecoration(color: c.honey, borderRadius: BorderRadius.circular(radiusControl)),
                  child: Text('Sıradaki iş', style: TextStyle(fontSize: 13, fontWeight: FontWeight.w700, color: cs.onSecondary)),
                ),
                if (step.overdue)
                  Container(
                    padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
                    decoration: BoxDecoration(color: c.dangerSoft, borderRadius: BorderRadius.circular(radiusControl)),
                    child: Text('Gecikti', style: TextStyle(fontSize: 13, fontWeight: FontWeight.w600, color: c.danger)),
                  ),
              ]),
              const SizedBox(height: 10),
              Row(crossAxisAlignment: CrossAxisAlignment.center, children: [
                Expanded(child: _ItemDetails(item: item, todayDate: todayDate, showDate: step.overdue)),
                if (canComplete) ...[
                  const SizedBox(width: 8),
                  _CompleteButton(onPressed: onComplete),
                ],
              ]),
            ]),
          ),
        ),
      ),
    );
  }
}

class _TodayItemCard extends StatelessWidget {
  const _TodayItemCard({
    required this.item,
    required this.todayDate,
    required this.onTap,
    required this.onComplete,
    this.showDate = false,
    this.overdueMark = false,
  });

  final TodayItem item;
  final DateTime todayDate;
  final VoidCallback onTap, onComplete;
  final bool showDate, overdueMark;

  @override
  Widget build(BuildContext context) {
    final canTap = item.kind == 'study' || item.kind == 'assignment';
    final canComplete = item.kind == 'study' && item.planId != null && item.planId!.isNotEmpty;

    return Panel(
      padding: EdgeInsets.zero,
      child: InkWell(
        onTap: canTap ? onTap : null,
        child: ConstrainedBox(
          constraints: const BoxConstraints(minHeight: 56),
          child: Padding(
            padding: const EdgeInsets.all(14),
            child: Row(crossAxisAlignment: CrossAxisAlignment.center, children: [
              Expanded(child: _ItemDetails(item: item, todayDate: todayDate, showDate: showDate, overdueMark: overdueMark)),
              if (canComplete) ...[
                const SizedBox(width: 8),
                _CompleteButton(onPressed: onComplete),
              ],
            ]),
          ),
        ),
      ),
    );
  }
}

class _ItemDetails extends StatelessWidget {
  const _ItemDetails({required this.item, required this.todayDate, this.showDate = false, this.overdueMark = false});
  final TodayItem item;
  final DateTime todayDate;
  final bool showDate, overdueMark;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    final text = Theme.of(context).textTheme;
    final itemDay = item.day;
    final kindTag = switch (item.kind) {
      'assignment' => 'Ödev',
      'decision' => 'Karar',
      _ => null,
    };

    return Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
      if (showDate && itemDay != null || item.lessonName != null || kindTag != null) ...[
        Wrap(spacing: 8, runSpacing: 4, crossAxisAlignment: WrapCrossAlignment.center, children: [
          if (showDate && itemDay != null)
            Text(dayLabel(itemDay, todayDate),
                style: TextStyle(fontSize: 13, color: overdueMark ? c.danger : c.text2, fontWeight: FontWeight.w600)),
          if (item.lessonName != null)
            Text(item.lessonName!, style: TextStyle(fontSize: 13, color: c.brandText, fontWeight: FontWeight.w600)),
          if (kindTag != null)
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
              decoration: BoxDecoration(color: c.muted, borderRadius: BorderRadius.circular(radiusControl)),
              child: Text(kindTag, style: TextStyle(fontSize: 12, color: c.text2, fontWeight: FontWeight.w600)),
            ),
        ]),
        const SizedBox(height: 4),
      ],
      Text(item.title, style: text.titleMedium),
      const SizedBox(height: 4),
      Wrap(spacing: 12, runSpacing: 4, children: [
        if (item.startMinute != null)
          Text(clock(item.startMinute!), style: TextStyle(fontSize: 14, color: c.text2)),
        if (item.minutes != null && item.minutes! > 0)
          Text('${item.minutes} dk', style: TextStyle(fontSize: 14, color: c.text2)),
        if (item.dueAt != null)
          Text('Son teslim: ${istanbulDateTime(item.dueAt!)}', style: TextStyle(fontSize: 14, color: c.text2)),
      ]),
      if (item.resourceText != null) ...[
        const SizedBox(height: 4),
        Text(item.resourceText!, style: TextStyle(fontSize: 14, color: c.text2)),
      ],
      if (item.kind == 'decision') ...[
        const SizedBox(height: 4),
        Text('Web sitesinden değerlendirilir', style: TextStyle(fontSize: 13, color: c.text2, fontWeight: FontWeight.w600)),
      ],
    ]);
  }
}

class _CompleteButton extends StatelessWidget {
  const _CompleteButton({required this.onPressed});
  final VoidCallback onPressed;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    return Semantics(
      button: true,
      label: 'Tamamla',
      child: IconButton(
        onPressed: onPressed,
        tooltip: 'Tamamla',
        constraints: const BoxConstraints.tightFor(width: 48, height: 48),
        style: IconButton.styleFrom(
          shape: const CircleBorder(),
          backgroundColor: c.brandSoft,
          foregroundColor: c.brandText,
          side: BorderSide(color: c.brand),
        ),
        icon: const Icon(Icons.check_rounded),
      ),
    );
  }
}

class _UpcomingSection extends StatelessWidget {
  const _UpcomingSection({
    required this.count,
    required this.open,
    required this.loading,
    required this.items,
    required this.error,
    required this.todayDate,
    required this.onToggle,
    required this.onRetry,
    required this.onTapItem,
    required this.onCompleteItem,
  });

  final int count;
  final bool open, loading;
  final List<TodayItem>? items;
  final String? error;
  final DateTime todayDate;
  final VoidCallback onToggle, onRetry;
  final ValueChanged<TodayItem> onTapItem, onCompleteItem;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    final text = Theme.of(context).textTheme;
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Panel(
        padding: EdgeInsets.zero,
        child: InkWell(
          onTap: onToggle,
          child: ConstrainedBox(
            constraints: const BoxConstraints(minHeight: 52),
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 12),
              child: Row(children: [
                Expanded(child: Text('Yaklaşanlar ($count)', style: text.titleMedium)),
                Icon(open ? Icons.expand_less_rounded : Icons.expand_more_rounded, color: c.text2),
              ]),
            ),
          ),
        ),
      ),
      if (open) ...[
        const SizedBox(height: 10),
        if (loading)
          const Padding(padding: EdgeInsets.symmetric(vertical: 16), child: Center(child: CircularProgressIndicator(semanticsLabel: 'Yükleniyor')))
        else if (error != null) ...[
          ErrorNote(error!),
          const SizedBox(height: 8),
          OutlinedButton(onPressed: onRetry, child: const Text('Tekrar dene')),
        ] else if (items == null || items!.isEmpty)
          Panel(child: Text('Yaklaşan görev yok.', style: TextStyle(color: c.text2)))
        else
          for (var i = 0; i < items!.length; i++) ...[
            if (i > 0) const SizedBox(height: 10),
            _TodayItemCard(
              item: items![i],
              todayDate: todayDate,
              showDate: true,
              onTap: () => onTapItem(items![i]),
              onComplete: () => onCompleteItem(items![i]),
            ),
          ],
      ],
    ]);
  }
}

class _NextSessionCard extends StatelessWidget {
  const _NextSessionCard({required this.session, required this.todayDate});
  final NextSession session;
  final DateTime todayDate;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    final text = Theme.of(context).textTheme;
    final tr = istanbul(session.scheduledDate);
    final link = session.httpsLink;
    final timeStr = '${dayLabel(tr, todayDate)}, ${clock(tr.hour * 60 + tr.minute)}';
    final detail = session.durationMinutes > 0 ? '$timeStr, ${session.durationMinutes} dk' : timeStr;

    return Panel(
      child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Row(children: [
          Icon(Icons.videocam_outlined, color: c.brandText),
          const SizedBox(width: 8),
          Expanded(child: Text('Sıradaki görüşme', style: TextStyle(color: c.brandText, fontWeight: FontWeight.w600))),
        ]),
        const SizedBox(height: 8),
        Text(session.title.isEmpty ? 'Koçluk görüşmesi' : session.title, style: text.titleMedium),
        const SizedBox(height: 4),
        Text(detail, style: TextStyle(color: c.text2)),
        if (link != null) ...[
          const SizedBox(height: 12),
          FilledButton.icon(
            onPressed: () => launchUrl(link, mode: LaunchMode.externalApplication),
            icon: const Icon(Icons.open_in_new_rounded),
            label: const Text('Görüşmeye katıl'),
          ),
        ],
      ]),
    );
  }
}
