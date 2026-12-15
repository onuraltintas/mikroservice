import 'package:flutter/material.dart';
import 'package:flutter_animate/flutter_animate.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/format.dart';
import '../../core/session.dart';
import '../../ui/kit.dart';
import '../../ui/widgets.dart';
import 'quick_collect.dart';

/// Manager, board and auditor home: the site's numbers and what needs attention.
class ManagerHome extends ConsumerWidget {
  const ManagerHome({super.key});
  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final api = ref.read(apiProvider);
    final s = ref.watch(sessionProvider);
    return Loader<List<dynamic>>(
      load: () => Future.wait([
        api.get(api.p('/finance/summary')),
        s.isAuditorOnly ? Future.value(<dynamic>[]) : api.get(api.p('/reports/unit-balances')),
        s.isBoard ? api.get(api.p('/payment-notices'), query: {'status': 1}) : Future.value(<dynamic>[]),
      ]),
      builder: (context, d, reload) {
        final f = d[0] as Json;
        final pending = (d[2] as List).length;
        return ListView(padding: const EdgeInsets.all(16), children: [
          // 15.12.2026: who owes comes first; one tap collects a flat's whole debt.
          if (!s.isAuditorOnly) ...[DebtorsCard(rows: (d[1] as List).cast<Json>(), manager: s.isManager, onChanged: reload), const SizedBox(height: 14)],
          // 15.12.2026: the tiles grow with the phone's text size (a fixed aspect ratio cut them at 140 %).
          GridView(
            shrinkWrap: true, physics: const NeverScrollableScrollPhysics(),
            gridDelegate: SliverGridDelegateWithFixedCrossAxisCount(crossAxisCount: MediaQuery.of(context).size.width > 600 ? 4 : 2,
                mainAxisSpacing: 10, crossAxisSpacing: 10, mainAxisExtent: 70 + 46 * MediaQuery.textScalerOf(context).scale(1).clamp(1.0, 2.0)),
            children: [
              _Tile('Kasa ve banka', money(f['totalCashAndBankMinorUnits'] as int), Icons.account_balance_rounded, Accent.payment(context)),
              _Tile('Tahsilat oranı', '%${f['collectionRatePercent']}', Icons.donut_large_rounded, Accent.finance(context)),
              _Tile('Geciken', money(f['totalOverdueMinorUnits'] as int), Icons.hourglass_bottom_rounded, Accent.ticket(context),
                  color: (f['totalOverdueMinorUnits'] as int) > 0 ? context.c.danger : null),
              _Tile('Gider', money(f['totalExpenseMinorUnits'] as int), Icons.receipt_long_rounded, Accent.announce(context)),
            ].animate(interval: 50.ms).fadeIn().slideY(begin: .1),
          ),
          if (s.isBoard) ...[
            const SizedBox(height: 14),
            Row(children: [
              Expanded(child: _Action('Havaleler${pending > 0 ? ' ($pending)' : ''}', Icons.notifications_active_rounded, Accent.notice(context), () => context.go('/havaleler'))),
              const SizedBox(width: 10),
              Expanded(child: _Action('Tahsilat', Icons.volunteer_activism_rounded, Accent.payment(context), () => context.go('/tahsilat'))),
              if (s.isManager) ...[const SizedBox(width: 10), Expanded(child: _Action('Mesaj', Icons.send_rounded, Accent.announce(context), () => context.push('/mesaj')))],
            ]),
          ],
          Section(title: 'Site', child: Card(child: Column(children: [
            if (s.isBoard) ListTile(
              leading: IconTile(Icons.build_rounded, Accent.ticket(context), size: 40),
              title: const Text('Talepler'), subtitle: const Text('Arıza ve öneriler'), trailing: const Icon(Icons.chevron_right), onTap: () => context.push('/talepler')),
            ListTile(
              leading: IconTile(Icons.campaign_rounded, Accent.announce(context), size: 40),
              title: const Text('Duyurular'), trailing: const Icon(Icons.chevron_right), onTap: () => context.push('/duyurular')),
            ListTile(
              leading: IconTile(Icons.bar_chart_rounded, Accent.report(context), size: 40),
              title: const Text('Raporlar'), subtitle: const Text('Gelir-gider ve denetim raporu'), trailing: const Icon(Icons.chevron_right), onTap: () => context.push('/raporlar')),
          ]))),
        ]);
      },
    );
  }
}

