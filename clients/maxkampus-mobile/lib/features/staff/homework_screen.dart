import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/json.dart';
import '../../core/view.dart';
import '../../ui/widgets.dart';
import '../guardian/guardian_api.dart' show completionText;
import 'homework_api.dart';

typedef _Page = ({Homework homework, List<HomeworkStudent> students});

/// One homework: the class list with marks, saved together; a student's note, score and feedback open on their own page.
class HomeworkScreen extends ConsumerStatefulWidget {
  const HomeworkScreen({super.key, required this.id});
  final String id;
  @override
  ConsumerState<HomeworkScreen> createState() => _HomeworkScreenState();
}

class _HomeworkScreenState extends ConsumerState<HomeworkScreen> {
  final _loader = GlobalKey<LoaderState<_Page>>();

  /// Marked here and not saved yet.
  final _marks = <String, String>{};

  /// The class as the last save returned it; newer than what the page loaded.
  List<HomeworkStudent>? _fresh;
  bool _saving = false, _savedOnce = false;
  String? _error;

  /// The institution the page was opened in, also under a page of another one.
  late final String _workspace = ref.read(viewProvider).workspace!.id;

  Future<_Page> _load() async {
    final api = ref.read(homeworkApiProvider), before = _fresh;
    final all = api.all(_workspace), students = api.students(_workspace, widget.id);
    await Future.wait([all, students]);
    final homework = (await all).where((h) => h.id == widget.id).firstOrNull;
    if (homework == null) throw const ApiError('Ödev bulunamadı. Silinmiş olabilir.', status: 404);
    if (identical(before, _fresh)) _fresh = null;
    return (homework: homework, students: await students);
  }

  String? _shown(HomeworkStudent s) => _marks[s.id] ?? s.mark;

  Future<void> _save(List<HomeworkStudent> students) async {
    setState(() { _saving = true; _error = null; });
    try {
      final fresh = await ref.read(homeworkApiProvider).mark(_workspace, widget.id,
          [for (final s in students) if (_marks[s.id] case final mark?) (student: s.id, mark: mark, note: s.note)]);
      if (mounted) setState(() { _fresh = fresh; _marks.clear(); _saving = false; _savedOnce = true; });
    } catch (e) {
      if (mounted) setState(() { _saving = false; _error = 'Kaydedilmedi. ${e is ApiError ? e.message : 'Tekrar deneyin.'}'; });
    }
  }

  Future<void> _evaluate(HomeworkStudent s) async {
    final saved = await Navigator.of(context).push<bool>(MaterialPageRoute(fullscreenDialog: true,
        builder: (_) => EvaluationScreen(homeworkId: widget.id, student: s, mark: _shown(s))));
    if (!mounted) return;
    // Its mark was saved there, with the rest.
    if (saved == true) setState(() => _marks.remove(s.id));
    _loader.currentState?.reload();
  }

  @override
  Widget build(BuildContext context) => UnsavedGuard(unsaved: _marks.isNotEmpty, busy: _saving,
      title: 'İşaretler kaydedilmedi', text: 'Çıkarsanız yaptığınız işaretler silinir.', onDiscard: () => setState(_marks.clear),
      child: SubPage(title: 'Ödev', child: Loader<_Page>(key: _loader, load: _load, builder: _page)));

