import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/view.dart';
import '../../ui/widgets.dart';
import '../messages/message_api.dart' show newId;
import 'homework_api.dart';
import 'today_screen.dart' show StaffCard;

typedef _Homework = ({List<Homework> coming, List<Homework> past, Map<String, String> groups});

/// The teacher's homework: what is still due, then what is over with the newest first.
class HomeworkListScreen extends ConsumerStatefulWidget {
  const HomeworkListScreen({super.key});
  @override
  ConsumerState<HomeworkListScreen> createState() => _HomeworkListScreenState();
}

class _HomeworkListScreenState extends ConsumerState<HomeworkListScreen> {
  static const _step = 30;
  final _loader = GlobalKey<LoaderState<_Homework>>();
  int _pastShown = _step;

  Future<_Homework> _load() async {
    final id = ref.read(viewProvider).workspace!.id, api = ref.read(homeworkApiProvider);
    final homework = api.all(id), groups = api.groups(id);
    await Future.wait([homework, groups]);
    final all = (await homework)..sort((a, b) => a.dueAt.compareTo(b.dueAt)), now = today();
    return (coming: all.where((h) => !h.dueDay.isBefore(now)).toList(), past: all.where((h) => h.dueDay.isBefore(now)).toList().reversed.toList(),
      groups: {for (final g in await groups) g.id: g.name});
  }

  Future<void> _open(Homework h) async {
    await context.push('/odev/${h.id}');
    if (mounted) _loader.currentState?.reload();
  }

  Future<void> _new() async {
    final given = await Navigator.of(context).push<bool>(MaterialPageRoute(builder: (_) => const NewHomeworkScreen(), fullscreenDialog: true));
    if (given != true || !mounted) return;
    toast(context, 'Ödev verildi.');
    _loader.currentState?.reload();
  }

  Widget _card(Homework h, Map<String, String> groups) => StaffCard(title: h.title,
      subtitle: [?h.courseName, if (h.oneToOne) 'Birebir' else ?groups[h.groupId], '${h.studentCount} öğrenci'].join(' · '),
      note: 'Son gün: ${dayLabel(h.dueDay)}', onTap: () => _open(h));

  @override
  Widget build(BuildContext context) => Scaffold(
      backgroundColor: Colors.transparent,
      floatingActionButton: ref.watch(viewProvider).workspace?.readOnly == true ? null
          : FloatingActionButton.extended(onPressed: _new, icon: const Icon(Icons.add_rounded), label: const Text('Ödev ver')),
      body: Loader<_Homework>(key: _loader, load: _load, isEmpty: (d) => d.coming.isEmpty && d.past.isEmpty,
          empty: const StateMessage(icon: Icons.assignment_outlined, title: 'Henüz ödev yok', text: 'Gruplarınıza verdiğiniz ödevler burada listelenir.'),
          builder: (context, d) => ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.fromLTRB(16, 8, 16, 96), children: [
            _heading('Süresi dolmayanlar'),
            if (d.coming.isEmpty) Padding(padding: const EdgeInsets.fromLTRB(4, 0, 4, 8), child: Text('Süresi dolmamış ödev yok.', style: TextStyle(color: context.colors.text2))),
            for (final h in d.coming) _card(h, d.groups),
            if (d.past.isNotEmpty) _heading('Geçmiş ödevler'),
            for (final h in d.past.take(_pastShown)) _card(h, d.groups),
            if (d.past.length > _pastShown) TextButton(onPressed: () => setState(() => _pastShown += _step), child: const Text('Daha eski ödevleri göster')),
          ])));

  Widget _heading(String text) => Padding(padding: const EdgeInsets.fromLTRB(4, 8, 4, 8), child: Semantics(header: true, child: Text(text, style: Theme.of(context).textTheme.titleMedium)));
}

/// Gives homework to a group. Files, and homework for a single student, stay in the web panel.
class NewHomeworkScreen extends ConsumerStatefulWidget {
  const NewHomeworkScreen({super.key});
  @override
  ConsumerState<NewHomeworkScreen> createState() => _NewHomeworkScreenState();
}

class _NewHomeworkScreenState extends ConsumerState<NewHomeworkScreen> {
  /// The institution the page was opened in, also under a page of another one.
  late final String _workspace = ref.read(viewProvider).workspace!.id;
  final _id = newId();
  final _title = TextEditingController(), _instructions = TextEditingController();
  Group? _group;
  DateTime? _day;
  bool _busy = false, _sent = false;
  String? _error;

