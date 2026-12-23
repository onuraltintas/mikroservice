import 'package:flutter/material.dart';
import 'package:flutter_animate/flutter_animate.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:image_picker/image_picker.dart';
import 'package:share_plus/share_plus.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/format.dart';
import '../../core/reminders.dart';
import '../../core/session.dart';
import '../../ui/kit.dart';
import '../../ui/widgets.dart';
import '../payments/bank_share.dart';
import 'ticket_screens.dart';

bool _open(Json c) => c['status'] == 1 || c['status'] == 2;

/// Resident home: what is due, pay buttons, latest announcements.
class ResidentHome extends ConsumerWidget {
  const ResidentHome({super.key});
  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final api = ref.read(apiProvider);
    return Loader<List<dynamic>>(
      refreshOnReturn: true,
      load: () => Future.wait([api.get(api.p('/me/charges')), api.get(api.p('/announcements')),
        api.get(api.p('/shared-invoices')).catchError((_) => <dynamic>[])]),
      builder: (context, data, reload) {
        final accounts = (data[0] as List).cast<Json>();
        final open = accounts.fold<int>(0, (s, a) => s + (a['openMinorUnits'] as int));
        final overdue = accounts.fold<int>(0, (s, a) => s + (a['overdueMinorUnits'] as int));
        final charges = accounts.expand((a) => (a['charges'] as List).cast<Json>()).where(_open).toList()
          ..sort((a, b) => (a['dueDate'] as String).compareTo(b['dueDate'] as String));
        final ann = (data[1] as List).cast<Json>();
        final bills = (data[2] as List).cast<Json>();
        final site = ref.read(sessionProvider).site;
        if (site != null) DueReminders.sync(propertyId: site.id, siteName: site.name, openCharges: charges);
        return ListView(padding: const EdgeInsets.all(16), children: [
          Container(
            padding: const EdgeInsets.all(20),
            decoration: BoxDecoration(borderRadius: BorderRadius.circular(22),
                // 15.12.2026: in dark mode a deep teal card (a bright one glares at night); text stays white on both.
                gradient: LinearGradient(colors: Theme.of(context).brightness == Brightness.dark ? const [Color(0xFF115E59), Color(0xFF134E4A)] : [context.c.brand, context.c.brandStrong],
                    begin: Alignment.topLeft, end: Alignment.bottomRight)),
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text('Ödenecek toplam', style: TextStyle(color: Colors.white.withValues(alpha: .85), fontWeight: FontWeight.w600)),
              Text(money(open), style: Theme.of(context).textTheme.headlineMedium?.copyWith(color: Colors.white)),
              const SizedBox(height: 4),
              Text(overdue > 0 ? '${money(overdue)} gecikmiş' : charges.isEmpty ? 'Açık borcunuz yok. Teşekkürler!' : 'Son ödeme: ${date(charges.first['dueDate'] as String)}',
                  style: const TextStyle(color: Colors.white, fontWeight: FontWeight.w600)),
              const SizedBox(height: 14),
              FilledButton.icon(
                style: FilledButton.styleFrom(backgroundColor: Colors.white, foregroundColor: const Color(0xFF115E59)),
                onPressed: () => context.go('/odemeler'), icon: const Icon(Icons.payments_rounded), label: const Text('Öde')),
            ]),
          ).animate().fadeIn().slideY(begin: .08),
          // 15.12.2026: the gate and bookings, one tap from home.
          Padding(padding: const EdgeInsets.only(top: 14), child: Row(children: [
            for (final (label, icon, path) in const [('Ziyaretçi', Icons.badge_rounded, '/ziyaretciler'), ('Kargolarım', Icons.inventory_2_rounded, '/kargolar'),
              ('Rezervasyon', Icons.event_available_rounded, '/rezervasyonlar')])
              Expanded(child: Padding(padding: const EdgeInsets.symmetric(horizontal: 4), child: Card(child: InkWell(
                borderRadius: BorderRadius.circular(16), onTap: () => context.push(path),
                child: Padding(padding: const EdgeInsets.symmetric(vertical: 12), child: Column(children: [
                  Icon(icon, color: context.c.brand), const SizedBox(height: 4),
                  Text(label, style: const TextStyle(fontWeight: FontWeight.w700, fontSize: 13)),
                ])))))),
          ])),
          if (charges.isNotEmpty) Section(title: 'Açık borçlar', child: Card(child: Column(children: [for (final c in charges.take(4)) _ChargeTile(c)]))),
          // 15.12.2026: only when the manager has shared bills (fuel, electricity, water…).
          if (bills.isNotEmpty) Padding(padding: const EdgeInsets.only(top: 12), child: Card(child: ListTile(
            leading: IconTile(Icons.receipt_long_rounded, Accent.finance(context), size: 40),
            title: const Text('Site faturaları', style: TextStyle(fontWeight: FontWeight.w700)),
            subtitle: Text('${bills.first['title']}${bills.length > 1 ? ' ve ${bills.length - 1} fatura daha' : ''}'),
            trailing: const Icon(Icons.chevron_right_rounded),
            onTap: () => context.push('/faturalar')))),
          Section(
            title: 'Duyurular',
            action: TextButton(onPressed: () => context.push('/duyurular'), child: const Text('Tümü')),
            child: ann.isEmpty ? Card(child: EmptyView(icon: Icons.campaign_rounded, title: 'Henüz duyuru yok', accent: Accent.announce(context)))
                : Card(child: Column(children: [for (final a in ann.take(3)) ListTile(
                    leading: IconTile(Icons.campaign_rounded, Accent.announce(context), size: 38),
                    title: Text(a['title'] as String, style: const TextStyle(fontWeight: FontWeight.w700)),
                    subtitle: Text(a['content'] as String, maxLines: 2, overflow: TextOverflow.ellipsis))])),
          ),
        ]);
      },
    );
  }
}

