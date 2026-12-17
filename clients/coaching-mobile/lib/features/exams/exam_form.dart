import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/json.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';
import 'exam_api.dart';

/// Enter a new result ([id] null) or change one the student entered.
class ExamFormScreen extends ConsumerStatefulWidget {
  const ExamFormScreen({super.key, this.id});
  final String? id;
  @override
  ConsumerState<ExamFormScreen> createState() => _ExamFormScreenState();
}

class _ExamFormScreenState extends ConsumerState<ExamFormScreen> {
  final _title = TextEditingController(), _score = TextEditingController();
  final _correct = <String, TextEditingController>{}, _wrong = <String, TextEditingController>{};
  List<ExamProfile> _profiles = const [];
  ExamProfile? _profile;
  Json? _saved;
  DateTime _date = today();
  bool _loading = true, _busy = false, _dirty = false, _ownTitle = false;
  ApiError? _loadError;
  String? _error, _key, _keyFor;

  late final ExamApi _api = ExamApi(ref.read(apiProvider));
  bool get _isNew => widget.id == null;

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void dispose() {
    for (final c in [_title, _score, ..._correct.values, ..._wrong.values]) { c.dispose(); }
    super.dispose();
  }

  Future<void> _load() async {
    setState(() { _loading = true; _loadError = null; });
    try {
      final profiles = await _api.profiles();
      final saved = _isNew ? null : await _api.own(widget.id!);
      if (!mounted) return;
      setState(() { _profiles = profiles; _loading = false; _dirty = false; if (saved != null) _fill(saved); });
    } on ApiError catch (e) {
      if (mounted) setState(() { _loading = false; _loadError = e; });
    } catch (_) {
      if (mounted) setState(() { _loading = false; _loadError = const ApiError('Bir sorun oluştu. Tekrar dene.'); });
    }
  }

  void _fill(Json saved) {
    _saved = saved;
    _title.text = '${saved['title'] ?? ''}';
    _date = parseDay('${saved['examDate']}');
    final score = asDouble(saved['score']);
    _score.text = score == null ? '' : decimal(score);
    final practice = asMap(saved['practiceExam']);
    _profile = practice == null ? null : _profiles.where((p) => p.code == practice['examCode']).firstOrNull;
    _useSections();
    for (final s in asMaps(practice?['sections'])) {
      _correct['${s['sectionCode']}']?.text = '${asInt(s['correct']) ?? 0}';
      _wrong['${s['sectionCode']}']?.text = '${asInt(s['wrong']) ?? 0}';
    }
  }

  void _useSections() {
    final old = [..._correct.values, ..._wrong.values];
    _correct.clear();
    _wrong.clear();
    for (final s in _profile?.sections ?? const <ExamSection>[]) {
      _correct[s.code] = TextEditingController();
      _wrong[s.code] = TextEditingController();
    }
    // The fields still hold the old ones until the next frame.
    WidgetsBinding.instance.addPostFrameCallback((_) { for (final c in old) { c.dispose(); } });
  }

  void _choose(ExamProfile? p) {
    if (p == null || p.code == _profile?.code) return;
    setState(() {
      _profile = p;
      _useSections();
      _dirty = true;
      _error = null;
      if (!_ownTitle) _title.text = '${p.name} denemesi';
    });
  }

  void _changed() => setState(() { _dirty = true; _error = null; });

  int _read(Map<String, TextEditingController> from, ExamSection s) => int.tryParse(from[s.code]?.text.trim() ?? '') ?? 0;
  int _c(ExamSection s) => _read(_correct, s);
  int _w(ExamSection s) => _read(_wrong, s);
  int _e(ExamSection s) => s.questions - _c(s) - _w(s);

  Future<void> _pickDate() async {
    final last = today(), first = DateTime.utc(last.year - 5);
    final chosen = await showDatePicker(context: context, initialDate: _date.isAfter(last) ? last : _date, firstDate: _date.isBefore(first) ? _date : first, lastDate: last, helpText: 'Deneme tarihi');
    if (chosen != null && mounted) setState(() { _date = DateTime.utc(chosen.year, chosen.month, chosen.day); _dirty = true; });
  }

