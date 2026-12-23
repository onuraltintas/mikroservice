import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/dates.dart';
import '../../core/session.dart';
import '../../core/view.dart';
import '../../ui/widgets.dart';
import '../guardian/guardian_api.dart' show money;
import '../messages/message_api.dart' show MessageApi, Student, newId;
import '../staff/student_picker.dart';
import 'finance_api.dart';
import 'money_gate.dart';
import 'send_once.dart';

/// Records money already received; nothing is charged. Pops with true when saved.
class NewPaymentScreen extends ConsumerStatefulWidget {
  const NewPaymentScreen({super.key, this.installment});

  /// The installment it was opened from: its student and amount are filled in.
  final OpenInstallment? installment;
  @override
  ConsumerState<NewPaymentScreen> createState() => _NewPaymentScreenState();
}

class _NewPaymentScreenState extends ConsumerState<NewPaymentScreen> with SendOnce {
  late final String _workspace;
  final _id = newId();
  final _amount = TextEditingController(), _note = TextEditingController();
  ({String id, String name})? _student;
  List<OpenInstallment> _open = const [];

  /// The installments left out; the rest are closed from the oldest on.
  final Set<String> _skipped = {};
  int _method = 1;
  DateTime _day = today();

  @override
  void initState() {
    super.initState();
    _workspace = ref.read(viewProvider).workspace!.id;
    if (widget.installment case final i?) {
      _student = (id: i.studentId, name: i.studentName);
      _amount.text = money(i.remaining / 100).replaceAll(' ₺', '');
    }
  }

  @override
  void dispose() {
    _amount.dispose();
    _note.dispose();
    super.dispose();
  }

  Future<List<OpenInstallment>> _load() async {
    final open = await ref.read(financeApiProvider).openOf(_workspace, _student!.id);
    // Opened from one installment: the money is for that one unless the user says otherwise.
    if (_open.isEmpty && widget.installment?.studentId == _student!.id) _skipped.addAll([for (final i in open) if (i.id != widget.installment!.id) i.id]);
    _open = open;
    return open;
  }

  Map<String, int> get _parts => allocate(parseCents(_amount.text) ?? 0, _open.where((i) => !_skipped.contains(i.id)));

  Future<void> _pickDay() async {
    FocusScope.of(context).unfocus();
    final last = today();
    final day = await showDatePicker(context: context, firstDate: DateTime.utc(last.year - 3), initialDate: _day, lastDate: last, helpText: 'Ödemenin alındığı gün');
    if (day != null && mounted) setState(() => _day = DateTime.utc(day.year, day.month, day.day));
  }

  Future<void> _save() async {
    if (!uncertain) {
      final amount = parseCents(_amount.text);
      if (amount == null) return setState(() => error = 'Tutarı kontrol edin. Örnek: 1.250 ya da 1.250,50');
      FocusScope.of(context).unfocus();
      final parts = _parts, rest = amount - parts.values.fold(0, (a, b) => a + b);
      final yes = await ask(context, '${money(amount / 100)} kaydedilsin mi?', [
        _student!.name, '${paymentMethods[_method]}, ${dayMonth(_day)} ${_day.year}',
        for (final i in _open) if (parts[i.id] case final p?) '${i.label}: ${money(p / 100)}',
        if (rest > 0) 'Taksite yazılmayan: ${money(rest / 100)}',
      ].join('\n'), 'Kaydet');
      if (!yes || !mounted) return;
    }
    await sendOnce(() => FinanceApi.paymentRequest(id: _id, student: _student!.id, method: _method, amount: parseCents(_amount.text)!, day: _day, note: _note.text.trim(), parts: _parts),
        (request) => ref.read(financeApiProvider).recordPayment(_workspace, request));
  }

  @override
  Widget build(BuildContext context) => ListenableBuilder(listenable: Listenable.merge([_amount, _note]), builder: (context, _) => UnsavedGuard(
      unsaved: !sent && (uncertain || _student != null && widget.installment == null && _amount.text.trim().isNotEmpty || _note.text.trim().isNotEmpty), busy: busy,
      title: uncertain ? 'Kayıt kesinleşmedi' : 'Ödeme kaydedilmedi',
      text: uncertain ? 'Ödeme yazılmış olabilir. Çıkarsanız, yeniden kaydetmeden önce öğrencinin borcunu kontrol edin.' : 'Çıkarsanız yazdıklarınız silinir.',
      onDiscard: () => setState(() => sent = true),
      child: SubPage(title: 'Ödeme kaydet', child: MoneyGate(child: _student == null ? _pick() : Loader<List<OpenInstallment>>(key: ValueKey(_student!.id), load: _load, builder: _form)))));