  Widget _page(BuildContext context, _Page page) {
    final h = page.homework, students = _fresh ?? page.students;
    final editable = ref.watch(viewProvider).workspace?.readOnly != true;
    final unmarked = students.where((s) => _shown(s) == null).toList();
    final summary = homeworkSummary(students.map(_shown).nonNulls);
    return Column(children: [
      Expanded(child: ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), children: [
        Semantics(header: true, child: Text(h.title, style: Theme.of(context).textTheme.titleLarge)),
        const SizedBox(height: 4),
        Text([?h.courseName, 'Son gün: ${dayLabel(h.dueDay)}'].join(' · '), style: TextStyle(color: context.colors.text2)),
        if (h.instructions != null) Padding(padding: const EdgeInsets.only(top: 8), child: Text(h.instructions!)),
        const SizedBox(height: 12),
        Text(summary.isEmpty ? '${students.length} öğrenci' : unmarked.isEmpty ? summary : '$summary · İşaretlenmedi ${unmarked.length}', style: TextStyle(color: context.colors.text2)),
        if (editable && unmarked.isNotEmpty) Padding(padding: const EdgeInsets.only(top: 8), child: OutlinedButton.icon(
            onPressed: _saving ? null : () => setState(() { _error = null; for (final s in unmarked) { _marks[s.id] = 'Done'; } }),
            icon: const Icon(Icons.done_all_rounded), label: const Text('Kalanların hepsi yaptı'))),
        const SizedBox(height: 12),
        for (final s in students) Padding(padding: const EdgeInsets.only(bottom: 10), child: Semantics(
            container: true, explicitChildNodes: true, child: Panel(padding: const EdgeInsets.fromLTRB(16, 12, 16, 8), child: Column(
                crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Text(s.name, style: const TextStyle(fontWeight: FontWeight.w700)),
                  if (!editable) Text(_shown(s) == null ? 'İşaretlenmedi' : completionText(_shown(s)!), style: TextStyle(color: context.colors.text2))
                  else MarkChips(selected: _shown(s), onSelected: _saving ? null : (m) => setState(() { _error = null; m == s.mark ? _marks.remove(s.id) : _marks[s.id] = m; })),
                  if (s.summary.isNotEmpty) Text(s.summary, style: TextStyle(color: context.colors.text2)),
                  if (editable) TextButton(onPressed: _saving ? null : () => _evaluate(s), child: Text('Not ve puan', semanticsLabel: '${s.name}: not ve puan')),
                ])))),
      ])),
      if (_error != null) Padding(padding: const EdgeInsets.fromLTRB(16, 8, 16, 0), child: ErrorNote(_error!)),
      if (_error == null && _savedOnce && _marks.isEmpty) Padding(padding: const EdgeInsets.fromLTRB(16, 8, 16, 12),
          child: Semantics(liveRegion: true, child: Text('İşaretler kaydedildi.', style: TextStyle(fontWeight: FontWeight.w600, color: context.colors.brandText)))),
      if (editable && _marks.isNotEmpty) Padding(padding: const EdgeInsets.fromLTRB(16, 8, 16, 12),
          child: SizedBox(width: double.infinity, child: BusyButton(label: 'İşaretleri kaydet', busy: _saving, onPressed: () => _save(students)))),
    ]);
  }
}

class MarkChips extends StatelessWidget {
  const MarkChips({super.key, required this.selected, required this.onSelected});
  final String? selected;
  final ValueChanged<String>? onSelected;
  @override
  Widget build(BuildContext context) => Wrap(spacing: 8, children: [
        for (final m in homeworkMarks) ChoiceChip(label: Text(completionText(m)), selected: selected == m, onSelected: onSelected == null ? null : (_) => onSelected!(m)),
      ]);
}

/// A student's mark, note, score and feedback. Pops with true when everything was saved.
class EvaluationScreen extends ConsumerStatefulWidget {
  const EvaluationScreen({super.key, required this.homeworkId, required this.student, required this.mark});
  final String homeworkId;
  final HomeworkStudent student;

  /// As shown in the class list, saved or not.
  final String? mark;
  @override
  ConsumerState<EvaluationScreen> createState() => _EvaluationScreenState();
}

class _EvaluationScreenState extends ConsumerState<EvaluationScreen> {
  late String? _mark = widget.mark;
  late final _note = TextEditingController(text: widget.student.note), _feedback = TextEditingController(text: widget.student.feedback);
  late final _score = TextEditingController(text: _scoreText(widget.student.score));

  /// What the server has; the mark and the review are saved one after the other, and a retry sends only what is left.
  late (String?, String) _savedMark = (widget.student.mark, widget.student.note ?? '');
  late (double?, String) _savedReview = (widget.student.score, widget.student.feedback ?? '');
  late final String _workspace = ref.read(viewProvider).workspace!.id;
  bool _busy = false, _close = false;
  String? _error;