class _ChargeTile extends StatelessWidget {
  const _ChargeTile(this.c, {this.selected, this.onChanged});
  final Json c;
  final bool? selected;
  final ValueChanged<bool?>? onChanged;
  @override
  Widget build(BuildContext context) {
    final late = -daysUntil(c['dueDate'] as String);
    return ListTile(
      leading: selected == null ? Container(width: 10, height: 10, decoration: BoxDecoration(shape: BoxShape.circle, color: Color(int.parse('FF${(c['chargeTypeColor'] as String).substring(1)}', radix: 16))))
          : Checkbox(value: selected, onChanged: onChanged),
      title: Text(c['description'] as String, style: const TextStyle(fontWeight: FontWeight.w600)),
      subtitle: Text('${c['blockName']} / ${c['unitNumber']} · son ödeme ${date(c['dueDate'] as String)}${late > 0 ? ' · $late gün gecikti' : ''}',
          style: TextStyle(color: late > 0 ? context.c.danger : context.c.text3)),
      trailing: Text(money(c['remainingMinorUnits'] as int), style: TextStyle(fontSize: 15, fontWeight: FontWeight.w800, color: late > 0 ? context.c.danger : null)),
      onTap: onChanged == null ? null : () => onChanged!(!(selected ?? false)),
    );
  }
}

/// Pay by card (the site's own iyzico/PayTR page in the browser) or send a bank-transfer notice.
class PaymentsScreen extends ConsumerStatefulWidget {
  const PaymentsScreen({super.key});
  @override
  ConsumerState<PaymentsScreen> createState() => _PaymentsState();
}

