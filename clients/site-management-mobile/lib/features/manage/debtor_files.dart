import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/format.dart';
import '../../core/session.dart';
import '../../ui/kit.dart';
import '../../ui/widgets.dart';

/// 16.12.2026: debt files — one Excel per person with their open charges, total and advance, or everybody's files in one zip.
/// The phone's share sheet opens, so a file can go to the person by WhatsApp or e-mail, or be saved.

/// People whose name or flat contains [query]; only the debtors of [unitId] when given. Pure so it is tested.
List<Json> filterDebtors(List<Json> people, {String query = '', String? unitId}) {
  String fold(String s) => s.replaceAll('İ', 'i').replaceAll('I', 'ı').toLowerCase();
  final q = fold(query.trim());
  return people.where((d) {
    if (unitId != null && !(d['unitIds'] as List).contains(unitId)) return false;
    return q.isEmpty || fold('${d['name']} ${(d['units'] as List).join(' ')}').contains(q);
  }).toList();
}

Future<void> _shareOne(BuildContext context, Api api, Json d) =>
    shareFile(context, () => api.bytes(api.p('/debtors/${d['key']}/xlsx')), d['fileName'] as String);

/// The file of a flat's debtor; with more than one (an owner and a tenant) the person is chosen first.
Future<void> shareUnitDebt(BuildContext context, WidgetRef ref, String unitId) async {
  final api = ref.read(apiProvider);
  try {
    final mine = filterDebtors((await api.get(api.p('/debtors')) as List).cast<Json>(), unitId: unitId);
    if (!context.mounted) return;
    if (mine.isEmpty) return toast(context, 'Bu dairenin açık borcu yok.', error: true);
    if (mine.length == 1) return await _shareOne(context, api, mine.first);
    await showDebtorFiles(context, ref, unitId: unitId);
  } on ApiError catch (e) {
    if (context.mounted) toast(context, e.message, error: true);
  }
}

Future<void> showDebtorFiles(BuildContext context, WidgetRef ref, {String? unitId}) => showModalBottomSheet<void>(
    context: context, isScrollControlled: true, useSafeArea: true, showDragHandle: true,
    builder: (_) => FractionallySizedBox(heightFactor: unitId == null ? .9 : .5, child: DebtorFilesSheet(unitId: unitId)));

class DebtorFilesSheet extends ConsumerStatefulWidget {
  const DebtorFilesSheet({super.key, this.unitId});
  final String? unitId;
  @override
  ConsumerState<DebtorFilesSheet> createState() => _DebtorFilesState();
}

class _DebtorFilesState extends ConsumerState<DebtorFilesSheet> {
  String _q = '';
  String? _busy;

  Future<void> _run(String key, Future<void> Function() job) async {
    setState(() => _busy = key);
    try { await job(); } finally { if (mounted) setState(() => _busy = null); }
  }

  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    return Loader<List<dynamic>>(
      load: () async => await api.get(api.p('/debtors')) as List,
      builder: (context, data, reload) {
        final people = data.cast<Json>();
        final shown = filterDebtors(people, query: _q, unitId: widget.unitId);
        return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          Padding(padding: const EdgeInsets.fromLTRB(20, 0, 20, 10), child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            Text('Borç dosyaları (Excel)', style: Theme.of(context).textTheme.titleLarge),
            const SizedBox(height: 4),
            Text(widget.unitId == null ? 'Her kişi için ayrı dosya: açık borçları, toplamı ve varsa avansı.' : 'Bu dairede birden fazla borçlu var; kişiyi seçin.',
                style: TextStyle(color: context.c.text3, fontSize: 13)),
            if (widget.unitId == null && people.isNotEmpty) ...[
              const SizedBox(height: 12),
              FilledButton.icon(
                onPressed: _busy != null ? null : () => _run('all', () => shareFile(context, () => api.bytes(api.p('/debtors/zip')), 'borclular-${todayIso()}.zip')),
                icon: const Icon(Icons.folder_zip_rounded),
                label: Text(_busy == 'all' ? 'Hazırlanıyor…' : 'Tüm borçlular (${people.length} dosya, ZIP)')),
              const SizedBox(height: 10),
              TextField(onChanged: (v) => setState(() => _q = v),
                  decoration: const InputDecoration(prefixIcon: Icon(Icons.search_rounded), hintText: 'Ad ya da daire ara')),
            ],
          ])),
          Expanded(child: shown.isEmpty
              ? ListView(children: [EmptyView(icon: Icons.check_circle_rounded, title: people.isEmpty ? 'Açık borcu olan kişi yok' : 'Eşleşen kişi yok', accent: Accent.finance(context))])
              : ListView.builder(padding: const EdgeInsets.fromLTRB(16, 0, 16, 24), itemCount: shown.length, itemBuilder: (_, i) {
                  final d = shown[i];
                  final credit = d['creditMinorUnits'] as int;
                  return Card(child: ListTile(
                    onTap: _busy != null ? null : () => _run(d['key'] as String, () => _shareOne(context, api, d)),
                    title: Text(d['name'] as String, maxLines: 1, overflow: TextOverflow.ellipsis, style: const TextStyle(fontWeight: FontWeight.w700)),
                    subtitle: Text('${(d['units'] as List).join(', ')} · ${d['chargeCount']} borç${credit > 0 ? ' · avans ${money(credit)}' : ''}', maxLines: 2, overflow: TextOverflow.ellipsis),
                    trailing: Row(mainAxisSize: MainAxisSize.min, children: [
                      MoneyText(money(d['openMinorUnits'] as int)),
                      const SizedBox(width: 10),
                      _busy == d['key'] ? const SizedBox.square(dimension: 22, child: CircularProgressIndicator(strokeWidth: 2))
                          : Icon(Icons.ios_share_rounded, size: 22, color: context.c.text3, semanticLabel: '${d['name']} borç dosyasını paylaş'),
                    ]),
                  ));
                })),
        ]);
      },
    );
  }
}