  Widget _pick() => Loader<List<Student>>(load: () => MessageApi(ref.read(apiProvider), workspaceId: _workspace).students(), isEmpty: (s) => s.isEmpty,
      empty: const StateMessage(icon: Icons.school_outlined, title: 'Öğrenci yok', text: 'Öğrencileri maxkampus.com’daki panelden ekleyebilirsiniz.'),
      builder: (context, students) => ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), children: [
        Text('Öğrenci', style: Theme.of(context).textTheme.titleMedium),
        const SizedBox(height: 8),
        StudentPicker(students: students, onPick: (s) => setState(() { _student = (id: s.id, name: s.name); _open = const []; _skipped.clear(); error = null; })),
      ]));

  Widget _form(BuildContext context, List<OpenInstallment> open) {
    final titles = Theme.of(context).textTheme.titleMedium, muted = TextStyle(color: context.colors.text2);
    final amount = parseCents(_amount.text), parts = _parts;
    final rest = amount == null ? 0 : amount - parts.values.fold(0, (a, b) => a + b);
    return ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), children: [
      Text(_student!.name, style: titles),
      Text(open.isEmpty ? 'Ödenmemiş taksiti yok.' : 'Kalan borç ${money(open.fold(0, (a, i) => a + i.remaining) / 100)}', style: muted),
      if (widget.installment == null && !closed) Align(alignment: Alignment.centerLeft, child: TextButton(onPressed: () => setState(() { _student = null; error = null; }), child: const Text('Öğrenciyi değiştir'))),
      const SizedBox(height: 12),
      TextField(controller: _amount, enabled: !closed, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'Alınan tutar', suffixText: '₺')),
      const SizedBox(height: 16),
      Wrap(spacing: 8, runSpacing: 8, children: [
        for (final m in paymentMethods.entries) ChoiceChip(label: Text(m.value), selected: _method == m.key, onSelected: closed ? null : (_) => setState(() => _method = m.key)),
      ]),
      const SizedBox(height: 12),
      OutlinedButton.icon(onPressed: closed ? null : _pickDay, icon: const Icon(Icons.event_outlined), label: Text('Alındığı gün: ${dayLabel(_day)}')),
      if (open.isNotEmpty) ...[
        const SizedBox(height: 20),
        Text('Hangi taksitlere yazılsın?', style: titles),
        Text('Seçili taksitler en eskisinden başlanarak kapatılır.', style: muted),
        for (final i in open) CheckboxListTile(contentPadding: EdgeInsets.zero, controlAffinity: ListTileControlAffinity.leading, value: !_skipped.contains(i.id),
            onChanged: closed ? null : (on) => setState(() => on == true ? _skipped.remove(i.id) : _skipped.add(i.id)),
            title: Text('${i.label}, ${money(i.remaining / 100)}'),
            subtitle: Text('Son gün ${dayMonth(i.dueOn)} ${i.dueOn.year}${parts[i.id] == null ? '' : '\nBu ödemeden ${money(parts[i.id]! / 100)}'}')),
      ],
      if (rest > 0) Padding(padding: const EdgeInsets.only(top: 8), child: Text('${money(rest / 100)} hiçbir taksite yazılmayacak; öğrencinin bakiyesinden düşer.', style: muted)),
      const SizedBox(height: 16),
      TextField(controller: _note, enabled: !closed, maxLength: maxNote, textCapitalization: TextCapitalization.sentences, decoration: const InputDecoration(labelText: 'Not (isteğe bağlı)')),
      Text('Yalnızca kayıt tutulur; para transferi yapılmaz. Yanlış ödemeyi maxkampus.com’daki panelden geri alabilirsiniz.', style: muted),
      const SizedBox(height: 16),
      if (error != null) ...[ErrorNote(error!), const SizedBox(height: 12)],
      BusyButton(label: uncertain ? 'Tekrar gönder' : 'Kaydet', busy: busy, onPressed: _save),
    ]);
  }
}
