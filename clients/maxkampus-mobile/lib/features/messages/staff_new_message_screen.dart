import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../ui/widgets.dart';
import '../guardian/guardian_api.dart' show turkishKey;
import 'message_api.dart';

/// Picks a student, then one of their guardians, and sends the first message. Pops with the conversation's id.
class StaffNewMessageScreen extends ConsumerStatefulWidget {
  const StaffNewMessageScreen({super.key});
  @override
  ConsumerState<StaffNewMessageScreen> createState() => _StaffNewMessageScreenState();
}

class _StaffNewMessageScreenState extends ConsumerState<StaffNewMessageScreen> {
  static const _shown = 30;
  final _search = TextEditingController(), _body = TextEditingController();
  final _conversationId = newId();

  /// Changes with the text, so an edited message is not taken for the one sent before.
  String _messageId = newId();

  /// The institution this page was opened in.
  late final MessageApi _api = ref.read(messageApiProvider);
  Student? _student;
  List<StaffTarget> _targets = const [];
  StaffTarget? _target;
  bool? _asInstitution;
  bool _busy = false, _loadingTargets = false, _sent = false;
  String? _error;

  @override
  void dispose() {
    _search.dispose();
    _body.dispose();
    super.dispose();
  }

  Future<void> _choose(Student student) async {
    FocusScope.of(context).unfocus();
    setState(() { _student = student; _target = null; _asInstitution = null; _targets = const []; _loadingTargets = true; _error = null; });
    try {
      final targets = await _api.staffTargets(student.id);
      if (!mounted || _student != student) return;
      final open = targets.where((t) => t.hasAccount).toList();
      setState(() => _targets = targets);
      if (open.length == 1) _pick(open.single);
    } on ApiError catch (e) {
      if (mounted && _student == student) setState(() => _error = messageProblem(e));
    } finally {
      if (mounted && _student == student) setState(() => _loadingTargets = false);
    }
  }

  void _pick(StaffTarget t) => setState(() { _target = t; _error = null; _asInstitution = t.asTeacher && t.asInstitution ? null : t.asInstitution; });

  Future<void> _send() async {
    final body = _body.text.trim();
    if (_student == null || _target == null) return setState(() => _error = 'Öğrenciyi ve veliyi seçin.');
    if (_asInstitution == null) return setState(() => _error = 'Kimin adına yazacağınızı seçin.');
    if (body.isEmpty) return setState(() => _error = 'Mesajınızı yazın.');
    FocusScope.of(context).unfocus();
    setState(() { _busy = true; _error = null; });
    try {
      final thread = await _api.startAsStaff(id: _conversationId, messageId: _messageId, student: _student!.id, guardian: _target!.guardianId,
          asInstitution: _asInstitution!, body: body);
      if (!mounted) return;
      setState(() { _busy = false; _sent = true; });
      WidgetsBinding.instance.addPostFrameCallback((_) { if (mounted) Navigator.of(context).pop(thread.conversation.id); });
    } on ApiError catch (e) {
      if (mounted) setState(() { _busy = false; _error = messageProblem(e); });
    }
  }

  @override
  Widget build(BuildContext context) => ListenableBuilder(listenable: _body, builder: (context, _) => UnsavedGuard(
      unsaved: !_sent && _body.text.trim().isNotEmpty, busy: _busy, title: 'Mesaj gönderilmedi', text: 'Çıkarsanız yazdığınız mesaj silinir.',
      onDiscard: () => setState(() => _sent = true),
      child: SubPage(title: 'Yeni mesaj', child: Loader<List<Student>>(load: _api.students, isEmpty: (s) => s.isEmpty,
          empty: const StateMessage(icon: Icons.school_outlined, title: 'Öğrenci yok', text: 'Ders verdiğiniz bir öğrenci olunca velisine buradan yazabilirsiniz.'),
          builder: _form))));

  Widget _form(BuildContext context, List<Student> students) {
    final titles = Theme.of(context).textTheme.titleMedium, muted = TextStyle(color: context.colors.text2);
    return ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), children: [
      Text('Öğrenci', style: titles),
      const SizedBox(height: 8),
      if (_student case final student?) Panel(padding: EdgeInsets.zero, child: ListTile(minTileHeight: 56, title: Text(student.name, style: const TextStyle(fontWeight: FontWeight.w700)),
          trailing: TextButton(onPressed: _busy ? null : () => setState(() { _student = null; _target = null; _targets = const []; _error = null; }), child: const Text('Değiştir'))))
      else ListenableBuilder(listenable: _search, builder: (context, _) {
        final wanted = turkishKey(_search.text.trim());
        final found = [for (final s in students) if (turkishKey(s.name).contains(wanted)) s];
        return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          if (students.length > 8) Padding(padding: const EdgeInsets.only(bottom: 8), child: TextField(controller: _search,
              decoration: const InputDecoration(labelText: 'Öğrenci ara', prefixIcon: Icon(Icons.search_rounded)))),
          for (final s in found.take(_shown)) ListTile(minTileHeight: 48, title: Text(s.name), trailing: const Icon(Icons.chevron_right_rounded), onTap: () => _choose(s)),
          if (found.isEmpty) Text('Bu adla öğrenci bulunamadı.', style: muted),
          if (found.length > _shown) Text('${found.length - _shown} öğrenci daha var; adını yazarak arayın.', style: muted),
        ]);
      }),
      if (_student != null) ...[
        const SizedBox(height: 20),
        Text('Veli', style: titles),
        const SizedBox(height: 8),
        if (_loadingTargets) const LinearProgressIndicator(semanticsLabel: 'Yükleniyor')
        else if (_targets.isEmpty && _error == null) Text('Bu öğrenciye bağlı veli yok. Veliyi maxkampus.com’daki panelden ekleyebilirsiniz.', style: muted)
        else ...[
          Wrap(spacing: 8, runSpacing: 8, children: [
            for (final t in _targets) if (t.hasAccount) ChoiceChip(label: Text(t.label), selected: _target == t, onSelected: _busy ? null : (_) => _pick(t)),
          ]),
          for (final t in _targets) if (!t.hasAccount) Padding(padding: const EdgeInsets.only(top: 8),
              child: Text('${t.label}: maxkampüs hesabı yok, mesaj yazılamaz.', style: muted)),
        ],
        if (_target case final t? when t.asTeacher && t.asInstitution) ...[
          const SizedBox(height: 20),
          Text('Kimin adına', style: titles),
          const SizedBox(height: 8),
          Wrap(spacing: 8, runSpacing: 8, children: [
            for (final (label, value) in [('Öğretmen olarak', false), ('Kurum adına', true)])
              ChoiceChip(label: Text(label), selected: _asInstitution == value, onSelected: _busy ? null : (_) => setState(() { _asInstitution = value; _error = null; })),
          ]),
        ],
        if (_target != null) ...[
          const SizedBox(height: 20),
          TextField(controller: _body, enabled: !_busy, minLines: 5, maxLines: 10, maxLength: maxMessageLength, textCapitalization: TextCapitalization.sentences,
              onChanged: (_) => _messageId = newId(), decoration: const InputDecoration(labelText: 'Mesaj', alignLabelWithHint: true)),
        ],
      ],
      const SizedBox(height: 8),
      if (_error != null) ...[ErrorNote(_error!), const SizedBox(height: 12)],
      if (_target != null) BusyButton(label: 'Gönder', busy: _busy, onPressed: _send),
    ]);
  }
}