class _PaymentsState extends ConsumerState<PaymentsScreen> {
  final _selected = <String>{};
  bool _init = false;

  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    return DefaultTabController(
      length: 3,
      child: Scaffold(
        appBar: AppBar(title: const Text('Ödemelerim'), bottom: const TabBar(tabs: [Tab(text: 'Borçlarım'), Tab(text: 'Havale ile öde'), Tab(text: 'Geçmiş')])),
        body: Loader<List<dynamic>>(
          load: () => Future.wait([api.get(api.p('/me/charges')), api.get(api.p('/payment-info')), api.get(api.p('/payment-notices'))]),
          builder: (context, data, reload) {
            final accounts = (data[0] as List).cast<Json>();
            final info = data[1] as Json;
            final notices = (data[2] as List).cast<Json>();
            final open = accounts.expand((a) => (a['charges'] as List).cast<Json>()).where(_open).toList()
              ..sort((a, b) => (a['dueDate'] as String).compareTo(b['dueDate'] as String));
            if (!_init) { _init = true; _selected.addAll(open.where((c) => daysUntil(c['dueDate'] as String) <= 10).map((c) => c['id'] as String)); }
            final chosen = open.where((c) => _selected.contains(c['id'])).toList();
            final total = chosen.fold<int>(0, (s, c) => s + (c['remainingMinorUnits'] as int));
            final units = chosen.map((c) => c['unitId']).toSet();
            return TabBarView(children: [
              ListView(padding: const EdgeInsets.all(16), children: [
                if (open.isEmpty) Card(child: EmptyView(icon: Icons.check_circle_rounded, title: 'Açık borcunuz yok', text: 'Yeni borç eklendiğinde bildirim gelir.'))
                else ...[
                  Card(child: Column(children: [for (final c in open) _ChargeTile(c, selected: _selected.contains(c['id']),
                      onChanged: (v) => setState(() => v == true ? _selected.add(c['id'] as String) : _selected.remove(c['id'])))])),
                  const SizedBox(height: 16),
                  Card(child: Padding(padding: const EdgeInsets.all(16), child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                    Text('Seçilen ${chosen.length} borç', style: TextStyle(color: context.c.text3)),
                    Text(money(total), style: Theme.of(context).textTheme.headlineSmall),
                    const SizedBox(height: 12),
                    if (info['cardPaymentEnabled'] == true)
                      FilledButton.icon(
                        onPressed: chosen.isEmpty || units.length > 1 ? null : () => _payCard(chosen),
                        icon: const Icon(Icons.credit_card_rounded), label: Text(units.length > 1 ? 'Tek dairenin borçlarını seçin' : 'Kartla öde')),
                    const SizedBox(height: 8),
                    OutlinedButton.icon(onPressed: () => DefaultTabController.of(context).animateTo(1), icon: const Icon(Icons.account_balance_rounded), label: const Text('Havale ile öde')),
                  ]))),
                ],
              ]),
              _TransferTab(info: info, notices: notices, suggested: total, chargeIds: chosen.map((c) => c['id'] as String).toList(), onSent: reload),
              const PaymentHistory(),
            ]);
          },
        ),
      ),
    );
  }

  Future<void> _payCard(List<Json> chosen) async {
    final api = ref.read(apiProvider);
    try {
      final r = await api.post(api.p('/payments/card/start'), {'unitId': chosen.first['unitId'], 'chargeIds': chosen.map((c) => c['id']).toList()}) as Json;
      if ((r['commissionMinorUnits'] as int) > 0 && mounted) toast(context, 'Kart komisyonu ${money(r['commissionMinorUnits'] as int)} eklendi.');
      await launchUrl(Uri.parse(r['checkoutUrl'] as String), mode: LaunchMode.inAppBrowserView);
      if (mounted) context.push('/odeme-sonuc?odeme=${r['intentId']}');
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }
}

class _TransferTab extends ConsumerStatefulWidget {
  const _TransferTab({required this.info, required this.notices, required this.suggested, required this.chargeIds, required this.onSent});
  final Json info;
  final List<Json> notices;
  final int suggested;
  final List<String> chargeIds;
  final Future<void> Function() onSent;
  @override
  ConsumerState<_TransferTab> createState() => _TransferTabState();
}

class _TransferTabState extends ConsumerState<_TransferTab> {
  late final _amount = TextEditingController(text: widget.suggested > 0 ? (widget.suggested / 100).toStringAsFixed(2).replaceAll('.', ',') : '');
  late final _sender = TextEditingController(text: ref.read(sessionProvider).profile?['fullName'] as String? ?? '');
  String? _unit, _account;
  PickedDocument? _receipt;
  bool _busy = false;