/// 15.12.2026: the home screen's debtor card: totals, the five largest debts, collect in one tap, remind.
class DebtorsCard extends ConsumerWidget {
  const DebtorsCard({super.key, required this.rows, required this.manager, required this.onChanged});
  final List<Json> rows;
  final bool manager;
  final Future<void> Function() onChanged;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final sum = summarizeDebtors(rows);
    final muted = TextStyle(color: context.c.text3, fontWeight: FontWeight.w600);
    return Card(child: Padding(padding: const EdgeInsets.fromLTRB(16, 14, 8, 6), child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Padding(padding: const EdgeInsets.only(right: 8), child: Row(children: [
        IconTile(Icons.volunteer_activism_rounded, Accent.payment(context), size: 40),
        const SizedBox(width: 12),
        Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text('Borçlular', style: Theme.of(context).textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w800)),
          Text(sum.debtorCount == 0 ? 'Açık borç yok' : '${sum.debtorCount} daire · ${money(sum.totalOpenMinorUnits)}', style: muted,
              maxLines: 1, overflow: TextOverflow.ellipsis),
          if (sum.overdueCount > 0) Text('${money(sum.overdueMinorUnits)} gecikmiş · ${sum.overdueCount} daire',
              style: TextStyle(color: context.c.danger, fontWeight: FontWeight.w700), maxLines: 1, overflow: TextOverflow.ellipsis),
        ])),
      ])),
      const SizedBox(height: 6),
      if (sum.topDebtors.isEmpty)
        Padding(padding: const EdgeInsets.symmetric(vertical: 14), child: Text('Açık borç yok. Tüm daireler ödemiş.', textAlign: TextAlign.center, style: muted))
      else
        for (final r in sum.topDebtors) _DebtorRow(row: r, manager: manager, onChanged: onChanged),
      Wrap(alignment: WrapAlignment.spaceBetween, crossAxisAlignment: WrapCrossAlignment.center, children: [
        TextButton.icon(onPressed: () => context.push('/borclular'), icon: const Icon(Icons.list_alt_rounded), label: const Text('Tüm borçlular')),
        if (manager && sum.debtorCount > 0)
          TextButton.icon(onPressed: () => context.push('/borclular?hatirlat=1'), icon: const Icon(Icons.notifications_active_rounded), label: const Text('Hatırlat')),
      ]),
    ])));
  }
}

class _DebtorRow extends ConsumerWidget {
  const _DebtorRow({required this.row, required this.manager, required this.onChanged});
  final Json row;
  final bool manager;
  final Future<void> Function() onChanged;
  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final late = (row['maxOverdueDays'] as num?)?.toInt() ?? 0;
    final label = '${row['blockName']} / ${row['unitNumber']}';
    final id = row['unitId'] as String;
    return InkWell(
      borderRadius: BorderRadius.circular(12),
      // A manager lands on the payment form for this flat; board members see the flat's card.
      onTap: () => manager ? context.go('/tahsilat?daire=$id') : context.push('/daire/$id'),
      child: ConstrainedBox(constraints: const BoxConstraints(minHeight: 52), child: Row(children: [
        Expanded(child: Padding(padding: const EdgeInsets.symmetric(vertical: 6), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text(label, style: const TextStyle(fontWeight: FontWeight.w700), maxLines: 1, overflow: TextOverflow.ellipsis),
          Text('${row['primaryResidentName'] ?? 'Boş'}${late > 0 ? ' · $late gün gecikti' : ''}', maxLines: 1, overflow: TextOverflow.ellipsis,
              style: TextStyle(fontSize: 12, color: late > 0 ? context.c.danger : context.c.text3)),
        ]))),
        const SizedBox(width: 8),
        MoneyText(money(row['balanceMinorUnits'] as int), danger: late > 0),
        if (manager) IconButton(
          tooltip: 'Tamamını tahsil et',
          icon: Icon(Icons.done_all_rounded, color: context.c.brand),
          onPressed: () async { if (await quickCollect(context, ref, unitId: id, label: label)) await onChanged(); },
        ) else const SizedBox(width: 8),
      ])),
    );
  }
}

