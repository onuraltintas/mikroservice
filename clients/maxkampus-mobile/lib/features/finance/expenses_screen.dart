import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/view.dart';
import '../../ui/widgets.dart';
import '../guardian/guardian_api.dart' show money;
import '../messages/message_api.dart' show newId;
import 'finance_api.dart';
import 'money_gate.dart';
import 'send_once.dart';

/// The month's expenses. Correcting or deleting one stays in the web panel.
class ExpensesScreen extends StatelessWidget {
  const ExpensesScreen({super.key});
  @override
  Widget build(BuildContext context) => const MoneyGate(child: _Expenses());
}

class _Expenses extends ConsumerStatefulWidget {
  const _Expenses();
  @override
  ConsumerState<_Expenses> createState() => _ExpensesState();
}

class _ExpensesState extends ConsumerState<_Expenses> {
  var _loader = GlobalKey<LoaderState<ExpenseList>>();
  DateTime _month = DateTime.utc(today().year, today().month);
  int _pages = 1;

  void _show(DateTime month) => setState(() { _month = month; _pages = 1; _loader = GlobalKey(); });

  Future<void> _add() async {
    final saved = await Navigator.of(context, rootNavigator: true).push<bool>(MaterialPageRoute(builder: (_) => const NewExpenseScreen()));
    if (saved != true || !mounted) return;
    toast(context, 'Gider kaydedildi.');
    _loader.currentState?.reload();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
      floatingActionButton: ref.watch(viewProvider).workspace?.readOnly == true ? null
          : FloatingActionButton.extended(onPressed: _add, icon: const Icon(Icons.add_rounded), label: const Text('Gider ekle')),
      body: Column(children: [
        MonthBar(month: _month, onChanged: _show),
        Expanded(child: Loader<ExpenseList>(key: _loader, load: () => ref.read(financeApiProvider).expenses(ref.read(viewProvider).workspace!.id, _month, pages: _pages),
            isEmpty: (l) => l.items.isEmpty, empty: const StateMessage(icon: Icons.receipt_long_outlined, title: 'Gider yok', text: 'Bu ay için kaydedilmiş gider yok.'),
            builder: (context, list) => ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.fromLTRB(16, 8, 16, 96), children: [
              Padding(padding: const EdgeInsets.fromLTRB(4, 0, 4, 12), child: Text('Toplam ${money(list.sum / 100)}', style: Theme.of(context).textTheme.titleMedium)),
              for (final e in list.items) Padding(padding: const EdgeInsets.only(bottom: 10), child: Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                Text(e.label, style: const TextStyle(fontWeight: FontWeight.w700)),
                Text(money(e.amount / 100), style: const TextStyle(fontWeight: FontWeight.w700)),
                Text([dayMonth(e.spentOn), ?e.teacher, ?e.description, if (e.monthly) 'Her ay'].join(' · '), style: TextStyle(color: context.colors.text2)),
              ]))),
              if (list.items.length < list.total) OutlinedButton(onPressed: () { _pages++; _loader.currentState?.reload(); }, child: const Text('Daha fazla göster')),
            ]))),
      ]));
}

/// Pops with true when saved.
class NewExpenseScreen extends ConsumerStatefulWidget {
  const NewExpenseScreen({super.key});
  @override
  ConsumerState<NewExpenseScreen> createState() => _NewExpenseScreenState();
}

class _NewExpenseScreenState extends ConsumerState<NewExpenseScreen> with SendOnce {
  late final String _workspace;
  final _id = newId();
  final _amount = TextEditingController(), _description = TextEditingController();
  int? _category;
  DateTime _day = today();
  bool _monthly = false;
  int _months = 12;

  @override
  void initState() {
    super.initState();
    _workspace = ref.read(viewProvider).workspace!.id;
  }

  @override
  void dispose() {
    _amount.dispose();
    _description.dispose();
    super.dispose();
  }

  Future<void> _pickDay() async {
    FocusScope.of(context).unfocus();
    final now = today();
    final day = await showDatePicker(context: context, firstDate: DateTime.utc(now.year - 3), initialDate: _day, lastDate: DateTime.utc(now.year + 1, 12, 31), helpText: 'Gider tarihi');
    if (day != null && mounted) setState(() => _day = DateTime.utc(day.year, day.month, day.day));
  }

