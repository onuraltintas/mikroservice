import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api.dart';
import '../../core/dates.dart';

/// Bumped after any study task mutation so Today and Plan screens refresh.
final studyRevisionProvider = StateProvider<int>((ref) => 0);

const teacherPlansCode = 'Authorization.TeacherPlans';
const teacherPlansMessage = 'Planını öğretmenin yönetiyor. Bu görevi atlamak için öğretmenine yaz.';
const conflictCode = 'StudyPlanning.Conflict';
const conflictMessage = 'Plan değişmiş. Güncel hali yüklendi, tekrar dene.';
const offlineWriteMessage = 'Değişiklik yapmak için internet gerekir.';
const undoReasonText = 'Yanlışlıkla tamamlandı olarak işaretledim.';

@immutable
class PlanSummary {
  const PlanSummary({required this.id, required this.version, required this.title, required this.status});
  final String id, title, status;
  final int version;

  factory PlanSummary.fromJson(Json j) => PlanSummary(
      id: '${j['id'] ?? ''}', version: _int(j['version']) ?? 0, title: '${j['title'] ?? ''}', status: '${j['status'] ?? ''}');
}

@immutable
class WeeklySource {
  const WeeklySource({required this.timeZoneId, required this.startDate, required this.endDate});
  final String timeZoneId, startDate, endDate;

  factory WeeklySource.fromJson(Json j) => WeeklySource(
      timeZoneId: '${j['timeZoneId'] ?? ''}', startDate: '${j['startDate'] ?? ''}', endDate: '${j['endDate'] ?? ''}');
}

@immutable
class PlanTask {
  const PlanTask({
    required this.id,
    required this.plannedDate,
    required this.title,
    required this.plannedMinutes,
    required this.isPinned,
    required this.isCompleted,
    this.actualMinutes,
    this.completedAt,
    this.sourceName,
    this.plannedQuestions,
    this.actualQuestions,
    this.plannedStartMinute,
    this.lessonName,
    this.remainingMinutes,
    this.remainingQuestions,
    this.skippedAt,
    this.planKind,
    this.planReason,
    this.resourceFrom,
    this.resourceTo,
    this.resourceName,
    this.resourceUnit,
  });

  final String id, plannedDate, title;
  final int plannedMinutes;
  final bool isPinned, isCompleted;
  final int? actualMinutes, plannedQuestions, actualQuestions, plannedStartMinute, remainingMinutes, remainingQuestions;
  final DateTime? completedAt, skippedAt;
  final String? sourceName, lessonName, planKind, planReason, resourceFrom, resourceTo, resourceName, resourceUnit;

  DateTime get day => parseDay(plannedDate);
  bool get isSkipped => skippedAt != null;
  bool get isPartial => !isCompleted && !isSkipped && ((actualMinutes ?? 0) > 0 || (remainingMinutes ?? 0) > 0);

  bool get completedToday {
    if (!isCompleted || completedAt == null) return false;
    return dateOnly(istanbul(completedAt!)) == dateOnly(today());
  }

  bool isOverdue(DateTime nowTr, {bool activePlan = true}) {
    if (!activePlan || isCompleted || isSkipped) return false;
    final todayTr = DateTime.utc(nowTr.year, nowTr.month, nowTr.day);
    final d = day;
    if (d.isBefore(todayTr)) return true;
    if (d == todayTr && plannedStartMinute != null) {
      return (nowTr.hour * 60 + nowTr.minute) >= (plannedStartMinute! + plannedMinutes);
    }
    return false;
  }

  String? get kindLabel => switch (planKind) {
        'Learn' => 'Yeni konu',
        'Review' => 'Tekrar',
        'Refresh' => 'Kısa tekrar',
        'Spaced' => 'Aralıklı tekrar',
        _ => null,
      };

  String? get resourceText {
    final name = _clean(resourceName) ?? _clean(sourceName);
    final unit = switch (resourceUnit) {
      'Page' => 'sayfa',
      'Test' => 'test',
      'Question' => 'soru',
      _ => null,
    };
    final from = _clean(resourceFrom);
    final to = _clean(resourceTo);
    final range = from != null && to != null ? (from == to ? from : '$from–$to') : (from ?? to);
    final detail = [if (unit != null) unit, if (range != null) range].join(' ');
    final parts = [if (name != null) name, if (detail.isNotEmpty) detail];
    return parts.isEmpty ? null : parts.join(', ');
  }