  @override
  Widget build(BuildContext context) {
    final accounts = (widget.info['accounts'] as List).cast<Json>();
    final units = (widget.info['units'] as List).cast<Json>();
    _unit ??= units.firstOrNull?['unitId'] as String?;
    _account ??= accounts.firstOrNull?['id'] as String?;
    return ListView(padding: const EdgeInsets.all(16), children: [
      for (final a in accounts) Card(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        ListTile(
          leading: IconTile(Icons.account_balance_rounded, Accent.payment(context)),
          title: Text((a['bankName'] ?? a['name']) as String, style: const TextStyle(fontWeight: FontWeight.w700)),
          subtitle: SelectableText('${groupIban(a['iban'] as String)}\n${a['accountHolderName'] ?? ''}'),
          isThreeLine: true),
        // 21.12.2026: one tap to copy the IBAN or send the details to whoever pays.
        Padding(padding: const EdgeInsets.fromLTRB(8, 0, 8, 8), child: Wrap(spacing: 4, children: [
          TextButton.icon(onPressed: () => copyText(context, (a['iban'] as String).replaceAll(' ', ''), 'IBAN kopyalandı.'),
              icon: const Icon(Icons.copy_rounded, size: 18), label: const Text('IBAN\'ı kopyala')),
          TextButton.icon(onPressed: () => Share.share(bankShareText(siteName: ref.read(sessionProvider).site?.name ?? 'Site', accounts: [a],
                  unitLabel: units.length == 1 ? '${units.first['blockName']} / ${units.first['unitNumber']}' : null,
                  reference: units.length == 1 ? units.first['paymentReference'] as String : null)),
              icon: const Icon(Icons.share_rounded, size: 18), label: const Text('Paylaş')),
        ])),
      ])),
      if (accounts.isEmpty) Card(child: EmptyView(icon: Icons.account_balance_rounded, title: 'Hesap eklenmemiş', text: 'Site yönetimi henüz sakinlere açık bir hesap eklemedi.')),
      for (final u in units) Padding(padding: const EdgeInsets.only(top: 8), child: Card(color: context.c.brandTint, child: ListTile(
        title: Text('${u['blockName']} / ${u['unitNumber']} için açıklamaya yazın'),
        subtitle: SelectableText(u['paymentReference'] as String, style: TextStyle(fontWeight: FontWeight.w900, fontSize: 18, color: context.c.brandStrong, letterSpacing: 1.5)),
        trailing: IconButton(tooltip: 'Kodu kopyala', icon: const Icon(Icons.copy_rounded),
            onPressed: () => copyText(context, u['paymentReference'] as String, 'Kod kopyalandı.'))))),
      if (accounts.isNotEmpty) ...[
      Padding(padding: const EdgeInsets.symmetric(vertical: 10), child: Text('Kodu yazarsanız ödemeniz banka ekstresinden kendiliğinden eşleşir. Yazmadıysanız bildirim gönderin:',
          style: TextStyle(color: context.c.text3))),
      if (units.length > 1) DropdownButtonFormField<String>(initialValue: _unit, decoration: const InputDecoration(labelText: 'Daire'),
          items: [for (final u in units) DropdownMenuItem(value: u['unitId'] as String, child: Text('${u['blockName']} / ${u['unitNumber']}'))], onChanged: (v) => _unit = v),
      const SizedBox(height: 10),
      TextField(controller: _amount, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'Tutar (₺)')),
      const SizedBox(height: 10),
      TextField(controller: _sender, decoration: const InputDecoration(labelText: 'Gönderen adı')),
      const SizedBox(height: 10),
      OutlinedButton.icon(onPressed: () async { final f = await pickDocument(context, title: 'Dekont ekle'); if (f != null) setState(() => _receipt = f); },
          icon: Icon(_receipt == null ? Icons.attach_file_rounded : (_receipt!.isPdf ? Icons.picture_as_pdf_rounded : Icons.image_rounded)),
          label: Text(_receipt == null ? 'Dekont ekle: fotoğraf ya da PDF (isteğe bağlı)' : 'Dekont: ${_receipt!.name}')),
      const SizedBox(height: 10),
      FilledButton.icon(onPressed: _busy || _unit == null || _account == null ? null : _send, icon: const Icon(Icons.send_rounded), label: const Text('Bildirimi gönder')),
      ],
      if (widget.notices.isNotEmpty) Section(title: 'Gönderdiğim bildirimler', child: Card(child: Column(children: [
        for (final n in widget.notices) ListTile(
          title: Text('${money(n['amountMinorUnits'] as int)} · ${date(n['transferDate'] as String)}'),
          subtitle: Text(n['status'] == 3 ? 'Onaylanmadı: ${n['rejectionReason'] ?? ''}' : n['status'] == 2 ? 'Onaylandı · ${n['receiptNumber'] ?? ''}' : 'Onay bekliyor'),
          trailing: Icon(n['status'] == 2 ? Icons.check_circle : n['status'] == 3 ? Icons.cancel : Icons.hourglass_top,
              color: n['status'] == 2 ? context.c.success : n['status'] == 3 ? context.c.danger : context.c.warning))]))),
    ]);
  }

  Future<void> _send() async {
    final amount = parseMoney(_amount.text);
    if (amount == null || amount == 0) { toast(context, 'Tutarı yazın.', error: true); return; }
    setState(() => _busy = true);
    final api = ref.read(apiProvider);
    try {
      final n = await api.post(api.p('/payment-notices'), {'unitId': _unit, 'financialAccountId': _account, 'amountMinorUnits': amount, 'transferDate': todayIso(),
        'senderName': _sender.text.trim(), 'chargeIds': widget.chargeIds.isEmpty ? null : widget.chargeIds}) as Json;
      if (_receipt != null) await api.upload(api.p('/payment-notices/${n['id']}/receipt'), 'file', _receipt!.bytes, _receipt!.name);
      if (mounted) toast(context, 'Bildiriminiz yönetime iletildi.');
      await widget.onSent();
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
    if (mounted) setState(() => _busy = false);
  }
}

const _methods = {1: 'Elden', 2: 'Havale', 3: 'Havale (ekstre)', 4: 'Kart'};