  static String _scoreText(double? v) => v == null ? '' : decimal(v);

  @override
  void initState() {
    super.initState();
    _workspace;
  }

  @override
  void dispose() {
    for (final c in [_note, _feedback, _score]) { c.dispose(); }
    super.dispose();
  }

  bool get _changed => (_mark, _note.text.trim()) != _savedMark || _score.text.trim() != _scoreText(_savedReview.$1) || _feedback.text.trim() != _savedReview.$2;

  Future<void> _save() async {
    final note = _note.text.trim(), feedback = _feedback.text.trim(), typed = _score.text.trim();
    final score = typed.isEmpty ? null : parseScore(typed);
    if (typed.isNotEmpty && score == null) return setState(() => _error = 'Puan 0 ile 100 arasında olmalı; en fazla iki ondalık yazabilirsiniz (72,5).');
    if (_mark == null && note.isNotEmpty) return setState(() => _error = 'Not yazmak için önce ödevin durumunu seçin.');
    final reviewChanged = (score, feedback) != _savedReview;
    if (reviewChanged && score == null && feedback.isEmpty) return setState(() => _error = 'Puanı ve geri bildirimi birlikte silemezsiniz; en az biri dolu kalmalı.');
    FocusScope.of(context).unfocus();
    setState(() { _busy = true; _error = null; });
    final api = ref.read(homeworkApiProvider), workspace = _workspace;
    try {
      if (_mark case final mark? when (_mark, note) != _savedMark) {
        await api.mark(workspace, widget.homeworkId, [(student: widget.student.id, mark: mark, note: note.isEmpty ? null : note)]);
        _savedMark = (mark, note);
      }
      if (reviewChanged) {
        await api.grade(workspace, widget.homeworkId, widget.student.id, score: score, feedback: feedback.isEmpty ? null : feedback);
        _savedReview = (score, feedback);
      }
      if (!mounted) return;
      setState(() { _busy = false; _close = true; });
      WidgetsBinding.instance.addPostFrameCallback((_) { if (mounted) Navigator.of(context).pop(true); });
    } catch (e) {
      if (mounted) setState(() { _busy = false; _error = 'Kaydedilmedi. ${e is ApiError ? e.message : 'Tekrar deneyin.'}'; });
    }
  }

  @override
  Widget build(BuildContext context) => ListenableBuilder(listenable: Listenable.merge([_note, _feedback, _score]), builder: (context, _) => UnsavedGuard(
      unsaved: !_close && _changed, busy: _busy, title: 'Değerlendirme kaydedilmedi', text: 'Çıkarsanız yazdıklarınız silinir.', onDiscard: () => setState(() => _close = true),
      child: SubPage(title: 'Not ve puan', child: ListView(padding: const EdgeInsets.all(16), children: [
        Semantics(header: true, child: Text(widget.student.name, style: Theme.of(context).textTheme.titleLarge)),
        const SizedBox(height: 12),
        MarkChips(selected: _mark, onSelected: _busy ? null : (m) => setState(() { _mark = m; _error = null; })),
        const SizedBox(height: 16),
        TextField(controller: _note, enabled: !_busy, minLines: 1, maxLines: 4, maxLength: maxNote, textCapitalization: TextCapitalization.sentences, decoration: const InputDecoration(labelText: 'Not')),
        const SizedBox(height: 8),
        TextField(controller: _score, enabled: !_busy, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'Puan (0–100)')),
        const SizedBox(height: 16),
        TextField(controller: _feedback, enabled: !_busy, minLines: 3, maxLines: 8, maxLength: maxFeedback, textCapitalization: TextCapitalization.sentences,
            decoration: const InputDecoration(labelText: 'Geri bildirim', alignLabelWithHint: true)),
        const SizedBox(height: 8),
        Text('Veli; notu, puanı ve geri bildirimi kendi sayfalarında görür.', style: TextStyle(color: context.colors.text2)),
        const SizedBox(height: 16),
        if (_error != null) ...[ErrorNote(_error!), const SizedBox(height: 12)],
        BusyButton(label: 'Kaydet', busy: _busy, onPressed: _save),
      ]))));
}
