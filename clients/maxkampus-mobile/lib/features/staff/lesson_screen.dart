import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/view.dart';
import '../../ui/widgets.dart';
import '../guardian/guardian_api.dart' show attendanceLabels, attendanceSummary, lessonTime;
import 'lesson_api.dart';
import 'today_screen.dart' show stepText;

/// One lesson: the class list with attendance, and completing the lesson. Marks stay on the screen until they are
/// saved; they are never sent on their own (docs/MAXKAMPUS_MOBIL_PERSONEL_PLANI.md, M-K3).
class LessonScreen extends ConsumerStatefulWidget {
  const LessonScreen({super.key, required this.id, required this.day});
  final String id;
  final DateTime day;
  @override
  ConsumerState<LessonScreen> createState() => _LessonScreenState();
}

class _LessonScreenState extends ConsumerState<LessonScreen> {
  /// Marked here and not saved yet.
  final _marks = <String, String>{};

  /// Saved from here after the lesson was last read.
  final _saved = <String, String>{};
  int _saves = 0;
  bool _saving = false, _completing = false;
  String? _error;
  Timer? _clock;

  @override
  void dispose() {
    _clock?.cancel();
    super.dispose();
  }

  Future<Lesson> _load() async {
    final saves = _saves;
    final lessons = await ref.read(lessonApiProvider).ofDay(ref.read(viewProvider).workspace!.id, widget.day);
    final lesson = lessons.where((l) => l.id == widget.id).firstOrNull;
    if (lesson == null) throw const ApiError('Ders bulunamadı. Saati değişmiş ya da size ait olmayabilir.', status: 404);
    if (saves == _saves) _saved.clear();
    _watch(lesson);
    return lesson;
  }

  /// The buttons follow the lesson's start and end while the screen is open.
  void _watch(Lesson lesson) {
    _clock?.cancel();
    final now = DateTime.now().toUtc();
    final next = [lesson.startsAt, lesson.endsAt].where((t) => t.isAfter(now)).firstOrNull;
    if (next == null || !mounted) return;
    _clock = Timer(next.difference(now) + const Duration(seconds: 1), () {
      if (!mounted) return;
      setState(() {});
      _watch(lesson);
    });
  }

  String? _savedMark(LessonStudent s) => _saved[s.id] ?? s.attendance;
  String? _shownMark(LessonStudent s) => _marks[s.id] ?? _savedMark(s);

  void _mark(LessonStudent s, String value) => setState(() {
        _error = null;
        value == _savedMark(s) ? _marks.remove(s.id) : _marks[s.id] = value;
      });

  Future<void> _save(Lesson lesson) async {
    final listed = {for (final s in lesson.students) s.id};
    final sent = {for (final m in _marks.entries) if (listed.contains(m.key)) m.key: m.value};
    setState(() { _saving = true; _error = null; });
    try {
      await ref.read(lessonApiProvider).saveAttendance(ref.read(viewProvider).workspace!.id, lesson.id, sent);
      if (!mounted) return;
      setState(() { _saves++; _saved.addAll(sent); _marks.clear(); _saving = false; });
    } catch (e) {
      if (mounted) setState(() { _saving = false; _error = 'Kaydedilmedi. ${e is ApiError ? e.message : 'Tekrar deneyin.'}'; });
    }
  }

  Future<void> _complete(Lesson lesson) async {
    final yes = await _ask('Ders tamamlansın mı?', 'Tamamlanan dersin yoklaması değiştirilemez. Ders başı ücret ya da paket hakkı da bu anda işlenir.', 'Dersi tamamla');
    if (!yes || !mounted) return;
    setState(() { _completing = true; _error = null; });
    try {
      await ref.read(lessonApiProvider).complete(ref.read(viewProvider).workspace!.id, lesson.id);
      if (!mounted) return;
      toast(context, 'Ders tamamlandı.');
      Navigator.of(context).pop();
    } catch (e) {
      if (mounted) setState(() { _completing = false; _error = 'Ders tamamlanmadı. ${e is ApiError ? e.message : 'Tekrar deneyin.'}'; });
    }
  }

  Future<bool> _ask(String title, String text, String action) async => await showDialog<bool>(context: context, builder: (c) => AlertDialog(
        title: Text(title), content: Text(text), actions: [
          TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Vazgeç')),
          TextButton(onPressed: () => Navigator.pop(c, true), child: Text(action)),
        ])) ?? false;