/// 15.12.2026: what the resident paid, newest first, with what each payment covered and its receipt to share.
class PaymentHistory extends ConsumerWidget {
  const PaymentHistory({super.key});
  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final api = ref.read(apiProvider);
    return Loader<List<dynamic>>(
      load: () async => await api.get(api.p('/me/payments')) as List,
      builder: (context, list, _) {
        final payments = list.cast<Json>();
        if (payments.isEmpty) {
          return ListView(children: [EmptyView(icon: Icons.receipt_long_rounded, title: 'Henüz ödeme yok', text: 'Ödemeleriniz ve makbuzları burada görünür.', accent: Accent.payment(context))]);
        }
        final year = DateTime.now().year.toString();
        final thisYear = payments.where((p) => (p['date'] as String).startsWith(year) && p['reversed'] != true)
            .fold<int>(0, (s, p) => s + (p['amountMinorUnits'] as int));
        return ListView(padding: const EdgeInsets.all(16), children: [
          Card(child: ListTile(leading: IconTile(Icons.savings_rounded, Accent.finance(context)),
              title: Text('$year yılında ödenen'), trailing: MoneyText(money(thisYear), size: 17))),
          const SizedBox(height: 8),
          for (final p in payments) Card(child: ExpansionTile(
            shape: const Border(), collapsedShape: const Border(),
            leading: IconTile(p['method'] == 4 ? Icons.credit_card_rounded : p['method'] == 1 ? Icons.payments_rounded : Icons.account_balance_rounded,
                Accent.payment(context), size: 40),
            title: Row(children: [
              Expanded(child: Text(date(p['date'] as String), style: const TextStyle(fontWeight: FontWeight.w700))),
              MoneyText(money(p['amountMinorUnits'] as int)),
            ]),
            subtitle: Text([_methods[p['method']] ?? 'Ödeme', p['unit'], if (p['receiptNumber'] != null) 'Makbuz ${p['receiptNumber']}',
                if (p['reversed'] == true) 'İptal edildi'].join(' · '),
                style: TextStyle(color: p['reversed'] == true ? context.c.danger : context.c.text3)),
            childrenPadding: const EdgeInsets.fromLTRB(16, 0, 16, 12),
            children: [
              for (final l in (p['lines'] as List).cast<Json>()) Padding(padding: const EdgeInsets.symmetric(vertical: 3), child: Row(children: [
                Expanded(child: Text('${l['description']} · ${period(l['period'] as String)}', style: TextStyle(color: context.c.text2))),
                MoneyText(money(l['amountMinorUnits'] as int), size: 14, weight: FontWeight.w600),
              ])),
              Wrap(alignment: WrapAlignment.end, spacing: 4, children: [
                if (p['hasReceiptFile'] == true) TextButton.icon(
                  onPressed: () => shareFile(context, () => api.bytes(api.p('/me/payments/${p['id']}/receipt-file')), 'dekont-${p['date']}'),
                  icon: const Icon(Icons.description_rounded), label: const Text('Dekont')),
                if (p['receiptNumber'] != null && p['reversed'] != true) TextButton.icon(
                  onPressed: () => shareFile(context, () => api.bytes(api.p('/me/payments/${p['id']}/receipt/pdf')), 'makbuz-${p['receiptNumber']}.pdf'),
                  icon: const Icon(Icons.ios_share_rounded), label: const Text('Makbuzu paylaş')),
              ]),
            ],
          )),
        ]);
      },
    );
  }
}

class PaymentResultScreen extends ConsumerStatefulWidget {
  const PaymentResultScreen({super.key, required this.intentId});
  final String intentId;
  @override
  ConsumerState<PaymentResultScreen> createState() => _PaymentResultState();
}

class _PaymentResultState extends ConsumerState<PaymentResultScreen> {
  Json? _status;
  int _tries = 0;

  @override
  void initState() { super.initState(); _poll(); }

  Future<void> _poll() async {
    final api = ref.read(apiProvider);
    try { final s = await api.get(api.p('/payments/card/${widget.intentId}')) as Json; if (mounted) setState(() => _status = s); } catch (_) {}
    if (mounted && (_status == null || _status!['status'] == 1) && ++_tries < 20) { await Future.delayed(const Duration(seconds: 2)); _poll(); }
  }