  /// The exam as the server expects it, or null with [_error] set.
  Json? _input() {
    final p = _profile;
    String? problem;
    final title = _title.text.trim();
    final max = asDouble(_saved?['maxScore']) ?? p?.maxScore.toDouble() ?? 100;
    double? score;
    if (p == null) {
      problem = 'Önce hangi sınavın denemesi olduğunu seç.';
    } else if (title.isEmpty) {
      problem = 'Denemeye bir ad yaz.';
    } else if (p.sections.any((s) => _e(s) < 0)) {
      problem = 'Doğru ve yanlış sayısı soru sayısını geçiyor. İşaretli bölümleri düzelt.';
    } else if (p.sections.every((s) => _c(s) + _w(s) == 0)) {
      problem = 'En az bir bölümün doğru ya da yanlış sayısını yaz.';
    } else if (_score.text.trim().isNotEmpty) {
      score = parseDecimal(_score.text);
      if (score == null || score < 0 || score > max || (score * 100 - (score * 100).roundToDouble()).abs() > 1e-6) {
        problem = 'Puan 0 ile ${decimal(max)} arasında olmalı, en çok iki ondalık basamak.';
      }
    }
    if (problem != null) { setState(() => _error = problem); return null; }
    int sum(int Function(ExamSection) of) => p!.sections.fold(0, (t, s) => t + of(s));
    return {'title': title, 'examType': _saved?['examType'] ?? p!.examType, 'examDate': dateOnly(_date), 'score': score, 'maxScore': max == max.roundToDouble() ? max.toInt() : max,
      'correctAnswers': sum(_c), 'wrongAnswers': sum(_w), 'emptyAnswers': sum(_e), 'lessons': _saved?['lessons'] ?? const <dynamic>[],
      'practiceExam': {'examCode': p!.code, 'sections': [for (final s in p.sections) {'sectionCode': s.code, 'correct': _c(s), 'wrong': _w(s), 'empty': _e(s)}]}};
  }