  @override
  void dispose() {
    _title.dispose();
    _instructions.dispose();
    super.dispose();
  }

  Future<List<Group>> _load() async {
    final groups = [for (final g in await ref.read(homeworkApiProvider).groups(_workspace)) if (!g.archived && g.studentCount > 0) g];
    if (groups.length == 1) _group ??= groups.single;
    return groups;
  }

  Future<void> _pick() async {
    FocusScope.of(context).unfocus();
    final first = firstDueDay();
    final day = await showDatePicker(context: context, firstDate: first, initialDate: _day == null || _day!.isBefore(first) ? first : _day,
        lastDate: DateTime.utc(first.year + 1, 12, 31), helpText: 'Son gün');
    if (day != null && mounted) setState(() { _day = DateTime.utc(day.year, day.month, day.day); _error = null; });
  }

  Future<void> _send() async {
    final title = _title.text.trim(), instructions = _instructions.text.trim();
    if (_group == null) return setState(() => _error = 'Grubu seçin.');
    if (title.isEmpty) return setState(() => _error = 'Ödevin başlığını yazın.');
    if (_day == null) return setState(() => _error = 'Son günü seçin.');
    FocusScope.of(context).unfocus();
    setState(() { _busy = true; _error = null; });
    try {
      await ref.read(homeworkApiProvider).create(_workspace, id: _id, group: _group!, title: title,
          instructions: instructions.isEmpty ? null : instructions, day: _day!);
      if (!mounted) return;
      setState(() { _busy = false; _sent = true; });
      WidgetsBinding.instance.addPostFrameCallback((_) { if (mounted) Navigator.of(context).pop(true); });
    } catch (e) {
      if (mounted) setState(() { _busy = false; _error = 'Ödev verilmedi. ${e is ApiError ? e.message : 'Tekrar deneyin.'}'; });
    }
  }

  @override
  Widget build(BuildContext context) => ListenableBuilder(listenable: Listenable.merge([_title, _instructions]), builder: (context, _) => UnsavedGuard(
      unsaved: !_sent && (_title.text.trim().isNotEmpty || _instructions.text.trim().isNotEmpty), busy: _busy,
      title: 'Ödev verilmedi', text: 'Çıkarsanız yazdıklarınız silinir.', onDiscard: () => setState(() => _sent = true),
      child: SubPage(title: 'Ödev ver', child: Loader<List<Group>>(load: _load, isEmpty: (g) => g.isEmpty,
          empty: const StateMessage(icon: Icons.groups_outlined, title: 'Ödev verilecek grup yok',
              text: 'Öğrencisi olan bir grubunuz olunca buradan ödev verebilirsiniz. Birebir öğrencilere maxkampus.com’daki panelden verilir.'),
          builder: (context, groups) => ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), children: [
            Text('Grup', style: Theme.of(context).textTheme.titleMedium),
            const SizedBox(height: 8),
            Wrap(spacing: 8, runSpacing: 8, children: [
              for (final g in groups) ChoiceChip(label: Text('${g.name} · ${g.courseName}'), selected: _group?.id == g.id,
                  onSelected: _busy ? null : (_) => setState(() { _group = g; _error = null; })),
            ]),
            const SizedBox(height: 20),
            TextField(controller: _title, enabled: !_busy, maxLength: maxTitle, textCapitalization: TextCapitalization.sentences, decoration: const InputDecoration(labelText: 'Başlık')),
            const SizedBox(height: 8),
            TextField(controller: _instructions, enabled: !_busy, minLines: 3, maxLines: 8, maxLength: maxInstructions, textCapitalization: TextCapitalization.sentences,
                decoration: const InputDecoration(labelText: 'Açıklama (isteğe bağlı)', alignLabelWithHint: true)),
            const SizedBox(height: 8),
            OutlinedButton.icon(onPressed: _busy ? null : _pick, icon: const Icon(Icons.event_outlined), label: Text(_day == null ? 'Son günü seç' : 'Son gün: ${dayLabel(_day!)}')),
            const SizedBox(height: 16),
            Text('Dosya eklemek ve birebir öğrenciye ödev vermek için maxkampus.com’daki paneli kullanın.', style: TextStyle(color: context.colors.text2)),
            const SizedBox(height: 16),
            if (_error != null) ...[ErrorNote(_error!), const SizedBox(height: 12)],
            BusyButton(label: 'Ödevi ver', busy: _busy, onPressed: _send),
          ])))));
}