  Future<void> _save() async {
    if (!uncertain) {
      final amount = parseCents(_amount.text);
      if (_category == null) return setState(() => error = 'Kategoriyi seçin.');
      if (amount == null) return setState(() => error = 'Tutarı kontrol edin. Örnek: 1.250 ya da 1.250,50');
      FocusScope.of(context).unfocus();
      final yes = await ask(context, '${money(amount / 100)} gider kaydedilsin mi?', [
        expenseCategories.firstWhere((c) => c.$1 == _category).$3, '${dayMonth(_day)} ${_day.year}',
        if (_monthly) '$_months ay boyunca her ay, toplam ${money(amount * _months / 100)}',
      ].join('\n'), 'Kaydet');
      if (!yes || !mounted) return;
    }
    await sendOnce(() {
      final description = _description.text.trim();
      return <String, dynamic>{'id': _id, 'category': _category, 'amount': parseCents(_amount.text)! / 100, 'spentOn': dateOnly(_day),
        'description': description.isEmpty ? null : description, 'months': _monthly ? _months : 1};
    }, (Json request) => ref.read(financeApiProvider).recordExpense(_workspace, request));
  }

  @override
  Widget build(BuildContext context) => ListenableBuilder(listenable: Listenable.merge([_amount, _description]), builder: (context, _) => UnsavedGuard(
      unsaved: !sent && (uncertain || _amount.text.trim().isNotEmpty || _description.text.trim().isNotEmpty), busy: busy,
      title: uncertain ? 'Kayıt kesinleşmedi' : 'Gider kaydedilmedi',
      text: uncertain ? 'Gider yazılmış olabilir. Çıkarsanız, yeniden kaydetmeden önce listeyi kontrol edin.' : 'Çıkarsanız yazdıklarınız silinir.',
      onDiscard: () => setState(() => sent = true),
      child: SubPage(title: 'Gider ekle', child: MoneyGate(child: _form(context)))));

  Widget _form(BuildContext context) {
    final titles = Theme.of(context).textTheme.titleMedium;
    return ListView(padding: const EdgeInsets.all(16), children: [
      Text('Kategori', style: titles),
      const SizedBox(height: 8),
      Wrap(spacing: 8, runSpacing: 8, children: [
        for (final (value, _, label) in expenseCategories) ChoiceChip(label: Text(label), selected: _category == value, onSelected: closed ? null : (_) => setState(() { _category = value; error = null; })),
      ]),
      const SizedBox(height: 20),
      TextField(controller: _amount, enabled: !closed, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'Tutar', suffixText: '₺')),
      const SizedBox(height: 12),
      OutlinedButton.icon(onPressed: closed ? null : _pickDay, icon: const Icon(Icons.event_outlined), label: Text('Tarih: ${dayLabel(_day)}')),
      SwitchListTile(contentPadding: EdgeInsets.zero, value: _monthly, onChanged: closed ? null : (on) => setState(() => _monthly = on), title: const Text('Her ay tekrarla')),
      if (_monthly) Row(children: [
        Expanded(child: Text('$_months ay (ilki dahil)')),
        IconButton(onPressed: closed || _months <= 2 ? null : () => setState(() => _months--), icon: const Icon(Icons.remove_rounded), tooltip: 'Bir ay azalt'),
        IconButton(onPressed: closed || _months >= maxMonths ? null : () => setState(() => _months++), icon: const Icon(Icons.add_rounded), tooltip: 'Bir ay artır'),
      ]),
      const SizedBox(height: 12),
      TextField(controller: _description, enabled: !closed, maxLength: maxDescription, textCapitalization: TextCapitalization.sentences, decoration: const InputDecoration(labelText: 'Açıklama (isteğe bağlı)')),
      Text('Yanlış gideri maxkampus.com’daki panelden düzeltebilir ya da silebilirsiniz.', style: TextStyle(color: context.colors.text2)),
      const SizedBox(height: 16),
      if (error != null) ...[ErrorNote(error!), const SizedBox(height: 12)],
      BusyButton(label: uncertain ? 'Tekrar gönder' : 'Kaydet', busy: busy, onPressed: _save),
    ]);
  }
}
