import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/cache.dart';
import '../../core/dates.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';
import 'plan_api.dart';

/// Shows task state as icon + text (never colour alone).
class TaskStatusBadge extends StatelessWidget {
  const TaskStatusBadge({super.key, required this.task, required this.nowTr, this.activePlan = true});
  final PlanTask task;
  final DateTime nowTr;
  final bool activePlan;

  @override
  Widget build(BuildContext context) {
    final c = context.colors;
    final (IconData icon, String label, Color fg, Color bg)? spec = task.isCompleted
        ? (Icons.check_circle_rounded, 'Tamamlandı', c.brandText, c.brandSoft)
        : task.isSkipped
            ? (Icons.block_rounded, 'Atlandı', c.text2, c.muted)
            : task.isOverdue(nowTr, activePlan: activePlan)
                ? (Icons.schedule_rounded, 'Gecikti', c.danger, c.dangerSoft)
                : task.isPartial
                    ? (Icons.timelapse_rounded, 'Kısmen yapıldı', c.brandText, c.brandSoft)
                    : null;
    if (spec == null) return const SizedBox.shrink();
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
      decoration: BoxDecoration(color: spec.$4, borderRadius: BorderRadius.circular(radiusControl)),
      child: Row(mainAxisSize: MainAxisSize.min, children: [
        Icon(spec.$1, size: 16, color: spec.$3),
        const SizedBox(width: 6),
        Flexible(child: Text(spec.$2, style: TextStyle(fontSize: 13, fontWeight: FontWeight.w600, color: spec.$3))),
      ]),
    );
  }
}

/// Shows the post-completion SnackBar with an undo action restoring prior partial progress when present.
void showCompletedSnackBar(
  ScaffoldMessengerState messenger,
  WidgetRef ref, {
  required String planId,
  required String taskId,
  required int completedVersion,
  required TaskUndoSnapshot snapshot,
  void Function(Plan plan)? onUndone,
}) {
  final api = ref.read(apiProvider);
  final cache = ref.read(cacheProvider);
  final userId = ref.read(sessionProvider).account?.id;
  final revNotifier = ref.read(studyRevisionProvider.notifier);

  messenger
    ..hideCurrentSnackBar()
    ..showSnackBar(SnackBar(
      content: const Text('Görev tamamlandı.'),
      persist: false,
      duration: const Duration(seconds: 8),
      action: SnackBarAction(
        label: 'Geri al',
        onPressed: () async {
          final planApi = PlanApi(api);
          try {
            final res = await planApi.undoCompletion(planId, taskId, expectedVersion: completedVersion, restore: snapshot);
            clearUndoSnapshot(taskId);
            if (userId != null && userId.isNotEmpty) await cache.write(userId, 'plan', res.raw);
            revNotifier.state++;
            onUndone?.call(res.plan);
            messenger
              ..hideCurrentSnackBar()
              ..showSnackBar(const SnackBar(content: Text('Tamamlama geri alındı.')));
          } on ApiError catch (e) {
            if (e.code == conflictCode) {
              try {
                final freshRaw = await planApi.fetchPlanDetailRaw(planId);
                final fresh = parsePlanRequired(freshRaw);
                if (userId != null && userId.isNotEmpty) await cache.write(userId, 'plan', freshRaw);
                revNotifier.state++;
                onUndone?.call(fresh);
              } catch (_) {}
              messenger
                ..hideCurrentSnackBar()
                ..showSnackBar(const SnackBar(content: Text(conflictMessage)));
            } else {
              messenger
                ..hideCurrentSnackBar()
                ..showSnackBar(SnackBar(content: Text(e.message)));
            }
          } catch (_) {
            messenger
              ..hideCurrentSnackBar()
              ..showSnackBar(const SnackBar(content: Text('Bir sorun oluştu. Tekrar dene.')));
          }
        },
      ),
    ));
}

/// Opens a completion bottom sheet from Today; fetches the latest plan detail so the version is current.
Future<void> showTaskCompletionSheet(
  BuildContext context,
  WidgetRef ref, {
  required String planId,
  required String taskId,
  required String fallbackTitle,
  int? fallbackMinutes,
  bool offline = false,
}) =>
    showModalBottomSheet<void>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      showDragHandle: true,
      builder: (_) => _QuickCompleteSheet(
        planId: planId,
        taskId: taskId,
        fallbackTitle: fallbackTitle,
        fallbackMinutes: fallbackMinutes,
        initialOffline: offline,
      ),
    );