class _Tile extends StatelessWidget {
  const _Tile(this.label, this.value, this.icon, this.accent, {this.color});
  final String label, value;
  final IconData icon;
  final Accent accent;
  final Color? color;
  @override
  Widget build(BuildContext context) => Card(child: Padding(padding: const EdgeInsets.all(12), child: Column(crossAxisAlignment: CrossAxisAlignment.start,
      mainAxisAlignment: MainAxisAlignment.spaceBetween, children: [
        IconTile(icon, accent, size: 34),
        FittedBox(fit: BoxFit.scaleDown, child: Text(value, style: Theme.of(context).textTheme.titleLarge?.copyWith(color: color))),
        Text(label, style: TextStyle(color: context.c.text3, fontSize: 12, fontWeight: FontWeight.w600)),
      ])));
}

class _Action extends StatelessWidget {
  const _Action(this.label, this.icon, this.accent, this.onTap);
  final String label;
  final IconData icon;
  final Accent accent;
  final VoidCallback onTap;
  @override
  Widget build(BuildContext context) => Card(child: InkWell(borderRadius: BorderRadius.circular(16), onTap: onTap, child: Padding(padding: const EdgeInsets.all(12),
      child: Column(children: [IconTile(icon, accent, size: 38), const SizedBox(height: 6), Text(label, textAlign: TextAlign.center, style: const TextStyle(fontWeight: FontWeight.w700, fontSize: 13))]))));
}

/// Transfer notices waiting for the manager.
class NoticesScreen extends ConsumerStatefulWidget {
  const NoticesScreen({super.key});
  @override
  ConsumerState<NoticesScreen> createState() => _NoticesState();
}