  factory PlanTask.fromJson(Json j) => PlanTask(
      id: '${j['id'] ?? ''}',
      plannedDate: '${j['plannedDate'] ?? ''}',
      title: '${j['title'] ?? ''}',
      plannedMinutes: _int(j['plannedMinutes']) ?? 0,
      isPinned: j['isPinned'] == true,
      isCompleted: j['isCompleted'] == true,
      actualMinutes: _int(j['actualMinutes']),
      completedAt: _dateTime(j['completedAt']),
      sourceName: _str(j['sourceName']),
      plannedQuestions: _int(j['plannedQuestions']),
      actualQuestions: _int(j['actualQuestions']),
      plannedStartMinute: _int(j['plannedStartMinute']),
      lessonName: _str(j['lessonName']),
      remainingMinutes: _int(j['remainingMinutes']),
      remainingQuestions: _int(j['remainingQuestions']),
      skippedAt: _dateTime(j['skippedAt']),
      planKind: _str(j['planKind']),
      planReason: _str(j['planReason']),
      resourceFrom: j['resourceFrom']?.toString(),
      resourceTo: j['resourceTo']?.toString(),
      resourceName: _str(j['resourceName']),
      resourceUnit: _str(j['resourceUnit']));
}

@immutable
class Plan {
  const Plan({
    required this.id,
    required this.version,
    required this.title,
    required this.status,
    this.weeklySource,
    required this.tasks,
  });

  final String id, title, status;
  final int version;
  final WeeklySource? weeklySource;
  final List<PlanTask> tasks;

  bool get isActive => status == 'Active';

  PlanTask? taskById(String taskId) {
    for (final t in tasks) {
      if (t.id == taskId) return t;
    }
    return null;
  }

  List<PlanTask> tasksForDay(DateTime day) {
    final key = dateOnly(day);
    final list = tasks.where((t) => t.plannedDate.startsWith(key)).toList();
    list.sort(_compareTasks);
    return list;
  }

  List<PlanTask> overdueTasks(DateTime nowTr) {
    if (!isActive) return const [];
    final list = tasks.where((t) => t.isOverdue(nowTr, activePlan: true)).toList();
    list.sort((a, b) {
      final d = a.plannedDate.compareTo(b.plannedDate);
      return d != 0 ? d : _compareTasks(a, b);
    });
    return list;
  }

  Map<String, int> countsByDate() {
    final map = <String, int>{};
    for (final t in tasks) {
      final key = t.plannedDate.length >= 10 ? t.plannedDate.substring(0, 10) : t.plannedDate;
      map[key] = (map[key] ?? 0) + 1;
    }
    return map;
  }

  factory Plan.fromJson(Json j) => Plan(
      id: '${j['id'] ?? ''}',
      version: _int(j['version']) ?? 0,
      title: '${j['title'] ?? ''}',
      status: '${j['status'] ?? ''}',
      weeklySource: j['weeklySource'] is Map ? WeeklySource.fromJson(Map<String, dynamic>.from(j['weeklySource'] as Map)) : null,
      tasks: [
        for (final item in (j['tasks'] as List? ?? const []))
          if (item is Map) PlanTask.fromJson(Map<String, dynamic>.from(item)),
      ]);
}

@immutable
class PlanPermission {
  const PlanPermission({required this.hasTeacher, required this.allowedByTeacher, required this.studentMayPlan});
  final bool hasTeacher, allowedByTeacher, studentMayPlan;

  factory PlanPermission.fromJson(Json j) => PlanPermission(
      hasTeacher: j['hasTeacher'] == true,
      allowedByTeacher: j['allowedByTeacher'] == true,
      studentMayPlan: j['studentMayPlan'] == true);
}

/// Captures partial progress recorded on a task prior to completion so undo can restore it.
@immutable
class TaskUndoSnapshot {
  const TaskUndoSnapshot({this.actualMinutes = 0, this.actualQuestions, this.remainingMinutes, this.remainingQuestions});
  final int actualMinutes;
  final int? actualQuestions, remainingMinutes, remainingQuestions;

  bool get hasPartial => actualMinutes > 0 || actualQuestions != null || remainingMinutes != null || remainingQuestions != null;

  factory TaskUndoSnapshot.fromTask(PlanTask task) => TaskUndoSnapshot(
      actualMinutes: task.actualMinutes ?? 0,
      actualQuestions: task.actualQuestions,
      remainingMinutes: task.remainingMinutes,
      remainingQuestions: task.remainingQuestions);
}

final Map<String, TaskUndoSnapshot> _undoSnapshots = {};

void rememberUndoSnapshot(String taskId, TaskUndoSnapshot snapshot) => _undoSnapshots[taskId] = snapshot;
TaskUndoSnapshot? peekUndoSnapshot(String taskId) => _undoSnapshots[taskId];
void clearUndoSnapshot(String taskId) => _undoSnapshots.remove(taskId);

int _compareTasks(PlanTask a, PlanTask b) {
  final am = a.plannedStartMinute, bm = b.plannedStartMinute;
  if (am != null && bm != null) return am.compareTo(bm);
  if (am != null) return -1;
  if (bm != null) return 1;
  return a.title.compareTo(b.title);
}