  Future<void> _run(Future<void> Function() call, String done) async {
    if (_busy) return;
    FocusScope.of(context).unfocus();
    setState(() { _busy = true; _error = null; });
    try {
      await call();
      if (!mounted) return;
      toast(context, done);
      setState(() => _dirty = false);
      Navigator.of(context).pop(true);
    } on ApiError catch (e) {
      if (!mounted) return;
      if (e.status == 409 && !_isNew) {
        await _load();
        if (mounted) setState(() => _error = examConflictMessage);
      } else {
        setState(() => _error = e.message);
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _save() async {
    final input = _input();
    if (input == null) return;
    if (!_isNew) return _run(() => _api.replace(widget.id!, input, asInt(_saved!['version']) ?? 0), 'Sonuç kaydedildi.');
    // The same content keeps its key: a repeated send after a lost answer does not make a second exam.
    final content = jsonEncode(input);
    if (_keyFor != content) { _key = newKey(); _keyFor = content; }
    await _run(() => _api.create(input, _key!), 'Sonuç kaydedildi.');
  }

  Future<bool> _ask(String title, String text, String yes) async => await showDialog<bool>(context: context, builder: (c) => AlertDialog(title: Text(title), content: Text(text), actions: [
        TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Vazgeç')),
        TextButton(onPressed: () => Navigator.pop(c, true), child: Text(yes)),
      ])) ?? false;

  Future<void> _remove() async {
    if (await _ask('Sonuç silinsin mi?', 'Silinen deneme sonucu geri getirilemez.', 'Sil') && mounted) {
      await _run(() => _api.remove(widget.id!, asInt(_saved!['version']) ?? 0), 'Sonuç silindi.');
    }
  }

  @override
  Widget build(BuildContext context) => PopScope(canPop: !_dirty, onPopInvokedWithResult: (popped, _) async {
        if (popped) return;
        if (await _ask('Kaydetmeden çıkılsın mı?', 'Girdiğin bilgiler kaybolur.', 'Çık') && context.mounted) {
          setState(() => _dirty = false);
          WidgetsBinding.instance.addPostFrameCallback((_) { if (context.mounted) Navigator.of(context).pop(); });
        }
      }, child: SubPage(title: _isNew ? 'Sonuç gir' : 'Deneme sonucu', child: _body(context)));

  Widget _body(BuildContext context) {
    if (_loading) return const Center(child: CircularProgressIndicator(semanticsLabel: 'Yükleniyor'));
    if (_loadError case final e?) {
      return StateMessage(icon: e.status == null ? Icons.wifi_off_rounded : Icons.error_outline_rounded, title: 'Yüklenemedi', text: e.message, action: 'Tekrar dene', onAction: _load);
    }
    if (!_isNew && _profile == null) {
      return StateMessage(icon: Icons.insights_outlined, title: '${_saved?['title'] ?? 'Deneme'}',
          text: '${_saved?['correctAnswers'] ?? 0} doğru, ${_saved?['wrongAnswers'] ?? 0} yanlış, ${_saved?['emptyAnswers'] ?? 0} boş. '
              'Bu sonuç web sitesinde derslere göre girilmiş. Web sitesinden düzenleyebilirsin.');
    }
    final p = _profile, c = context.colors, text = Theme.of(context).textTheme;
    final total = p == null ? 0.0 : p.sections.fold<int>(0, (t, s) => t + (netOf(_c(s), _w(s), p.divisor) * 100).round()) / 100;
    return ListView(padding: const EdgeInsets.all(16), children: [
      if (_isNew)
        DropdownButtonFormField<ExamProfile>(initialValue: p, isExpanded: true, decoration: const InputDecoration(labelText: 'Sınav'),
            items: [for (final x in _profiles) DropdownMenuItem(value: x, child: Text(x.name, overflow: TextOverflow.ellipsis))], onChanged: _busy ? null : _choose)
      else
        Text(p!.name, style: text.titleLarge),
      const SizedBox(height: 12),
      TextField(controller: _title, enabled: !_busy, maxLength: 200, onChanged: (_) { _ownTitle = true; _changed(); }, decoration: const InputDecoration(labelText: 'Denemenin adı', counterText: '')),
      const SizedBox(height: 12),
      OutlinedButton.icon(onPressed: _busy ? null : _pickDate, icon: const Icon(Icons.calendar_today_outlined), label: Text('Tarih: ${dayMonth(_date)} ${_date.year}')),
      if (p != null) ...[
        for (final s in p.sections) ...[const SizedBox(height: 12), _section(context, p, s)],
        const SizedBox(height: 16),
        Semantics(liveRegion: true, child: Text('Toplam: ${decimal(total)} net', style: text.titleLarge)),
        const SizedBox(height: 12),
        TextField(controller: _score, enabled: !_busy, onChanged: (_) => _changed(), keyboardType: const TextInputType.numberWithOptions(decimal: true),
            inputFormatters: [FilteringTextInputFormatter.allow(RegExp('[0-9.,]'))],
            decoration: InputDecoration(labelText: 'Puan (isteğe bağlı)', helperText: 'En çok ${decimal(asDouble(_saved?['maxScore']) ?? p.maxScore.toDouble())}')),
      ],
      if (_error != null) ...[const SizedBox(height: 12), ErrorNote(_error!)],
      const SizedBox(height: 16),
      BusyButton(label: 'Kaydet', busy: _busy, onPressed: _save),
      if (!_isNew) ...[
        const SizedBox(height: 8),
        TextButton.icon(onPressed: _busy ? null : _remove, style: TextButton.styleFrom(foregroundColor: c.danger), icon: const Icon(Icons.delete_outline_rounded), label: const Text('Sonucu sil')),
      ],
    ]);
  }

  Widget _section(BuildContext context, ExamProfile p, ExamSection s) {
    final c = context.colors, empty = _e(s);
    Widget field(String label, TextEditingController controller) => Expanded(child: Semantics(label: s.name, child: TextField(controller: controller, enabled: !_busy, onChanged: (_) => _changed(),
        keyboardType: TextInputType.number, textInputAction: TextInputAction.next, inputFormatters: [FilteringTextInputFormatter.digitsOnly, LengthLimitingTextInputFormatter(3)], decoration: InputDecoration(labelText: label))));
    return Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Text(s.name, style: Theme.of(context).textTheme.titleMedium),
      Text('${s.questions} soru', style: TextStyle(fontSize: 14, color: c.text2)),
      const SizedBox(height: 10),
      Row(children: [field('Doğru', _correct[s.code]!), const SizedBox(width: 10), field('Yanlış', _wrong[s.code]!)]),
      const SizedBox(height: 8),
      empty < 0
          ? Text('Toplam ${s.questions} soruyu geçiyor.', style: TextStyle(color: c.danger, fontWeight: FontWeight.w600))
          : Text('$empty boş, ${decimal(netOf(_c(s), _w(s), p.divisor))} net', style: TextStyle(color: c.text2)),
    ]));
  }
}