  @override
  Widget build(BuildContext context) {
    final s = _status?['status'];
    return Scaffold(
      appBar: AppBar(title: const Text('Ödeme sonucu')),
      body: Center(child: Padding(padding: const EdgeInsets.all(24), child: Column(mainAxisSize: MainAxisSize.min, children: [
        if (s == null || s == 1) ...[const CircularProgressIndicator(), const SizedBox(height: 16), const Text('Bankanın onayı bekleniyor…')]
        else if (s == 2) ...[
          IconTile(Icons.check_rounded, Accent.finance(context), size: 76).animate().scale(curve: Curves.easeOutBack),
          const SizedBox(height: 16), Text('Ödemeniz alındı', style: Theme.of(context).textTheme.headlineSmall),
          Text('${money(_status!['totalMinorUnits'] as int)} · Makbuz ${_status!['receiptNumber'] ?? ''}'),
        ] else ...[
          IconTile(Icons.close_rounded, Accent.ticket(context), size: 76), const SizedBox(height: 16),
          Text('Ödeme tamamlanamadı', style: Theme.of(context).textTheme.headlineSmall),
          Text((_status!['failureReason'] as String?) ?? 'Kartınızdan para çekilmedi.', textAlign: TextAlign.center),
        ],
        const SizedBox(height: 24),
        FilledButton(onPressed: () => context.go('/odemeler'), child: const Text('Ödemelerime dön')),
      ]))),
    );
  }
}

class AnnouncementsScreen extends ConsumerStatefulWidget {
  const AnnouncementsScreen({super.key});
  @override
  ConsumerState<AnnouncementsScreen> createState() => _AnnouncementsState();
}

class _AnnouncementsState extends ConsumerState<AnnouncementsScreen> {
  int _v = 0;
  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    final manager = ref.watch(sessionProvider).isManager;
    return Scaffold(
      appBar: AppBar(title: const Text('Duyurular')),
      floatingActionButton: manager ? FloatingActionButton.extended(onPressed: _write, icon: const Icon(Icons.edit_rounded), label: const Text('Duyuru yaz')) : null,
      // 18.12.2026: page by page (the list stopped at 50).
      body: PagedLoader(
        key: ValueKey(_v),
        pageSize: 30,
        load: (skip, take) async => await api.get(api.p('/announcements'), query: {'skip': skip, 'take': take}) as List,
        builder: (context, list, more, _) => list.isEmpty
            ? ListView(children: [EmptyView(icon: Icons.campaign_rounded, title: 'Henüz duyuru yok', accent: Accent.announce(context))])
            : ListView.separated(
                padding: const EdgeInsets.fromLTRB(16, 16, 16, 96), itemCount: list.length + (more == null ? 0 : 1), separatorBuilder: (_, __) => const SizedBox(height: 10),
                itemBuilder: (_, i) {
                  if (i == list.length) return more!;
                  final a = list[i] as Json;
                  return Card(child: Padding(padding: const EdgeInsets.all(16), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                    Row(children: [Expanded(child: Text(a['title'] as String, style: Theme.of(context).textTheme.titleMedium)), if (a['isPinned'] == true) const Pill('Sabit')]),
                    Text(ago(a['createdAtUtc'] as String), style: TextStyle(color: context.c.text3, fontSize: 12)),
                    const SizedBox(height: 8), Text(a['content'] as String),
                    if (a['generalMeetingId'] != null) Padding(padding: const EdgeInsets.only(top: 8), child: OutlinedButton.icon(
                        icon: const Icon(Icons.account_balance_rounded, size: 18), label: const Text('Toplantı ayrıntıları'),
                        onPressed: () => context.push('/genel-kurul-sakin/${a['generalMeetingId']}'))),
                  ]))).animate().fadeIn(delay: (i * 40).ms);
                }),
      ),
    );
  }

  /// 15.12.2026: a manager writes an announcement here; to send it to phones as well, "Duyuru ve mesaj" is the place.
  Future<void> _write() async {
    final title = TextEditingController(), body = TextEditingController();
    var pinned = false;
    final ok = await showModalBottomSheet<bool>(context: context, isScrollControlled: true, showDragHandle: true, builder: (c) => StatefulBuilder(builder: (c, set) => Padding(
      padding: EdgeInsets.fromLTRB(20, 0, 20, MediaQuery.of(c).viewInsets.bottom + 20),
      child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('Duyuru yaz', style: Theme.of(c).textTheme.titleLarge), const SizedBox(height: 12),
        TextField(controller: title, maxLength: 160, textCapitalization: TextCapitalization.sentences, decoration: const InputDecoration(labelText: 'Başlık')),
        TextField(controller: body, maxLines: 5, maxLength: 4000, textCapitalization: TextCapitalization.sentences, decoration: const InputDecoration(labelText: 'Metin')),
        SwitchListTile(contentPadding: EdgeInsets.zero, value: pinned, onChanged: (v) => set(() => pinned = v), title: const Text('En üstte sabit dursun')),
        Text('Telefonlara bildirim olarak da gitmesi için “Duyuru ve mesaj” ekranını kullanın.', style: TextStyle(color: c.c.text3, fontSize: 13)),
        const SizedBox(height: 12),
        FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Yayınla')),
      ]))));
    if (ok != true || title.text.trim().isEmpty || body.text.trim().isEmpty) return;
    final api = ref.read(apiProvider);
    try {
      await api.post(api.p('/announcements'), {'title': title.text.trim(), 'content': body.text.trim(), 'isPinned': pinned});
      if (mounted) { toast(context, 'Duyuru yayınlandı.'); setState(() => _v++); }
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }
}