class _QuickCompleteSheet extends ConsumerStatefulWidget {
  const _QuickCompleteSheet({
    required this.planId,
    required this.taskId,
    required this.fallbackTitle,
    this.fallbackMinutes,
    required this.initialOffline,
  });

  final String planId, taskId, fallbackTitle;
  final int? fallbackMinutes;
  final bool initialOffline;

  @override
  ConsumerState<_QuickCompleteSheet> createState() => _QuickCompleteSheetState();
}

class _QuickCompleteSheetState extends ConsumerState<_QuickCompleteSheet> {
  final _minutes = TextEditingController(), _questions = TextEditingController();
  Plan? _plan;
  PlanTask? _task;
  bool _loading = true, _busy = false, _offline = false;
  String? _error, _loadError;

  @override
  void initState() {
    super.initState();
    _offline = widget.initialOffline;
    if (widget.fallbackMinutes != null && widget.fallbackMinutes! > 0) {
      _minutes.text = '${widget.fallbackMinutes}';
    }
    _fetchDetail();
  }

  @override
  void dispose() {
    _minutes.dispose();
    _questions.dispose();
    super.dispose();
  }

  Future<void> _fetchDetail() async {
    setState(() { _loading = true; _loadError = null; });
    try {
      final raw = await PlanApi(ref.read(apiProvider)).fetchPlanDetailRaw(widget.planId);
      final plan = parsePlanRequired(raw);
      final userId = ref.read(sessionProvider).account?.id;
      if (userId != null && userId.isNotEmpty) await ref.read(cacheProvider).write(userId, 'plan', raw);
      if (!mounted) return;
      final task = plan.taskById(widget.taskId);
      if (task == null) {
        setState(() { _loading = false; _loadError = 'Görev bulunamadı.'; });
        return;
      }
      _applyTask(plan, task);
      setState(() { _loading = false; _offline = false; });
    } on ApiError catch (e) {
      if (!mounted) return;
      if (e.status == null || e.status! >= 500) {
        setState(() { _loading = false; _offline = true; _loadError = null; });
      } else {
        setState(() { _loading = false; _loadError = e.message; });
      }
    } catch (_) {
      if (mounted) setState(() { _loading = false; _loadError = 'Bir sorun oluştu. Tekrar dene.'; });
    }
  }

  void _applyTask(Plan plan, PlanTask task) {
    _plan = plan;
    _task = task;
    final prefill = math.max(task.plannedMinutes, task.actualMinutes ?? 0);
    _minutes.text = prefill > 0 ? '$prefill' : '';
    _questions.text = task.actualQuestions != null ? '${task.actualQuestions}' : '';
  }

