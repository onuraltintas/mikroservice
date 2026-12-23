import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/dates.dart';
import '../../core/view.dart';
import '../../ui/widgets.dart';
import '../guardian/guardian_api.dart' show money;
import 'finance_api.dart';
import 'money_gate.dart';
import 'new_payment_screen.dart';

/// Unpaid installments, the late ones first; a tap records a payment for that student.
class PaymentsScreen extends StatelessWidget {
  const PaymentsScreen({super.key});
  @override
  Widget build(BuildContext context) => const MoneyGate(child: _Payments());
}

class _Payments extends ConsumerStatefulWidget {
  const _Payments();
  @override
  ConsumerState<_Payments> createState() => _PaymentsState();
}

class _PaymentsState extends ConsumerState<_Payments> {
  static const _filters = {'overdue': 'Geciken', 'upcoming': 'Günü gelmeyen', 'open': 'Bütün borçlar'};
  var _loader = GlobalKey<LoaderState<InstallmentList>>();
  String _status = 'overdue', _search = '';
  int _pages = 1;
  Timer? _typing;

  @override
  void dispose() {
    _typing?.cancel();
    super.dispose();
  }

  /// Another filter starts a fresh list, so a late answer of the old one is not shown.
  void _show({String? status, String? search}) => setState(() {
        _status = status ?? _status;
        _search = search ?? _search;
        _pages = 1;
        _loader = GlobalKey();
      });

  Future<void> _record([OpenInstallment? installment]) async {
    final saved = await Navigator.of(context, rootNavigator: true).push<bool>(MaterialPageRoute(builder: (_) => NewPaymentScreen(installment: installment)));
    if (saved != true || !mounted) return;
    toast(context, 'Ödeme kaydedildi.');
    _loader.currentState?.reload();
  }

  @override
  Widget build(BuildContext context) {
    final workspace = ref.watch(viewProvider).workspace, editable = workspace?.readOnly != true;
    final muted = TextStyle(color: context.colors.text2);
    return Scaffold(
        floatingActionButton: !editable ? null : FloatingActionButton.extended(onPressed: _record, icon: const Icon(Icons.add_rounded), label: const Text('Ödeme kaydet')),
        // The filter stays outside the loader: typing keeps the keyboard while the list changes.
        body: Column(children: [
          Padding(padding: const EdgeInsets.fromLTRB(16, 12, 16, 0), child: Column(mainAxisSize: MainAxisSize.min, children: [
          TextField(textInputAction: TextInputAction.search, decoration: const InputDecoration(labelText: 'Öğrenci ara', prefixIcon: Icon(Icons.search_rounded)),
              onChanged: (t) { _typing?.cancel(); _typing = Timer(const Duration(milliseconds: 400), () { if (mounted && t.trim() != _search) _show(search: t.trim()); }); }),
          const SizedBox(height: 8),
          SingleChildScrollView(scrollDirection: Axis.horizontal, child: Row(children: [
            for (final f in _filters.entries) Padding(padding: const EdgeInsets.only(right: 8), child: ChoiceChip(label: Text(f.value), selected: _status == f.key, onSelected: (_) => _show(status: f.key))),
          ])),
        ])),
          Expanded(child: Loader<InstallmentList>(key: _loader,
            load: () => ref.read(financeApiProvider).installments(ref.read(viewProvider).workspace!.id, status: _status, search: _search, pages: _pages),
            builder: (context, list) => ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.fromLTRB(16, 12, 16, 96), children: [
              if (list.total > 0) Padding(padding: const EdgeInsets.fromLTRB(4, 0, 4, 12), child: Text('${list.total} taksit, toplam ${money(list.outstanding / 100)}', style: Theme.of(context).textTheme.titleMedium)),
              if (list.items.isEmpty) StateMessage(icon: Icons.check_circle_outline_rounded, title: _search.isEmpty && _status == 'overdue' ? 'Geciken ödeme yok' : 'Kayıt yok',
                  text: _search.isNotEmpty ? 'Bu aramayla eşleşen borç bulunamadı.' : 'Bu bölümde ödenmemiş taksit yok.'),
              for (final i in list.items) Padding(padding: const EdgeInsets.only(bottom: 10), child: Panel(padding: EdgeInsets.zero, child: ListTile(
                  minTileHeight: 64, contentPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 4), onTap: editable ? () => _record(i) : null,
                  title: Text(i.studentName, style: const TextStyle(fontWeight: FontWeight.w700)),
                  subtitle: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                    Text(money(i.remaining / 100), style: TextStyle(fontWeight: FontWeight.w700, color: context.colors.text)),
                    Text([?i.courseName, i.label].join(' · '), style: muted),
                    Text('Son gün ${dayMonth(i.dueOn)} ${i.dueOn.year}${i.overdueDays > 0 ? ' · ${i.overdueDays} gün gecikti' : ''}', style: muted),
                  ]),
                  trailing: editable ? Icon(Icons.chevron_right_rounded, color: context.colors.text2) : null))),
              if (list.items.length < list.total) OutlinedButton(onPressed: () { _pages++; _loader.currentState?.reload(); }, child: const Text('Daha fazla göster')),
            ]))),
        ]));
  }
}