class _NoticesState extends ConsumerState<NoticesScreen> {
  int _v = 0;
  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    final manager = ref.watch(sessionProvider).isManager;
    return Scaffold(
      appBar: AppBar(title: const Text('Havale bildirimleri')),
      body: Loader<List<dynamic>>(
        key: ValueKey(_v),
        load: () async => await api.get(api.p('/payment-notices'), query: {'status': 1}) as List,
        builder: (context, list, _) => list.isEmpty
            ? ListView(children: [EmptyView(icon: Icons.notifications_none_rounded, title: 'Bekleyen bildirim yok',
                text: 'Ödeme kodunu yazan sakinlerin havaleleri ekstreyle kendiliğinden eşleşir.', accent: Accent.notice(context))])
            : ListView(padding: const EdgeInsets.all(16), children: [
                for (final n in list.cast<Json>()) Card(child: Padding(padding: const EdgeInsets.all(14), child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                  Row(children: [
                    IconTile(Icons.account_balance_rounded, Accent.notice(context), size: 40), const SizedBox(width: 12),
                    Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                      Text('${n['blockName']} / ${n['unitNumber']}', style: const TextStyle(fontWeight: FontWeight.w800)),
                      Text('${n['senderName']} · ${date(n['transferDate'] as String)}', style: TextStyle(color: context.c.text3)),
                    ])),
                    Text(money(n['amountMinorUnits'] as int), style: Theme.of(context).textTheme.titleMedium),
                  ]),
                  if (n['note'] != null) Padding(padding: const EdgeInsets.only(top: 8), child: Text('“${n['note']}”')),
                  const SizedBox(height: 10),
                  Row(children: [
                    if (n['hasReceipt'] == true) TextButton.icon(onPressed: () => _receipt(n), icon: const Icon(Icons.description_outlined), label: const Text('Dekont')),
                    const Spacer(),
                    if (manager) ...[
                      OutlinedButton(onPressed: () => _reject(n), child: const Text('Reddet')), const SizedBox(width: 8),
                      FilledButton(onPressed: () => _approve(n), child: const Text('Onayla')),
                    ],
                  ]),
                ])))
              ]),
      ),
    );
  }

  Future<void> _receipt(Json n) {
    final api = ref.read(apiProvider);
    return shareFile(context, () => api.bytes(api.p('/payment-notices/${n['id']}/receipt')), 'dekont-${n['blockName']}-${n['unitNumber']}');
  }

  Future<void> _approve(Json n) async {
    final ok = await showDialog<bool>(context: context, builder: (c) => AlertDialog(
      title: const Text('Bildirim onaylansın mı?'),
      content: Text('${money(n['amountMinorUnits'] as int)} tahsilat olarak işlenir ve makbuz kesilir. Parayı hesapta gördüğünüzden emin olun.'),
      actions: [TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Vazgeç')), FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Onayla'))]));
    if (ok != true) return;
    final api = ref.read(apiProvider);
    try {
      final r = await api.post(api.p('/payment-notices/${n['id']}/approve')) as Json;
      if (mounted) { toast(context, 'Onaylandı. Makbuz ${r['receiptNumber']}.'); setState(() => _v++); }
    } on ApiError catch (e) { if (mounted) toast(context, e.message, error: true); }
  }

  Future<void> _reject(Json n) async {
    final reason = await askReason(context, 'Bildirim reddedilsin mi?', confirm: 'Reddet', danger: true);
    if (reason == null) return;
    final api = ref.read(apiProvider);
    try { await api.post(api.p('/payment-notices/${n['id']}/reject'), {'reason': reason}); if (mounted) { toast(context, 'Reddedildi.'); setState(() => _v++); } }
    on ApiError catch (e) { if (mounted) toast(context, e.message, error: true); }
  }
}

/// Record a cash or transfer payment for a unit.
class CollectScreen extends ConsumerStatefulWidget {
  const CollectScreen({super.key, this.unitId});
  /// 15.12.2026: opened from a flat's card, the payment form opens for that flat at once.
  final String? unitId;
  @override
  ConsumerState<CollectScreen> createState() => _CollectState();
}

