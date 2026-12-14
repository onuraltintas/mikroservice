import 'package:flutter/material.dart';
import 'package:flutter_animate/flutter_animate.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:share_plus/share_plus.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/format.dart';
import '../../core/session.dart';
import '../../ui/kit.dart';
import '../../ui/widgets.dart';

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
        final debtors = (d[1] as List).cast<Json>().where((a) => (a['balanceMinorUnits'] as int) > 0 && (a['maxOverdueDays'] as int) > 0).toList()
          ..sort((a, b) => (b['maxOverdueDays'] as int).compareTo(a['maxOverdueDays'] as int));
        final pending = (d[2] as List).length;
        return ListView(padding: const EdgeInsets.all(16), children: [
          GridView.count(
            crossAxisCount: MediaQuery.of(context).size.width > 600 ? 4 : 2, shrinkWrap: true, physics: const NeverScrollableScrollPhysics(),
            mainAxisSpacing: 10, crossAxisSpacing: 10, childAspectRatio: 1.55,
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
          if (debtors.isNotEmpty) Section(title: 'En çok geciken daireler', child: Card(child: Column(children: [
            for (final a in debtors.take(6)) ListTile(
              leading: IconTile(Icons.home_rounded, Accent.ticket(context), size: 38),
              title: Text('${a['blockName']} / ${a['unitNumber']}', style: const TextStyle(fontWeight: FontWeight.w700)),
              subtitle: Text('${a['primaryResidentName'] ?? 'Boş'} · ${a['maxOverdueDays']} gün'),
              trailing: Text(money(a['balanceMinorUnits'] as int), style: TextStyle(fontSize: 15, fontWeight: FontWeight.w800, color: context.c.danger)))]))),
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

  Future<void> _receipt(Json n) async {
    final api = ref.read(apiProvider);
    try {
      final b = await api.bytes(api.p('/payment-notices/${n['id']}/receipt'));
      await Share.shareXFiles([XFile.fromData(b, name: 'dekont-${n['unitNumber']}')]);
    } on ApiError catch (e) { if (mounted) toast(context, e.message, error: true); }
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
    final amount = TextEditingController(text: ((unit['balanceMinorUnits'] as int) / 100).toStringAsFixed(2).replaceAll('.', ','));
    var method = 1;
    String? account = accounts.firstOrNull?['id'] as String?;
    final ok = await showModalBottomSheet<bool>(context: context, isScrollControlled: true, builder: (c) => StatefulBuilder(builder: (c, set) => Padding(
      padding: EdgeInsets.fromLTRB(20, 20, 20, MediaQuery.of(c).viewInsets.bottom + 20),
      child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('Tahsilat · ${unit['blockName']} / ${unit['unitNumber']}', style: Theme.of(c).textTheme.titleLarge), const SizedBox(height: 12),
        SegmentedButton<int>(segments: const [ButtonSegment(value: 1, label: Text('Nakit')), ButtonSegment(value: 2, label: Text('Havale/EFT'))],
            selected: {method}, onSelectionChanged: (v) => set(() => method = v.first)),
        const SizedBox(height: 10),
        TextField(controller: amount, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'Tutar (₺)')),
        const SizedBox(height: 10),
        DropdownButtonFormField<String>(initialValue: account, decoration: const InputDecoration(labelText: 'Hesap'),
            items: [for (final a in accounts) DropdownMenuItem(value: a['id'] as String, child: Text(a['name'] as String))], onChanged: (v) => account = v),
        const SizedBox(height: 14),
        FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Kaydet')),
      ]))));
    final minor = parseMoney(amount.text);
    if (ok != true || minor == null || minor == 0 || account == null) return;
    final api = ref.read(apiProvider);
    try {
      final r = await api.post(api.p('/payments'), {'unitId': unit['unitId'], 'financialAccountId': account, 'paymentMethod': method, 'amountMinorUnits': minor,
        'paymentDate': todayIso(), 'description': null}) as Json;
      await reload();
      if (!mounted) return;
      // 15.12.2026: the receipt goes to the payer straight away (WhatsApp, e-posta…).
      await showDialog(context: context, builder: (c) => AlertDialog(
        icon: Icon(Icons.check_circle_rounded, color: c.c.success, size: 40),
        title: const Text('Tahsilat kaydedildi'),
        content: Text('${unit['blockName']} / ${unit['unitNumber']} · ${money(minor)}\nMakbuz ${r['receiptNumber']}'),
        actions: [
          TextButton(onPressed: () => Navigator.pop(c), child: const Text('Kapat')),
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

/// Income/expense summary and the audit report PDF (shared to the phone's apps).
class ReportsScreen extends ConsumerWidget {
  const ReportsScreen({super.key});
  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final api = ref.read(apiProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Raporlar')),
      body: Loader<Json>(
        load: () async => await api.get(api.p('/reports/income-expense')) as Json,
        builder: (context, r, _) => ListView(padding: const EdgeInsets.all(16), children: [
          Text('Bu yıl (${date(r['from'] as String)} – ${date(r['to'] as String)})', style: TextStyle(color: context.c.text3)),
          const SizedBox(height: 10),
          StatCard(label: 'Tahakkuk', value: money(r['totalAccruedMinorUnits'] as int), icon: Icons.receipt_long_rounded, accent: Accent.finance(context)),
          const SizedBox(height: 8),
          StatCard(label: 'Tahsilat', value: money(r['totalCollectedMinorUnits'] as int), icon: Icons.volunteer_activism_rounded, accent: Accent.payment(context), valueColor: context.c.success),
          const SizedBox(height: 8),
          StatCard(label: 'Gider', value: money(r['totalExpenseMinorUnits'] as int), icon: Icons.payments_outlined, accent: Accent.ticket(context), valueColor: context.c.danger),
          Section(title: 'Hesaplar', child: Card(child: Column(children: [for (final a in (r['accounts'] as List).cast<Json>()) ListTile(
            title: Text(a['name'] as String), subtitle: Text('Giriş ${money(a['inMinorUnits'] as int)} · Çıkış ${money(a['outMinorUnits'] as int)}'),
            trailing: Text(money(a['closingMinorUnits'] as int), style: const TextStyle(fontSize: 15, fontWeight: FontWeight.w800)))]))),
          const SizedBox(height: 16),
          FilledButton.icon(
            onPressed: () async {
              try {
                final b = await api.bytes(api.p('/reports/audit/pdf'));
                await Share.shareXFiles([XFile.fromData(b, name: 'denetim-raporu.pdf', mimeType: 'application/pdf')], fileNameOverrides: ['denetim-raporu.pdf']);
              } on ApiError catch (e) { if (context.mounted) toast(context, e.message, error: true); }
            },
            icon: const Icon(Icons.picture_as_pdf_rounded), label: const Text('Denetim raporu (PDF)')),
        ]),
      ),
    );
  }
}