class TicketsScreen extends ConsumerStatefulWidget {
  const TicketsScreen({super.key});
  @override
  ConsumerState<TicketsScreen> createState() => _TicketsState();
}

class _TicketsState extends ConsumerState<TicketsScreen> {
  int _v = 0;
  String _show = 'open';
  static const _shows = {'open': 'Açık', 'done': 'Kapanan', 'all': 'Tümü'};

  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    final resident = ref.watch(sessionProvider).isResident;
    return Scaffold(
      appBar: AppBar(title: const Text('Talepler')),
      floatingActionButton: resident ? FloatingActionButton.extended(onPressed: _new, icon: const Icon(Icons.add), label: const Text('Yeni talep')) : null,
      // 18.12.2026: the tab is filtered on the server and read page by page (the list stopped at 100).
      body: PagedLoader(
        key: ValueKey('$_v$_show'),
        pageSize: 30,
        load: (skip, take) async => await api.get(api.p('/tickets'), query: {if (_show != 'all') 'state': _show, 'skip': skip, 'take': take}) as List,
        builder: (context, all, more, _) {
          final list = all.cast<Json>();
          return Column(children: [
            Padding(padding: const EdgeInsets.fromLTRB(16, 8, 16, 0), child: Align(alignment: Alignment.centerLeft, child: SegmentedButton<String>(
              segments: [for (final e in _shows.entries) ButtonSegment(value: e.key, label: Text(e.value))],
              selected: {_show}, showSelectedIcon: false, onSelectionChanged: (v) => setState(() => _show = v.first)))),
            Expanded(child: list.isEmpty
            ? ListView(children: [EmptyView(icon: Icons.build_rounded, title: _show == 'open' ? 'Açık talep yok' : 'Talep yok', accent: Accent.ticket(context))])
            : ListView(padding: const EdgeInsets.fromLTRB(16, 12, 16, 96), children: [
                for (final t in list) Card(child: ListTile(
                  leading: IconTile(t['hasPhotoAttachment'] == true ? Icons.photo_camera_back_rounded : Icons.build_rounded, Accent.ticket(context), size: 40),
                  title: Text(t['title'] as String, style: const TextStyle(fontWeight: FontWeight.w700)),
                  subtitle: Text('${t['category']} · ${ago(t['updatedAtUtc'] as String)}${t['managerNote'] != null ? '\nYönetim: ${t['managerNote']}' : ''}'),
                  trailing: Pill(ticketStatus[t['status']] ?? '', fg: ticketAccent(context, t['status'] as int).fg, bg: ticketAccent(context, t['status'] as int).bg),
                  onTap: () async { await context.push('/talepler/${t['id']}'); if (mounted) setState(() => _v++); })),
                if (more != null) more,
              ])),
          ]);
        },
      ),
    );
  }

  static const _categories = ['Arıza', 'Temizlik', 'Güvenlik', 'Asansör', 'Bahçe', 'Otopark', 'Gürültü', 'Öneri', 'Diğer'];

  Future<void> _new() async {
    final api = ref.read(apiProvider);
    // Residents open requests for their own flat (or the common area); the API checks the flat is theirs.
    List<Json> units = const [];
    try { units = (((await api.get(api.p('/payment-info'))) as Json)['units'] as List).cast<Json>(); } catch (_) {}
    if (!mounted) return;
    final title = TextEditingController(), body = TextEditingController();
    var category = _categories.first;
    String? unit = units.firstOrNull?['unitId'] as String?;
    final photos = <XFile>[];
    final ok = await showModalBottomSheet<bool>(context: context, isScrollControlled: true, builder: (c) => StatefulBuilder(builder: (c, set) => Padding(
      padding: EdgeInsets.fromLTRB(20, 20, 20, MediaQuery.of(c).viewInsets.bottom + 20),
      child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('Yeni talep', style: Theme.of(c).textTheme.titleLarge), const SizedBox(height: 12),
        Wrap(spacing: 6, runSpacing: 6, children: [for (final k in _categories)
          ChoiceChip(label: Text(k), selected: category == k, onSelected: (_) => set(() => category = k))]),
        const SizedBox(height: 12),
        if (units.isNotEmpty) ...[
          DropdownButtonFormField<String?>(initialValue: unit, decoration: const InputDecoration(labelText: 'Yer'),
              items: [
                for (final u in units) DropdownMenuItem(value: u['unitId'] as String, child: Text('${u['blockName']} / ${u['unitNumber']}')),
              ],
              onChanged: (v) => unit = v),
          const SizedBox(height: 10),
        ],
        TextField(controller: title, decoration: const InputDecoration(labelText: 'Başlık')), const SizedBox(height: 10),
        TextField(controller: body, maxLines: 4, decoration: const InputDecoration(labelText: 'Açıklama')), const SizedBox(height: 10),
        Wrap(spacing: 8, runSpacing: 8, crossAxisAlignment: WrapCrossAlignment.center, children: [
          for (final f in photos) InputChip(avatar: const Icon(Icons.image_rounded, size: 18), label: Text(f.name, overflow: TextOverflow.ellipsis),
              onDeleted: () => set(() => photos.remove(f))),
          if (photos.length < 4) ActionChip(avatar: const Icon(Icons.add_a_photo_rounded, size: 18), label: const Text('Fotoğraf ekle'), onPressed: () async {
            final f = await ImagePicker().pickImage(source: ImageSource.camera, imageQuality: 75, maxWidth: 2000);
            if (f != null) set(() => photos.add(f));
          }),
          if (photos.length < 4) ActionChip(avatar: const Icon(Icons.photo_library_rounded, size: 18), label: const Text('Galeriden'), onPressed: () async {
            final f = await ImagePicker().pickImage(source: ImageSource.gallery, imageQuality: 75, maxWidth: 2000);
            if (f != null) set(() => photos.add(f));
          }),
        ]),
        const SizedBox(height: 14),
        FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Gönder')),
      ]))));
    if (ok != true || title.text.trim().isEmpty || body.text.trim().isEmpty) return;
    try {
      final t = await api.post(api.p('/tickets'), {'unitId': unit, 'category': category, 'title': title.text.trim(), 'description': body.text.trim(),
        'hasPhotoAttachment': false}) as Json;
      String? photoError;
      for (final f in photos) {
        try { await api.upload(api.p('/tickets/${t['id']}/photos'), 'file', await f.readAsBytes(), f.name); }
        on ApiError catch (e) { photoError ??= e.message; }
      }
      if (mounted) {
        toast(context, photoError == null ? 'Talebiniz yönetime iletildi.' : 'Talebiniz iletildi; fotoğraf eklenemedi: $photoError', error: photoError != null);
        setState(() => _v++);
      }
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }
}