class _CollectState extends ConsumerState<CollectScreen> {
  String _q = '';
  bool _opened = false;
  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Tahsilat')),
      body: Loader<List<dynamic>>(
        load: () => Future.wait([api.get(api.p('/reports/unit-balances')), api.get(api.p('/accounts'))]),
        builder: (context, d, reload) {
          final rows = (d[0] as List).cast<Json>()
              .where((a) => _q.isEmpty || '${a['blockName']} ${a['unitNumber']} ${a['primaryResidentName'] ?? ''}'.toLowerCase().contains(_q.toLowerCase())).toList()
            ..sort((a, b) => (b['balanceMinorUnits'] as int).compareTo(a['balanceMinorUnits'] as int));
          final accounts = (d[1] as List).cast<Json>().where((a) => a['isActive'] == true).toList();
          final preset = widget.unitId == null || _opened ? null : (d[0] as List).cast<Json>().where((a) => a['unitId'] == widget.unitId).firstOrNull;
          if (preset != null && ref.read(sessionProvider).isManager) {
            _opened = true;
            WidgetsBinding.instance.addPostFrameCallback((_) { if (mounted) _pay(preset, accounts, reload); });
          }
          return ListView(padding: const EdgeInsets.all(16), children: [
            TextField(decoration: const InputDecoration(prefixIcon: Icon(Icons.search), labelText: 'Daire ya da kişi ara'), onChanged: (v) => setState(() => _q = v)),
            const SizedBox(height: 10),
            Card(child: Column(children: [for (final a in rows) ListTile(
              title: Text('${a['blockName']} / ${a['unitNumber']}', style: const TextStyle(fontWeight: FontWeight.w700)),
              subtitle: Text(a['primaryResidentName'] as String? ?? 'Boş'),
              trailing: Text(money(a['balanceMinorUnits'] as int), style: TextStyle(fontSize: 15, fontWeight: FontWeight.w800, color: (a['maxOverdueDays'] as int) > 0 ? context.c.danger : null)),
              onTap: ref.read(sessionProvider).isManager ? () => _pay(a, accounts, reload) : () => context.push('/daire/${a['unitId']}'))])),
          ]);
        },
      ),
    );
  }

  Future<void> _pay(Json unit, List<Json> accounts, Future<void> Function() reload) async {
    final api = ref.read(apiProvider);
    final label = '${unit['blockName']} / ${unit['unitNumber']}';
    // 15.12.2026: the flat's open debts are listed; ticking some closes those first and fills the amount.
    Json unitAccount;
    try {
      unitAccount = await api.get(api.p('/units/${unit['unitId']}/account')) as Json;
    } on ApiError catch (e) { if (mounted) toast(context, e.message, error: true); return; }
    if (!mounted) return;
    final open = openChargesByDueDate(unitAccount);
    final full = quickCollectAmount(unitAccount);
    final picked = <String>{};
    final amount = TextEditingController(text: formatEditableAmount(full));
    var method = 1;
    String? account = defaultPaymentAccount(accounts)?['id'] as String?;
    final action = await showModalBottomSheet<String>(context: context, isScrollControlled: true, builder: (c) => StatefulBuilder(builder: (c, set) => Padding(
      padding: EdgeInsets.fromLTRB(20, 20, 20, MediaQuery.of(c).viewInsets.bottom + 20),
      child: SingleChildScrollView(child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('Tahsilat · $label', style: Theme.of(c).textTheme.titleLarge), const SizedBox(height: 12),
        if (open.isNotEmpty) ...[
          Text('Kapatılacak borçlar (isteğe bağlı)', style: TextStyle(color: c.c.text3, fontWeight: FontWeight.w700, fontSize: 13)),
          ConstrainedBox(constraints: const BoxConstraints(maxHeight: 240), child: ListView(shrinkWrap: true, children: [
            for (final ch in open) CheckboxListTile(
              dense: true, contentPadding: EdgeInsets.zero, controlAffinity: ListTileControlAffinity.leading,
              value: picked.contains(ch['id']),
              onChanged: (v) => set(() {
                v == true ? picked.add(ch['id'] as String) : picked.remove(ch['id']);
                amount.text = formatEditableAmount(selectedChargeSummary(open, picked, fallbackOpenMinorUnits: full).amountMinorUnits);
              }),
              title: Row(children: [
                Expanded(child: Text(ch['description'] as String? ?? '', maxLines: 1, overflow: TextOverflow.ellipsis, style: const TextStyle(fontWeight: FontWeight.w600))),
                const SizedBox(width: 8),
                Text(money(ch['remainingMinorUnits'] as int), style: const TextStyle(fontWeight: FontWeight.w800)),
              ]),
              subtitle: Text('Son ödeme ${date(ch['dueDate'] as String)}',
                  style: TextStyle(color: daysUntil(ch['dueDate'] as String) < 0 ? c.c.danger : c.c.text3)),
            ),
          ])),
          Text(picked.isEmpty ? 'Hiçbiri seçilmezse en eski borçtan başlayarak kapanır.' : 'Seçilen ${picked.length} borç önce kapanır; fazlası avans olur.',
              style: TextStyle(color: c.c.text3, fontSize: 12)),
          const SizedBox(height: 12),
        ],
        SegmentedButton<int>(segments: const [ButtonSegment(value: 1, label: Text('Nakit')), ButtonSegment(value: 2, label: Text('Havale/EFT'))],
            selected: {method}, onSelectionChanged: (v) => set(() => method = v.first)),
        const SizedBox(height: 10),
        TextField(controller: amount, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'Tutar (₺)')),
        const SizedBox(height: 10),
        DropdownButtonFormField<String>(initialValue: account, decoration: const InputDecoration(labelText: 'Hesap'),
            items: [for (final a in accounts) DropdownMenuItem(value: a['id'] as String, child: Text(a['name'] as String, overflow: TextOverflow.ellipsis))],
            isExpanded: true, onChanged: (v) => account = v),
        const SizedBox(height: 14),
        FilledButton(onPressed: () => Navigator.pop(c, 'save'), child: const Text('Kaydet')),
        if (full > 0) ...[
          const SizedBox(height: 6),
          OutlinedButton.icon(onPressed: () => Navigator.pop(c, 'quick'), icon: const Icon(Icons.done_all_rounded),
              label: Text('Tamamını tahsil et (${money(full)}, havale)')),
        ],
      ])))));
    if (action == 'quick') {
      if (mounted && await quickCollect(context, ref, unitId: unit['unitId'] as String, label: label)) await reload();
      return;
    }
    final minor = parseMoney(amount.text);
    if (action != 'save' || minor == null || minor == 0 || account == null) return;
    final chargeIds = selectedChargeSummary(open, picked, fallbackOpenMinorUnits: full).chargeIds;
    try {
      final r = await api.post(api.p('/payments'), {'unitId': unit['unitId'], 'financialAccountId': account, 'paymentMethod': method, 'amountMinorUnits': minor,
        'paymentDate': todayIso(), 'description': null, 'chargeIds': ?chargeIds}) as Json;
      await reload();
      if (!mounted) return;
      // 15.12.2026: the receipt goes to the payer straight away (WhatsApp, e-posta…).
      await showDialog(context: context, builder: (c) => AlertDialog(
        icon: Icon(Icons.check_circle_rounded, color: c.c.success, size: 40),
        title: const Text('Tahsilat kaydedildi'),
        content: Text('${unit['blockName']} / ${unit['unitNumber']} · ${money(minor)}\nMakbuz ${r['receiptNumber']}'),
        actions: [
          TextButton(onPressed: () => Navigator.pop(c), child: const Text('Kapat')),
          // 15.12.2026: a transfer's bank receipt (photo or PDF) goes with the payment; the resident sees it too.
          if (method == 2) TextButton.icon(icon: const Icon(Icons.attach_file_rounded), label: const Text('Dekont ekle'),
              onPressed: () => attachPaymentReceipt(c, ref, r['ledgerEntryId'] as String)),
          FilledButton.icon(icon: const Icon(Icons.ios_share_rounded), label: const Text('Makbuzu paylaş'),
              onPressed: () => shareFile(c, () => api.bytes(api.p('/ledger/${r['ledgerEntryId']}/receipt/pdf')), 'makbuz-${r['receiptNumber']}.pdf')),
        ]));
    } on ApiError catch (e) { if (mounted) toast(context, e.message, error: true); }
  }
}