  Future<void> _submit() async {
    if (_busy || _offline || _plan == null || _task == null) return;
    final mins = int.tryParse(_minutes.text.trim());
    if (mins == null || mins < 1 || mins > 1440) {
      setState(() => _error = '1 ile 1440 arasında bir dakika yaz.');
      return;
    }
    int? qs;
    final qText = _questions.text.trim();
    if (qText.isNotEmpty) {
      qs = int.tryParse(qText);
      if (qs == null || qs < 0 || qs > 100000) {
        setState(() => _error = '0 ile 100000 arasında bir soru sayısı yaz.');
        return;
      }
    }

    FocusScope.of(context).unfocus();
    setState(() { _busy = true; _error = null; });
    final planApi = PlanApi(ref.read(apiProvider));
    final snapshot = TaskUndoSnapshot.fromTask(_task!);
    final messenger = ScaffoldMessenger.of(context);
    try {
      final res = await planApi.completeTask(_plan!.id, _task!.id,
          expectedVersion: _plan!.version, actualMinutes: mins, actualQuestions: qs);
      rememberUndoSnapshot(_task!.id, snapshot);
      final userId = ref.read(sessionProvider).account?.id;
      if (userId != null && userId.isNotEmpty) await ref.read(cacheProvider).write(userId, 'plan', res.raw);
      ref.read(studyRevisionProvider.notifier).state++;
      if (!mounted) return;
      Navigator.of(context).pop();
      showCompletedSnackBar(messenger, ref,
          planId: res.plan.id, taskId: _task!.id, completedVersion: res.plan.version, snapshot: snapshot);
    } on ApiError catch (e) {
      if (!mounted) return;
      if (e.code == conflictCode) {
        await _reloadOnConflict();
      } else {
        setState(() => _error = e.message);
      }
    } catch (_) {
      if (mounted) setState(() => _error = 'Bir sorun oluştu. Tekrar dene.');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _reloadOnConflict() async {
    try {
      final raw = await PlanApi(ref.read(apiProvider)).fetchPlanDetailRaw(widget.planId);
      final plan = parsePlanRequired(raw);
      final userId = ref.read(sessionProvider).account?.id;
      if (userId != null && userId.isNotEmpty) await ref.read(cacheProvider).write(userId, 'plan', raw);
      ref.read(studyRevisionProvider.notifier).state++;
      if (!mounted) return;
      final task = plan.taskById(widget.taskId);
      if (task != null) _applyTask(plan, task);
      setState(() => _error = conflictMessage);
    } catch (_) {
      if (mounted) setState(() => _error = conflictMessage);
    }
  }

  @override
  Widget build(BuildContext context) {
    final bottom = MediaQuery.viewInsetsOf(context).bottom;
    final text = Theme.of(context).textTheme;
    final title = _task?.title ?? widget.fallbackTitle;
    return Padding(
      padding: EdgeInsets.fromLTRB(16, 0, 16, 16 + bottom),
      child: SingleChildScrollView(
        child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          Semantics(header: true, child: Text('Görevi tamamla', style: text.titleLarge)),
          const SizedBox(height: 4),
          Text(title, style: TextStyle(color: context.colors.text2)),
          const SizedBox(height: 16),
          if (_loading)
            const Padding(padding: EdgeInsets.symmetric(vertical: 24), child: Center(child: CircularProgressIndicator(semanticsLabel: 'Yükleniyor')))
          else if (_loadError != null) ...[
            ErrorNote(_loadError!),
            const SizedBox(height: 12),
            OutlinedButton(onPressed: _fetchDetail, child: const Text('Tekrar dene')),
          ] else if (_task?.isCompleted == true) ...[
            Text('Bu görev zaten tamamlanmış.', style: TextStyle(color: context.colors.text2)),
            const SizedBox(height: 12),
            FilledButton(onPressed: () => Navigator.of(context).pop(), child: const Text('Kapat')),
          ] else ...[
            if (_offline) ...[
              ErrorNote(offlineWriteMessage),
              const SizedBox(height: 12),
            ],
            TextField(
              controller: _minutes,
              enabled: !_busy && !_offline,
              keyboardType: TextInputType.number,
              inputFormatters: [FilteringTextInputFormatter.digitsOnly],
              decoration: const InputDecoration(labelText: 'Çalıştığın süre (dakika)'),
            ),
            const SizedBox(height: 12),
            TextField(
              controller: _questions,
              enabled: !_busy && !_offline,
              keyboardType: TextInputType.number,
              inputFormatters: [FilteringTextInputFormatter.digitsOnly],
              decoration: const InputDecoration(labelText: 'Çözdüğün soru sayısı (isteğe bağlı)'),
            ),
            if (_error != null) ...[const SizedBox(height: 12), ErrorNote(_error!)],
            const SizedBox(height: 16),
            BusyButton(label: 'Tamamladım', busy: _busy, onPressed: _offline ? null : _submit),
          ],
        ]),
      ),
    );
  }
}

class _DetailData {
  const _DetailData({required this.plan, required this.studentMayPlan, this.savedAt});
  final Plan plan;
  final bool studentMayPlan;
  final DateTime? savedAt;
  bool get fromCache => savedAt != null;
}

enum _ActionMode { complete, partial }

/// Full task detail page at `/plan/gorev`, rendered above the navigation shell.
class TaskDetailScreen extends ConsumerStatefulWidget {
  const TaskDetailScreen({super.key, required this.planId, required this.taskId});
  final String planId, taskId;