  @override
  Widget build(BuildContext context) => PopScope(
      canPop: _marks.isEmpty && !_saving && !_completing,
      onPopInvokedWithResult: (popped, _) async {
        if (popped || _saving || _completing) return;
        final leave = await _ask('Yoklama kaydedilmedi', 'Çıkarsanız yaptığınız işaretler silinir.', 'Kaydetmeden çık');
        if (!leave || !mounted) return;
        setState(_marks.clear);
        WidgetsBinding.instance.addPostFrameCallback((_) { if (mounted) Navigator.of(this.context).pop(); });
      },
      child: SubPage(title: 'Ders', child: Loader<Lesson>(load: _load, builder: _page)));

  Widget _page(BuildContext context, Lesson lesson) {
    final now = DateTime.now().toUtc();
    final started = !now.isBefore(lesson.startsAt), ended = !now.isBefore(lesson.endsAt);
    final editable = lesson.open && started && ref.watch(viewProvider).workspace?.readOnly != true;
    final busy = _saving || _completing;
    final unmarked = lesson.students.where((s) => _shownMark(s) == null).toList();
    final summary = attendanceSummary(lesson.students.map(_shownMark).nonNulls);
    final canComplete = editable && ended && lesson.students.isNotEmpty && unmarked.isEmpty && _marks.isEmpty;
    final note = !lesson.open ? stepText(lesson.step(now))
        : !started ? 'Ders henüz başlamadı; yoklama ders başlayınca alınır.'
        : !ended ? 'Ders bittikten sonra buradan tamamlayabilirsiniz.' : null;
    return Column(children: [
      Expanded(child: ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), children: [
        Semantics(header: true, child: Text(lesson.courseName, style: Theme.of(context).textTheme.titleLarge)),
        const SizedBox(height: 4),
        Text([lessonTime(lesson.startsAt, lesson.endsAt), ?lesson.groupName, ?lesson.roomName].join(' · '), style: TextStyle(color: context.colors.text2)),
        if (note != null) Padding(padding: const EdgeInsets.only(top: 8), child: Text(note, style: const TextStyle(fontWeight: FontWeight.w600))),
        const SizedBox(height: 12),
        if (lesson.students.isEmpty) const Text('Bu derste öğrenci yok. Öğrencileri maxkampus.com’daki panelden ekleyebilirsiniz.')
        else Text(summary.isEmpty ? '${lesson.students.length} öğrenci' : unmarked.isEmpty ? summary : '$summary · İşaretlenmedi ${unmarked.length}',
            style: TextStyle(color: context.colors.text2)),
        if (editable && unmarked.isNotEmpty) Padding(padding: const EdgeInsets.only(top: 8), child: OutlinedButton.icon(
            onPressed: busy ? null : () => setState(() { _error = null; for (final s in unmarked) { _marks[s.id] = 'Present'; } }),
            icon: const Icon(Icons.done_all_rounded), label: const Text('Kalanların hepsi geldi'))),
        const SizedBox(height: 12),
        for (final s in lesson.students) Padding(padding: const EdgeInsets.only(bottom: 10), child: Semantics(
            container: true, explicitChildNodes: true, child: Panel(padding: const EdgeInsets.fromLTRB(16, 12, 16, 8), child: Column(
                crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Text(s.name, style: const TextStyle(fontWeight: FontWeight.w700)),
                  if (!editable) Text(attendanceLabels[_shownMark(s)] ?? 'İşaretlenmedi', style: TextStyle(color: context.colors.text2))
                  else Wrap(spacing: 8, children: [
                    for (final kind in attendanceLabels.entries) ChoiceChip(label: Text(kind.value), selected: _shownMark(s) == kind.key,
                        onSelected: busy ? null : (_) => _mark(s, kind.key)),
                  ]),
                ])))),
      ])),
      if (_error != null) Padding(padding: const EdgeInsets.fromLTRB(16, 8, 16, 0), child: ErrorNote(_error!)),
      // Not a snack bar: it would cover the button below.
      if (_error == null && editable && _saves > 0 && _marks.isEmpty) Padding(padding: const EdgeInsets.fromLTRB(16, 8, 16, 0),
          child: Semantics(liveRegion: true, child: Text('Yoklama kaydedildi.', style: TextStyle(fontWeight: FontWeight.w600, color: context.colors.brandText)))),
      if (editable && _marks.isNotEmpty) _bar(BusyButton(label: 'Yoklamayı kaydet', busy: _saving, onPressed: () => _save(lesson)))
      else if (canComplete) _bar(BusyButton(label: 'Dersi tamamla', busy: _completing, onPressed: () => _complete(lesson))),
    ]);
  }

  Widget _bar(Widget button) => Padding(padding: const EdgeInsets.fromLTRB(16, 8, 16, 12), child: SizedBox(width: double.infinity, child: button));
}