int? _int(dynamic v) => v is num ? v.toInt() : (v is String ? int.tryParse(v) : null);
String? _str(dynamic v) => v is String ? v : null;
String? _clean(String? s) => s != null && s.trim().isNotEmpty ? s.trim() : null;
DateTime? _dateTime(dynamic v) => v is String && v.isNotEmpty ? DateTime.tryParse(v) : null;

/// Parses a `{data: Plan}` envelope (or bare Plan); returns null for the empty marker.
Plan? parsePlanEnvelope(dynamic raw) {
  if (raw == null || raw is! Map) return null;
  if (raw['noActivePlan'] == true) return null;
  final inner = raw['data'] is Map ? raw['data'] as Map : raw;
  return Plan.fromJson(Map<String, dynamic>.from(inner));
}

Plan parsePlanRequired(dynamic raw) {
  final plan = parsePlanEnvelope(raw);
  if (plan == null) throw const ApiError('Plan bilgisi okunamadı.');
  return plan;
}

class PlanApi {
  const PlanApi(this.api);
  final Api api;

  /// Fetches the active plan detail JSON (or a sentinel map if no active plan exists).
  Future<dynamic> fetchActivePlanRaw() async {
    final list = await api.get('/api/coaching/study-planning/plans',
        query: const {'pageNumber': 1, 'pageSize': 20, 'status': 'Active'});
    final items = _extractItems(list);
    PlanSummary? active;
    for (final raw in items) {
      if (raw is! Map) continue;
      final s = PlanSummary.fromJson(Map<String, dynamic>.from(raw));
      if (s.status == 'Active') {
        active = s;
        break;
      }
    }
    if (active == null || active.id.isEmpty) return const {'noActivePlan': true};
    return fetchPlanDetailRaw(active.id);
  }

  Future<dynamic> fetchPlanDetailRaw(String planId) => api.get('/api/coaching/study-planning/plans/$planId');

  Future<PlanPermission> fetchPermission() async {
    final res = await api.get('/api/coaching/study-planning/permission');
    final data = res is Map && res['data'] is Map ? Map<String, dynamic>.from(res['data'] as Map) : (res is Map ? Map<String, dynamic>.from(res) : const <String, dynamic>{});
    return PlanPermission.fromJson(data);
  }

  Future<({Plan plan, dynamic raw})> completeTask(
    String planId,
    String taskId, {
    required int expectedVersion,
    required int actualMinutes,
    int? actualQuestions,
  }) async {
    final raw = await api.put('/api/coaching/study-planning/plans/$planId/tasks/$taskId/completion', {
      'expectedVersion': expectedVersion,
      'actualMinutes': actualMinutes,
      'actualQuestions': actualQuestions,
    });
    return (plan: parsePlanRequired(raw), raw: raw);
  }

  Future<({Plan plan, dynamic raw})> recordProgress(
    String planId,
    String taskId, {
    required int expectedVersion,
    required int actualMinutes,
    int? actualQuestions,
    required int remainingMinutes,
    int? remainingQuestions,
  }) async {
    final raw = await api.put('/api/coaching/study-planning/plans/$planId/tasks/$taskId/progress', {
      'expectedVersion': expectedVersion,
      'actualMinutes': actualMinutes,
      'actualQuestions': actualQuestions,
      'isCompleted': false,
      'remainingMinutes': remainingMinutes,
      'remainingQuestions': remainingQuestions,
    });
    return (plan: parsePlanRequired(raw), raw: raw);
  }

  Future<({Plan plan, dynamic raw})> undoCompletion(
    String planId,
    String taskId, {
    required int expectedVersion,
    TaskUndoSnapshot? restore,
  }) async {
    final hasPartial = restore != null && restore.hasPartial;
    final raw = await api.post('/api/coaching/study-planning/plans/$planId/tasks/$taskId/realization-corrections', {
      'expectedVersion': expectedVersion,
      'actualMinutes': hasPartial ? restore.actualMinutes : 0,
      'actualQuestions': hasPartial ? restore.actualQuestions : null,
      'isCompleted': false,
      if (hasPartial && restore.remainingMinutes != null) 'remainingMinutes': restore.remainingMinutes,
      if (hasPartial && restore.remainingQuestions != null) 'remainingQuestions': restore.remainingQuestions,
      'reason': undoReasonText,
    });
    return (plan: parsePlanRequired(raw), raw: raw);
  }

  Future<({Plan plan, dynamic raw})> skipTask(String planId, String taskId, {required int expectedVersion}) async {
    final raw = await api.put('/api/coaching/study-planning/plans/$planId/tasks/$taskId/skip', {
      'expectedVersion': expectedVersion,
    });
    return (plan: parsePlanRequired(raw), raw: raw);
  }

  static List<dynamic> _extractItems(dynamic res) {
    if (res is Map) {
      if (res['data'] is Map && (res['data'] as Map)['items'] is List) return (res['data'] as Map)['items'] as List;
      if (res['items'] is List) return res['items'] as List;
    }
    return const [];
  }
}