/// 15.12.2026: the bills the manager shared (fuel, electricity, water…), to open or share.
class SharedInvoicesScreen extends ConsumerWidget {
  const SharedInvoicesScreen({super.key});
  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final api = ref.read(apiProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Site faturaları')),
      body: Loader<List<dynamic>>(
        load: () async => await api.get(api.p('/shared-invoices')) as List,
        builder: (context, list, _) => list.isEmpty
            ? ListView(children: [EmptyView(icon: Icons.receipt_long_rounded, title: 'Paylaşılan fatura yok', accent: Accent.finance(context))])
            : ListView(padding: const EdgeInsets.all(16), children: [for (final b in list.cast<Json>()) Card(child: Padding(padding: const EdgeInsets.all(14),
                child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Row(children: [
                    Expanded(child: Text(b['title'] as String, style: const TextStyle(fontWeight: FontWeight.w800))),
                    MoneyText(money(b['amountMinorUnits'] as int)),
                  ]),
                  Text([b['category'], if (b['vendorName'] != null) b['vendorName'], date(b['expenseDate'] as String)].join(' · '), style: TextStyle(color: context.c.text3)),
                  Wrap(spacing: 4, children: [for (final f in (b['files'] as List).cast<Json>()) TextButton.icon(
                    onPressed: () => shareFile(context, () => api.bytes(api.p('/shared-invoices/${b['id']}/files/${f['id']}')), f['fileName'] as String),
                    icon: Icon((f['contentType'] as String) == 'application/pdf' ? Icons.picture_as_pdf_rounded : Icons.image_rounded),
                    label: Text(f['fileName'] as String, overflow: TextOverflow.ellipsis))]),
                ])))]),
      ),
    );
  }
}