  @override
  ConsumerState<TaskDetailScreen> createState() => _TaskDetailScreenState();
}

class _TaskDetailScreenState extends ConsumerState<TaskDetailScreen> {
  final _completeMin = TextEditingController(), _completeQ = TextEditingController();
  final _partMin = TextEditingController(), _partRemMin = TextEditingController();
  final _partQ = TextEditingController(), _partRemQ = TextEditingController();

  _DetailData? _data;
  ApiError? _loadError;
  bool _loading = true, _busy = false;
  _ActionMode _mode = _ActionMode.complete;
  String? _formError;

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void dispose() {
    _completeMin.dispose();
    _completeQ.dispose();
    _partMin.dispose();
    _partRemMin.dispose();
    _partQ.dispose();
    _partRemQ.dispose();
    super.dispose();
  }

  Future<void> _load() async {
    if (widget.planId.isEmpty || widget.taskId.isEmpty) {
      setState(() { _loading = false; _loadError = const ApiError('Görev bilgisi eksik.'); });
      return;
    }
    setState(() { _loading = _data == null; _loadError = null; });
    final api = ref.read(apiProvider);
    final cache = ref.read(cacheProvider);
    final userId = ref.read(sessionProvider).account?.id;
    final planApi = PlanApi(api);

    try {
      final loaded = await loadCached<Plan>(
        cache,
        userId,
        'plan',
        () => planApi.fetchPlanDetailRaw(widget.planId),
        parsePlanRequired,
      );
      if (loaded.data.id != widget.planId) {
        throw const ApiError('Görev bulunamadı.', status: 404);
      }
      var studentMayPlan = false;
      if (!loaded.fromCache) {
        try {
          studentMayPlan = (await planApi.fetchPermission()).studentMayPlan;
        } catch (_) {}
      }
      if (!mounted) return;
      _applyData(_DetailData(plan: loaded.data, studentMayPlan: studentMayPlan, savedAt: loaded.savedAt));
    } on ApiError catch (e) {
      if (mounted) setState(() { _loading = false; _loadError = e; });
    } catch (_) {
      if (mounted) setState(() { _loading = false; _loadError = const ApiError('Bir sorun oluştu. Tekrar dene.'); });
    }
  }

  void _applyData(_DetailData data, {bool keepError = false}) {
    final task = data.plan.taskById(widget.taskId);
    if (task != null) _prefill(task);
    setState(() {
      _data = data;
      _loading = false;
      _loadError = null;
      if (!keepError) _formError = null;
    });
  }

  void _prefill(PlanTask task) {
    final done = task.actualMinutes ?? 0;
    final compMin = math.max(task.plannedMinutes, done);
    _completeMin.text = compMin > 0 ? '$compMin' : '';
    _completeQ.text = task.actualQuestions != null ? '${task.actualQuestions}' : '';

    _partMin.text = done > 0 ? '$done' : '';
    final rem = task.remainingMinutes ?? (task.plannedMinutes - done > 0 ? task.plannedMinutes - done : null);
    _partRemMin.text = rem != null && rem > 0 ? '$rem' : '';
    _partQ.text = task.actualQuestions != null ? '${task.actualQuestions}' : '';
    _partRemQ.text = task.remainingQuestions != null ? '${task.remainingQuestions}' : '';
  }

  Future<void> _reloadOnConflict() async {
    final api = ref.read(apiProvider);
    final cache = ref.read(cacheProvider);
    final userId = ref.read(sessionProvider).account?.id;
    try {
      final raw = await PlanApi(api).fetchPlanDetailRaw(widget.planId);
      final plan = parsePlanRequired(raw);
      if (userId != null && userId.isNotEmpty) await cache.write(userId, 'plan', raw);
      ref.read(studyRevisionProvider.notifier).state++;
      if (!mounted) return;
      _applyData(_DetailData(plan: plan, studentMayPlan: _data?.studentMayPlan ?? false), keepError: true);
      setState(() => _formError = conflictMessage);
    } catch (_) {
      if (mounted) setState(() => _formError = conflictMessage);
    }
  }

  Future<void> _saveCache(dynamic raw) async {
    final userId = ref.read(sessionProvider).account?.id;
    if (userId != null && userId.isNotEmpty) await ref.read(cacheProvider).write(userId, 'plan', raw);
  }