class BroadcastScreen extends ConsumerStatefulWidget {
  const BroadcastScreen({super.key});
  @override
  ConsumerState<BroadcastScreen> createState() => _BroadcastState();
}

class _BroadcastState extends ConsumerState<BroadcastScreen> {
  final _title = TextEditingController(), _body = TextEditingController();
  int _target = 1;
  bool _email = false, _announce = true, _busy = false, _sms = false;
  Json? _preview;

  @override
  void initState() { super.initState(); _loadPreview(); }

  Future<void> _loadPreview() async {
    final api = ref.read(apiProvider);
    try {
      final p = await api.post(api.p('/broadcasts/preview'), {'target': _target, 'targetIds': null}) as Json;
      if (mounted) setState(() { _preview = p; if (p['smsAllowed'] != true) _sms = false; });
    } catch (_) {}
  }

  bool get _smsShort => _sms && _preview != null && (_preview!['smsRecipientCount'] as int) > (_preview!['smsRemaining'] as int);
  static const _targets = {1: 'Herkes', 6: 'Kiracılar', 5: 'Kat malikleri', 4: 'Borcu gecikenler', 7: 'Personel'};

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Mesaj gönder')),
        body: ListView(padding: const EdgeInsets.all(16), children: [
          Wrap(spacing: 8, runSpacing: 8, children: [for (final e in _targets.entries)
            ChoiceChip(label: Text(e.value), selected: _target == e.key, onSelected: (_) { setState(() => _target = e.key); _loadPreview(); })]),
          if (_preview != null) Padding(padding: const EdgeInsets.only(top: 10), child: Text('${_preview!['recipientCount']} kişiye gidecek',
              style: TextStyle(color: context.c.text3, fontWeight: FontWeight.w600))),
          const SizedBox(height: 14),
          TextField(controller: _title, maxLength: 160, decoration: const InputDecoration(labelText: 'Başlık')),
          TextField(controller: _body, maxLines: 5, maxLength: 2000, decoration: const InputDecoration(labelText: 'Mesaj')),
          SwitchListTile(value: _email, onChanged: (v) => setState(() => _email = v), title: const Text('E-posta da gönder'), contentPadding: EdgeInsets.zero),
          if (_preview?['smsAllowed'] == true) ...[
            SwitchListTile(value: _sms, onChanged: (v) => setState(() => _sms = v), title: const Text('SMS de gönder'), contentPadding: EdgeInsets.zero,
                subtitle: Text('${_preview!['smsRecipientCount']} kişiye SMS · bu ay ${_preview!['smsRemaining']} hakkınız var')),
            if (_smsShort) Card(color: context.c.dangerSoft, child: const Padding(padding: EdgeInsets.all(12),
                child: Text('SMS hakkı yetmiyor: hedefi daraltın ya da SMS\'siz gönderin.'))),
          ],
          SwitchListTile(value: _announce, onChanged: (v) => setState(() => _announce = v), title: const Text('Duyurulara ekle'), contentPadding: EdgeInsets.zero),
          const SizedBox(height: 8),
          FilledButton.icon(onPressed: _busy || _smsShort ? null : _send, icon: const Icon(Icons.send_rounded), label: const Text('Gönder')),
        ]),
      );

  Future<void> _send() async {
    if (_title.text.trim().isEmpty || _body.text.trim().isEmpty) { toast(context, 'Başlık ve mesaj yazın.', error: true); return; }
    setState(() => _busy = true);
    final api = ref.read(apiProvider);
    try {
      final r = await api.post(api.p('/broadcasts'), {'target': _target, 'targetIds': null, 'title': _title.text.trim(), 'body': _body.text.trim(), 'push': true,
        'email': _email, 'sms': _sms, 'alsoAnnouncement': _announce, 'scheduledAtUtc': null}) as Json;
      if (mounted) { toast(context, '${r['recipientCount']} kişiye gönderildi.'); context.pop(); }
    } on ApiError catch (e) {
      if (mounted) { setState(() => _busy = false); toast(context, e.message, error: true); }
    }
  }
}

/// 15.12.2026: the manager attaches a bank receipt (photo or PDF) to a payment; one per payment, a new one replaces it.
Future<void> attachPaymentReceipt(BuildContext context, WidgetRef ref, String ledgerEntryId) async {
  final doc = await pickDocument(context, title: 'Dekont ekle');
  if (doc == null) return;
  final api = ref.read(apiProvider);
  try {
    await api.upload(api.p('/payments/$ledgerEntryId/receipt-file'), 'file', doc.bytes, doc.name);
    if (context.mounted) toast(context, 'Dekont eklendi.');
  } on ApiError catch (e) {
    if (context.mounted) toast(context, e.message, error: true);
  }
}
