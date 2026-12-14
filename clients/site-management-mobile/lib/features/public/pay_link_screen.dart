import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/format.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';

/// 15.12.2026: a resident's personal payment link (/o/{token}, sent by SMS and e-mail) opened in the app: no sign-in,
/// that person's open charges, card payment, the site's bank accounts, and stopping the messages.
class PayLinkScreen extends ConsumerStatefulWidget {
  const PayLinkScreen({super.key, required this.token, this.intentId});
  final String token;
  final String? intentId;
  @override
  ConsumerState<PayLinkScreen> createState() => _PayLinkState();
}

class _PayLinkState extends ConsumerState<PayLinkScreen> {
  Json? _link, _result;
  bool _gone = false, _busy = false;
  String get _base => '/api/site-management/v1/public/pay/${Uri.encodeComponent(widget.token)}';

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    final api = ref.read(apiProvider);
    try {
      if (widget.intentId != null && widget.intentId!.isNotEmpty) {
        try { _result = await api.get('$_base/card/${Uri.encodeComponent(widget.intentId!)}') as Json; } catch (_) {}
      }
      final l = await api.get(_base) as Json;
      if (mounted) setState(() => _link = l);
    } catch (_) {
      if (mounted) setState(() => _gone = true);
    }
  }

  Future<void> _pay() async {
    setState(() => _busy = true);
    try {
      final r = await ref.read(apiProvider).post('$_base/card', {'chargeIds': null}) as Json;
      await launchUrl(Uri.parse(r['checkoutUrl'] as String), mode: LaunchMode.externalApplication);
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _stop() async {
    setState(() => _busy = true);
    try {
      await ref.read(apiProvider).post('$_base/stop');
      if (mounted) { setState(() => _link = {..._link!, 'contactStopped': true}); toast(context, 'Artık SMS ve e-posta gönderilmeyecek.'); }
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final l = _link;
    return Scaffold(
      appBar: AppBar(title: const Text('Ödeme')),
      body: _gone
          ? const EmptyView(icon: Icons.link_off_rounded, title: 'Bağlantı geçersiz',
              text: 'Bağlantının süresi dolmuş ya da yanlış. Güncel bağlantı bir sonraki hatırlatmayla gelir; site yönetimine de sorabilirsiniz.')
          : l == null ? const Center(child: CircularProgressIndicator()) : ListView(padding: const EdgeInsets.all(16), children: [
              Text('${l['siteName']} · ${l['unitLabel']}', style: TextStyle(color: context.c.text2)),
              Text('Merhaba ${l['personName']}', style: Theme.of(context).textTheme.headlineSmall),
              if (_result != null) Padding(padding: const EdgeInsets.only(top: 12), child: _ResultBanner(_result!)),
              const SizedBox(height: 16),
              if ((l['charges'] as List).isEmpty)
                const EmptyView(icon: Icons.check_circle_rounded, title: 'Ödenmemiş borcunuz yok', text: 'Teşekkürler.')
              else ...[
                Card(child: Column(children: [
                  ListTile(title: const Text('Ödenmemiş borçlarınız', style: TextStyle(fontWeight: FontWeight.w800)),
                      trailing: Text(money(l['totalMinorUnits'] as int), style: const TextStyle(fontSize: 18, fontWeight: FontWeight.w800))),
                  const Divider(),
                  for (final c in (l['charges'] as List).cast<Json>()) ListTile(
                    title: Text(c['description'] as String),
                    subtitle: Text('Son ödeme ${date(c['dueDate'] as String)}${c['overdue'] == true ? ' · gecikmiş' : ''}',
                        style: TextStyle(color: c['overdue'] == true ? context.c.danger : context.c.text2)),
                    trailing: Text(money(c['remainingMinorUnits'] as int), style: const TextStyle(fontWeight: FontWeight.w800))),
                ])),
                const SizedBox(height: 16),
                if (l['cardEnabled'] == true && (l['cardPayableMinorUnits'] as int) > 0)
                  FilledButton.icon(onPressed: _busy ? null : _pay, icon: const Icon(Icons.credit_card_rounded),
                      label: Text('Kartla öde · ${money(l['cardPayableMinorUnits'] as int)}')),
                for (final a in (l['accounts'] as List).cast<Json>()) Padding(padding: const EdgeInsets.only(top: 12), child: Card(child: ListTile(
                  leading: const Icon(Icons.account_balance_rounded),
                  title: Text('${a['accountHolderName'] ?? a['name']}${a['bankName'] == null ? '' : ' · ${a['bankName']}'}'),
                  subtitle: Text(a['iban'] as String? ?? ''),
                  trailing: IconButton(tooltip: 'IBAN\'ı kopyala', icon: const Icon(Icons.copy_rounded), onPressed: () async {
                    await Clipboard.setData(ClipboardData(text: (a['iban'] as String? ?? '').replaceAll(' ', '')));
                    if (context.mounted) toast(context, 'IBAN kopyalandı.');
                  })))),
                if ((l['accounts'] as List).isNotEmpty) Padding(padding: const EdgeInsets.only(top: 8),
                    child: Text('Havale açıklamasına daire numaranızı (${l['unitLabel']}) yazın.', style: TextStyle(color: context.c.text2))),
              ],
              const SizedBox(height: 24),
              if (l['contactStopped'] == true)
                Text('Size SMS ve e-posta gönderilmiyor. Yeniden almak için site yönetimine haber verin.', textAlign: TextAlign.center, style: TextStyle(color: context.c.text2))
              else
                TextButton.icon(onPressed: _busy ? null : _stop, icon: const Icon(Icons.notifications_off_outlined), label: const Text('Bu SMS ve e-postaları almak istemiyorum')),
            ]),
    );
  }
}

class _ResultBanner extends StatelessWidget {
  const _ResultBanner(this.r);
  final Json r;
  @override
  Widget build(BuildContext context) {
    final status = r['status'] as int;
    final (fg, bg, icon, text) = switch (status) {
      2 => (context.c.success, context.c.successSoft, Icons.check_circle_rounded, 'Ödemeniz alındı: ${money(r['totalMinorUnits'] as int)}.${r['receiptNumber'] == null ? '' : ' Makbuz no: ${r['receiptNumber']}.'}'),
      1 => (context.c.warning, context.c.warningSoft, Icons.hourglass_top_rounded, 'Ödemeniz kontrol ediliyor; birkaç dakika sonra yenileyin.'),
      _ => (context.c.danger, context.c.dangerSoft, Icons.error_rounded, 'Ödeme tamamlanmadı. ${r['failureReason'] ?? ''}'),
    };
    return Container(padding: const EdgeInsets.all(12), decoration: BoxDecoration(color: bg, borderRadius: BorderRadius.circular(12)),
        child: Row(children: [Icon(icon, color: fg), const SizedBox(width: 10), Expanded(child: Text(text, style: TextStyle(color: context.c.text, fontWeight: FontWeight.w600)))]));
  }
}