  int? _parseOptionalCount(String raw, String fieldError) {
    final t = raw.trim();
    if (t.isEmpty) return null;
    final n = int.tryParse(t);
    if (n == null || n < 0 || n > 100000) throw ApiError(fieldError);
    return n;
  }

  Future<void> _complete(Plan plan, PlanTask task) async {
    if (_busy || _data!.fromCache) return;
    final mins = int.tryParse(_completeMin.text.trim());
    if (mins == null || mins < 1 || mins > 1440) {
      setState(() => _formError = '1 ile 1440 arasında bir dakika yaz.');
      return;
    }
    int? qs;
    try {
      qs = _parseOptionalCount(_completeQ.text, '0 ile 100000 arasında bir soru sayısı yaz.');
    } on ApiError catch (e) {
      setState(() => _formError = e.message);
      return;
    }

    FocusScope.of(context).unfocus();
    setState(() { _busy = true; _formError = null; });
    final snapshot = TaskUndoSnapshot.fromTask(task);
    final messenger = ScaffoldMessenger.of(context);
    try {
      final res = await PlanApi(ref.read(apiProvider)).completeTask(plan.id, task.id,
          expectedVersion: plan.version, actualMinutes: mins, actualQuestions: qs);
      rememberUndoSnapshot(task.id, snapshot);
      await _saveCache(res.raw);
      ref.read(studyRevisionProvider.notifier).state++;
      if (!mounted) return;
      _applyData(_DetailData(plan: res.plan, studentMayPlan: _data!.studentMayPlan));
      showCompletedSnackBar(
        messenger,
        ref,
        planId: res.plan.id,
        taskId: task.id,
        completedVersion: res.plan.version,
        snapshot: snapshot,
        onUndone: (updated) {
          if (mounted) _applyData(_DetailData(plan: updated, studentMayPlan: _data?.studentMayPlan ?? false));
        },
      );
    } on ApiError catch (e) {
      if (!mounted) return;
      if (e.code == conflictCode) {
        await _reloadOnConflict();
      } else {
        setState(() => _formError = e.message);
      }
    } catch (_) {
      if (mounted) setState(() => _formError = 'Bir sorun oluştu. Tekrar dene.');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _savePartial(Plan plan, PlanTask task) async {
    if (_busy || _data!.fromCache) return;
    final recorded = task.actualMinutes ?? 0;
    final mins = int.tryParse(_partMin.text.trim());
    if (mins == null || mins < 1 || mins > 1440) {
      setState(() => _formError = '1 ile 1440 arasında bir toplam süre yaz.');
      return;
    }
    if (mins < recorded) {
      setState(() => _formError = 'Toplam süre daha önce kaydedilen $recorded dakikadan az olamaz.');
      return;
    }
    final remMins = int.tryParse(_partRemMin.text.trim());
    if (remMins == null || remMins < 1 || remMins > 1440) {
      setState(() => _formError = 'Kalan süre 1 ile 1440 arasında olmalı.');
      return;
    }
    int? qs, remQs;
    try {
      qs = _parseOptionalCount(_partQ.text, 'Çözülen soru sayısı 0 ile 100000 arasında olmalı.');
      remQs = _parseOptionalCount(_partRemQ.text, 'Kalan soru sayısı 0 ile 100000 arasında olmalı.');
    } on ApiError catch (e) {
      setState(() => _formError = e.message);
      return;
    }

    FocusScope.of(context).unfocus();
    setState(() { _busy = true; _formError = null; });
    try {
      final res = await PlanApi(ref.read(apiProvider)).recordProgress(
        plan.id,
        task.id,
        expectedVersion: plan.version,
        actualMinutes: mins,
        actualQuestions: qs,
        remainingMinutes: remMins,
        remainingQuestions: remQs,
      );
      await _saveCache(res.raw);
      ref.read(studyRevisionProvider.notifier).state++;
      if (!mounted) return;
      _applyData(_DetailData(plan: res.plan, studentMayPlan: _data!.studentMayPlan));
      toast(context, 'İlerleme kaydedildi.');
    } on ApiError catch (e) {
      if (!mounted) return;
      if (e.code == conflictCode) {
        await _reloadOnConflict();
      } else {
        setState(() => _formError = e.message);
      }
    } catch (_) {
      if (mounted) setState(() => _formError = 'Bir sorun oluştu. Tekrar dene.');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _skip(Plan plan, PlanTask task) async {
    if (_busy || _data!.fromCache) return;
    final yes = await showDialog<bool>(
      context: context,
      builder: (c) => AlertDialog(
        title: const Text('Bu görev atlansın mı?'),
        content: const Text('Atlanan görev tamamlanmış sayılmaz.'),
        actions: [
          TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Vazgeç')),
          TextButton(onPressed: () => Navigator.pop(c, true), child: const Text('Atla')),
        ],
      ),
    );
    if (yes != true || !mounted) return;

    setState(() { _busy = true; _formError = null; });
    try {
      final res = await PlanApi(ref.read(apiProvider)).skipTask(plan.id, task.id, expectedVersion: plan.version);
      await _saveCache(res.raw);
      ref.read(studyRevisionProvider.notifier).state++;
      if (!mounted) return;
      _applyData(_DetailData(plan: res.plan, studentMayPlan: _data!.studentMayPlan));
      toast(context, 'Görev atlandı.');
    } on ApiError catch (e) {
      if (!mounted) return;
      if (e.code == teacherPlansCode) {
        setState(() => _formError = teacherPlansMessage);
      } else if (e.code == conflictCode) {
        await _reloadOnConflict();
      } else {
        setState(() => _formError = e.message);
      }
    } catch (_) {
      if (mounted) setState(() => _formError = 'Bir sorun oluştu. Tekrar dene.');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _undo(Plan plan, PlanTask task) async {
    if (_busy || _data!.fromCache) return;
    setState(() { _busy = true; _formError = null; });
    try {
      final res = await PlanApi(ref.read(apiProvider)).undoCompletion(
        plan.id,
        task.id,
        expectedVersion: plan.version,
        restore: peekUndoSnapshot(task.id),
      );
      clearUndoSnapshot(task.id);
      await _saveCache(res.raw);
      ref.read(studyRevisionProvider.notifier).state++;
      if (!mounted) return;
      _applyData(_DetailData(plan: res.plan, studentMayPlan: _data!.studentMayPlan));
      toast(context, 'Tamamlama geri alındı.');
    } on ApiError catch (e) {
      if (!mounted) return;
      if (e.code == conflictCode) {
        await _reloadOnConflict();
      } else {
        setState(() => _formError = e.message);
      }
    } catch (_) {
      if (mounted) setState(() => _formError = 'Bir sorun oluştu. Tekrar dene.');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Görev detayı')),
      body: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 720),
          child: _buildBody(context),
        ),
      ),
    );
  }

  Widget _buildBody(BuildContext context) {
    if (_loading) return const Center(child: CircularProgressIndicator(semanticsLabel: 'Yükleniyor'));
    if (_loadError != null && _data == null) {
      return StateMessage(
        icon: _loadError!.status == null ? Icons.wifi_off_rounded : Icons.error_outline_rounded,
        title: 'Yüklenemedi',
        text: _loadError!.message,
        action: 'Tekrar dene',
        onAction: _load,
      );
    }
    final data = _data!;
    final task = data.plan.taskById(widget.taskId);
    if (task == null) {
      return const StateMessage(
        icon: Icons.event_busy_rounded,
        title: 'Görev bulunamadı',
        text: 'Bu görev plandan kaldırılmış olabilir.',
      );
    }
    final nowTr = istanbulNow();
    final todayTr = today();
    final text = Theme.of(context).textTheme;
    final c = context.colors;
    final offline = data.fromCache;

    return RefreshIndicator(
      onRefresh: _load,
      child: ListView(
        padding: const EdgeInsets.all(16),
        children: [
          if (data.savedAt != null) ...[OfflineNote(data.savedAt!), const SizedBox(height: 12)],
          Panel(
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Wrap(spacing: 8, runSpacing: 8, crossAxisAlignment: WrapCrossAlignment.center, children: [
                if (task.lessonName != null && task.lessonName!.trim().isNotEmpty)
                  Text(task.lessonName!, style: TextStyle(color: c.brandText, fontWeight: FontWeight.w600)),
                if (task.kindLabel != null)
                  Container(
                    padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
                    decoration: BoxDecoration(color: c.muted, borderRadius: BorderRadius.circular(radiusControl)),
                    child: Text(task.kindLabel!, style: TextStyle(fontSize: 13, color: c.text2, fontWeight: FontWeight.w600)),
                  ),
                TaskStatusBadge(task: task, nowTr: nowTr, activePlan: data.plan.isActive),
              ]),
              const SizedBox(height: 8),
              Semantics(header: true, child: Text(task.title, style: text.titleLarge)),
              const SizedBox(height: 12),
              _InfoLine(icon: Icons.calendar_today_outlined, text: dayLabel(task.day, todayTr)),
              const SizedBox(height: 6),
              _InfoLine(
                icon: Icons.access_time_rounded,
                text: task.plannedStartMinute != null
                    ? '${clock(task.plannedStartMinute!)}, ${task.plannedMinutes} dk'
                    : 'Saati yok, ${task.plannedMinutes} dk',
              ),
              if (task.plannedQuestions != null) ...[
                const SizedBox(height: 6),
                _InfoLine(icon: Icons.help_outline_rounded, text: '${task.plannedQuestions} soru'),
              ],
              if (task.resourceText != null) ...[
                const SizedBox(height: 6),
                _InfoLine(icon: Icons.menu_book_outlined, text: task.resourceText!),
              ],
              if (task.planReason != null && task.planReason!.trim().isNotEmpty) ...[
                const SizedBox(height: 10),
                Text(task.planReason!, style: TextStyle(color: c.text2)),
              ],
              if (task.isPartial) ...[
                const SizedBox(height: 12),
                Container(
                  width: double.infinity,
                  padding: const EdgeInsets.all(12),
                  decoration: BoxDecoration(color: c.muted, borderRadius: BorderRadius.circular(radiusControl)),
                  child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                    if (task.actualMinutes != null) Text('Yapılan süre: ${task.actualMinutes} dk'),
                    if (task.remainingMinutes != null) Text('Kalan süre: ${task.remainingMinutes} dk'),
                    if (task.actualQuestions != null) Text('Çözülen soru: ${task.actualQuestions}'),
                    if (task.remainingQuestions != null) Text('Kalan soru: ${task.remainingQuestions}'),
                  ]),
                ),
              ],
            ]),
          ),
          const SizedBox(height: 16),
          if (task.isCompleted)
            _completedSection(context, data.plan, task, offline)
          else if (task.isSkipped)
            Panel(child: Text('Bu görev atlandı.', style: TextStyle(color: c.text2)))
          else
            _activeActions(context, data.plan, task, offline, data.studentMayPlan),
        ],
      ),
    );
  }

  Widget _completedSection(BuildContext context, Plan plan, PlanTask task, bool offline) {
    final text = Theme.of(context).textTheme;
    final c = context.colors;
    return Panel(
      child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('Tamamlanan çalışma', style: text.titleMedium),
        const SizedBox(height: 8),
        Text('Süre: ${task.actualMinutes ?? 0} dk'),
        if (task.actualQuestions != null) ...[
          const SizedBox(height: 4),
          Text('Soru: ${task.actualQuestions}'),
        ],
        if (task.completedToday) ...[
          const SizedBox(height: 16),
          if (offline) ...[
            Text(offlineWriteMessage, style: TextStyle(color: c.text2)),
            const SizedBox(height: 10),
          ],
          if (_formError != null) ...[ErrorNote(_formError!), const SizedBox(height: 12)],
          OutlinedButton(
            onPressed: (_busy || offline) ? null : () => _undo(plan, task),
            child: _busy
                ? const SizedBox.square(dimension: 20, child: CircularProgressIndicator(strokeWidth: 2, semanticsLabel: 'Bekle'))
                : const Text('Geri al'),
          ),
        ],
      ]),
    );
  }

  Widget _activeActions(BuildContext context, Plan plan, PlanTask task, bool offline, bool studentMayPlan) {
    final c = context.colors;
    final recorded = task.actualMinutes ?? 0;
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      if (offline) ...[
        Panel(child: Text(offlineWriteMessage, style: TextStyle(color: c.text2, fontWeight: FontWeight.w600))),
        const SizedBox(height: 12),
      ],
      Panel(
        child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          Wrap(spacing: 8, runSpacing: 8, children: [
            ChoiceChip(
              label: const Text('Tamamladım'),
              selected: _mode == _ActionMode.complete,
              onSelected: _busy ? null : (_) => setState(() { _mode = _ActionMode.complete; _formError = null; }),
            ),
            ChoiceChip(
              label: const Text('Bir kısmını yaptım'),
              selected: _mode == _ActionMode.partial,
              onSelected: _busy ? null : (_) => setState(() { _mode = _ActionMode.partial; _formError = null; }),
            ),
          ]),
          const SizedBox(height: 16),
          if (_mode == _ActionMode.complete) ...[
            TextField(
              controller: _completeMin,
              enabled: !_busy && !offline,
              keyboardType: TextInputType.number,
              inputFormatters: [FilteringTextInputFormatter.digitsOnly],
              decoration: const InputDecoration(labelText: 'Çalıştığın süre (dakika)'),
            ),
            const SizedBox(height: 12),
            TextField(
              controller: _completeQ,
              enabled: !_busy && !offline,
              keyboardType: TextInputType.number,
              inputFormatters: [FilteringTextInputFormatter.digitsOnly],
              decoration: const InputDecoration(labelText: 'Çözdüğün soru sayısı (isteğe bağlı)'),
            ),
            if (_formError != null) ...[const SizedBox(height: 12), ErrorNote(_formError!)],
            const SizedBox(height: 16),
            BusyButton(label: 'Tamamladım', busy: _busy, onPressed: offline ? null : () => _complete(plan, task)),
          ] else ...[
            TextField(
              controller: _partMin,
              enabled: !_busy && !offline,
              keyboardType: TextInputType.number,
              inputFormatters: [FilteringTextInputFormatter.digitsOnly],
              decoration: InputDecoration(
                labelText: 'Toplam yapılan süre (dakika)',
                helperText: recorded > 0 ? 'Daha önce $recorded dk kaydedildi.' : null,
              ),
            ),
            const SizedBox(height: 12),
            TextField(
              controller: _partRemMin,
              enabled: !_busy && !offline,
              keyboardType: TextInputType.number,
              inputFormatters: [FilteringTextInputFormatter.digitsOnly],
              decoration: const InputDecoration(labelText: 'Kalan süre (dakika)'),
            ),
            const SizedBox(height: 12),
            TextField(
              controller: _partQ,
              enabled: !_busy && !offline,
              keyboardType: TextInputType.number,
              inputFormatters: [FilteringTextInputFormatter.digitsOnly],
              decoration: const InputDecoration(labelText: 'Toplam çözülen soru (isteğe bağlı)'),
            ),
            const SizedBox(height: 12),
            TextField(
              controller: _partRemQ,
              enabled: !_busy && !offline,
              keyboardType: TextInputType.number,
              inputFormatters: [FilteringTextInputFormatter.digitsOnly],
              decoration: const InputDecoration(labelText: 'Kalan soru (isteğe bağlı)'),
            ),
            if (_formError != null) ...[const SizedBox(height: 12), ErrorNote(_formError!)],
            const SizedBox(height: 16),
            BusyButton(label: 'Bir kısmını yaptım', busy: _busy, onPressed: offline ? null : () => _savePartial(plan, task)),
          ],
        ]),
      ),
      if (studentMayPlan) ...[
        const SizedBox(height: 12),
        OutlinedButton.icon(
          onPressed: (_busy || offline) ? null : () => _skip(plan, task),
          icon: const Icon(Icons.skip_next_rounded),
          label: const Text('Atla'),
        ),
      ],
    ]);
  }
}

class _InfoLine extends StatelessWidget {
  const _InfoLine({required this.icon, required this.text});
  final IconData icon;
  final String text;
  @override
  Widget build(BuildContext context) => Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Padding(padding: const EdgeInsets.only(top: 2), child: Icon(icon, size: 18, color: context.colors.text2)),
        const SizedBox(width: 8),
        Expanded(child: Text(text, style: TextStyle(color: context.colors.text2))),
      ]);
}
