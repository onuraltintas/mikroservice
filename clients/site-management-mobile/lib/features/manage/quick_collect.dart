import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/format.dart';
import '../../core/session.dart';
import '../../ui/kit.dart';
import '../../ui/widgets.dart';
import 'manage_screens.dart' show attachPaymentReceipt;

/// Financial account types returned by GET /accounts.
const accountTypeCash = 1;
const accountTypeBank = 2;

/// Picks the first active bank account, falling back to the first active account.
Json? defaultPaymentAccount(List<Json> accounts) {
  final active = accounts.where((a) => a['isActive'] == true).toList();
  if (active.isEmpty) return null;
  return active.where((a) => a['accountType'] == accountTypeBank).firstOrNull ?? active.first;
}

/// Net amount needed to settle a unit account in full (open minus existing credit).
int quickCollectAmount(Json account) =>
    ((account['openMinorUnits'] as num?)?.toInt() ?? 0) - ((account['creditMinorUnits'] as num?)?.toInt() ?? 0);

/// Open or partially paid charges sorted oldest due date first.
List<Json> openChargesByDueDate(Json account) {
  final raw = (account['charges'] as List? ?? const []).cast<Json>();
  final open = raw.where((c) {
    final status = (c['status'] as num?)?.toInt();
    final remaining = (c['remainingMinorUnits'] as num?)?.toInt() ?? 0;
    return (status == 1 || status == 2) && remaining > 0;
  }).toList()
    ..sort((a, b) => (a['dueDate'] as String? ?? '').compareTo(b['dueDate'] as String? ?? ''));
  return open;
}

/// Computes the payment amount and due-date-ordered charge IDs from the checked charges.
({int amountMinorUnits, List<String>? chargeIds}) selectedChargeSummary(
  List<Json> openCharges,
  Set<String> selectedIds, {
  required int fallbackOpenMinorUnits,
}) {
  final ordered = [...openCharges]..sort((a, b) => (a['dueDate'] as String? ?? '').compareTo(b['dueDate'] as String? ?? ''));
  final chosen = ordered.where((c) => selectedIds.contains(c['id'])).toList();
  if (chosen.isEmpty) {
    return (amountMinorUnits: fallbackOpenMinorUnits > 0 ? fallbackOpenMinorUnits : 0, chargeIds: null);
  }
  final total = chosen.fold<int>(0, (s, c) => s + ((c['remainingMinorUnits'] as num?)?.toInt() ?? 0));
  return (amountMinorUnits: total, chargeIds: chosen.map((c) => c['id'] as String).toList());
}

/// Aggregates unit-balance rows for the ManagerHome debtors card.
({int totalOpenMinorUnits, int debtorCount, int overdueMinorUnits, int overdueCount, List<Json> topDebtors}) summarizeDebtors(
  List<Json> rows, {
  int limit = 5,
  int? overdueTotalMinorUnits,
}) {
  final open = rows.where((r) => ((r['balanceMinorUnits'] as num?)?.toInt() ?? 0) > 0).toList()
    ..sort((a, b) {
      final byBalance = ((b['balanceMinorUnits'] as num?)?.toInt() ?? 0).compareTo((a['balanceMinorUnits'] as num?)?.toInt() ?? 0);
      if (byBalance != 0) return byBalance;
      return ((b['maxOverdueDays'] as num?)?.toInt() ?? 0).compareTo((a['maxOverdueDays'] as num?)?.toInt() ?? 0);
    });
  var totalOpen = 0;
  var overdueMinor = 0;
  var overdueCount = 0;
  for (final r in open) {
    final bal = (r['balanceMinorUnits'] as num?)?.toInt() ?? 0;
    totalOpen += bal;
    if (((r['maxOverdueDays'] as num?)?.toInt() ?? 0) > 0) {
      overdueMinor += bal;
      overdueCount++;
    }
  }
  return (
    totalOpenMinorUnits: totalOpen,
    debtorCount: open.length,
    // Per-row balances also hold not-yet-due charges; prefer the exact overdue total when known.
    overdueMinorUnits: overdueTotalMinorUnits ?? overdueMinor,
    overdueCount: overdueCount,
    topDebtors: open.take(limit).toList(),
  );
}

/// Formats the snack message returned after POST /debt-reminders.
String debtReminderResultMessage(Json result, {required bool smsRequested}) {
  final people = (result['people'] as num?)?.toInt() ?? 0;
  final unreachable = (result['unreachable'] as num?)?.toInt() ?? 0;
  final smsAllowed = result['smsAllowed'] == true;
  final parts = <String>[
    '$people kişiye gönderildi',
    if (unreachable > 0) '$unreachable kişiye ulaşılamadı',
    if (smsRequested && !smsAllowed) 'SMS kapalı',
  ];
  return parts.join(' · ');
}

/// Formats kuruş into an editable Turkish decimal string for a TextField.
String formatEditableAmount(int minorUnits) =>
    minorUnits <= 0 ? '' : (minorUnits / 100).toStringAsFixed(2).replaceAll('.', ',');

/// 15.12.2026: the one payment sheet of the app (home, Tahsilat, Borçlular, a flat's card). The amount starts at the
/// flat's whole open debt and can be changed; "Tamamı" puts it back. Transfer is the default; picking debts is folded
/// away. Returns true when a payment was saved.
Future<bool> showCollectSheet(BuildContext context, WidgetRef ref, {required String unitId, required String label}) async {
  final api = ref.read(apiProvider);
  Json account;
  List<Json> accounts;
  try {
    final res = await Future.wait([api.get(api.p('/units/$unitId/account')), api.get(api.p('/accounts'))]);
    account = res[0] as Json;
    accounts = (res[1] as List).cast<Json>().where((a) => a['isActive'] == true).toList();
  } on ApiError catch (e) {
    if (context.mounted) toast(context, e.message, error: true);
    return false;
  }
  if (!context.mounted) return false;
  final open = openChargesByDueDate(account);
  final full = quickCollectAmount(account) < 0 ? 0 : quickCollectAmount(account);
  final overdue = (account['overdueMinorUnits'] as num?)?.toInt() ?? 0;
  final picked = <String>{};
  final amount = TextEditingController(text: formatEditableAmount(full));
  var method = 2;
  String? accountId = defaultPaymentAccount(accounts)?['id'] as String?;

  final go = await showModalBottomSheet<bool>(context: context, isScrollControlled: true, useSafeArea: true, showDragHandle: true,
    builder: (c) => StatefulBuilder(builder: (c, set) {
      final typed = parseMoney(amount.text) ?? 0;
      final hint = typed <= 0 || full <= 0 ? null : typed < full ? 'Kısmi ödeme · kalan ${money(full - typed)}'
          : typed > full ? 'Fazlası ${money(typed - full)} avans olarak kalır' : 'Borcun tamamı kapanır';
      return Padding(
        padding: EdgeInsets.only(bottom: MediaQuery.of(c).viewInsets.bottom),
        child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          Flexible(child: SingleChildScrollView(padding: const EdgeInsets.fromLTRB(20, 0, 20, 8), child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            Text('Tahsilat · $label', style: Theme.of(c).textTheme.titleLarge),
            const SizedBox(height: 12),
            Container(padding: const EdgeInsets.all(14), decoration: BoxDecoration(color: c.c.surface2, borderRadius: BorderRadius.circular(14)),
              child: Column(children: [
                Row(children: [Expanded(child: Text('Açık borç', style: TextStyle(color: c.c.text3, fontWeight: FontWeight.w600))), MoneyText(money(full))]),
                if (overdue > 0) Padding(padding: const EdgeInsets.only(top: 4), child: Row(children: [
                  Expanded(child: Text('Gecikmiş', style: TextStyle(color: c.c.danger, fontSize: 13))), MoneyText(money(overdue), danger: true, size: 13)])),
              ])),
            const SizedBox(height: 14),
            Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Expanded(child: TextField(controller: amount, keyboardType: const TextInputType.numberWithOptions(decimal: true),
                  style: const TextStyle(fontSize: 22, fontWeight: FontWeight.w800),
                  decoration: const InputDecoration(labelText: 'Alınan tutar (₺)'), onChanged: (_) => set(() {}))),
              const SizedBox(width: 8),
              Padding(padding: const EdgeInsets.only(top: 6), child: OutlinedButton(
                  onPressed: full > 0 ? () => set(() { picked.clear(); amount.text = formatEditableAmount(full); }) : null, child: const Text('Tamamı'))),
            ]),
            if (hint != null) Padding(padding: const EdgeInsets.only(top: 6),
                child: Text(hint, style: TextStyle(fontSize: 12, color: typed < full ? c.c.text3 : c.c.success))),
            const SizedBox(height: 14),
            SegmentedButton<int>(segments: const [ButtonSegment(value: 2, label: Text('Havale/EFT')), ButtonSegment(value: 1, label: Text('Nakit'))],
                selected: {method}, onSelectionChanged: (v) => set(() => method = v.first)),
            const SizedBox(height: 12),
            if (accounts.length > 1)
              DropdownButtonFormField<String>(initialValue: accountId, isExpanded: true, decoration: const InputDecoration(labelText: 'Hesap'),
                  items: [for (final a in accounts) DropdownMenuItem(value: a['id'] as String, child: Text(a['name'] as String, overflow: TextOverflow.ellipsis))],
                  onChanged: (v) => accountId = v)
            else if (accounts.isNotEmpty)
              Text('Hesap: ${accounts.first['name']}', maxLines: 1, overflow: TextOverflow.ellipsis, style: TextStyle(color: c.c.text3, fontSize: 13)),
            if (open.length > 1) Theme(data: Theme.of(c).copyWith(dividerColor: Colors.transparent), child: ExpansionTile(
              tilePadding: EdgeInsets.zero, initiallyExpanded: picked.isNotEmpty,
              title: Text(picked.isEmpty ? 'Belirli borçları kapat (isteğe bağlı)' : '${picked.length} borç seçili', style: const TextStyle(fontWeight: FontWeight.w700)),
              children: [
                for (final ch in open) CheckboxListTile(
                  dense: true, contentPadding: EdgeInsets.zero, controlAffinity: ListTileControlAffinity.leading,
                  value: picked.contains(ch['id']),
                  onChanged: (v) => set(() {
                    v == true ? picked.add(ch['id'] as String) : picked.remove(ch['id']);
                    amount.text = formatEditableAmount(selectedChargeSummary(open, picked, fallbackOpenMinorUnits: full).amountMinorUnits);
                  }),
                  title: Row(children: [
                    Expanded(child: Text(ch['description'] as String? ?? '', maxLines: 1, overflow: TextOverflow.ellipsis, style: const TextStyle(fontWeight: FontWeight.w600))),
                    const SizedBox(width: 8), Text(money(ch['remainingMinorUnits'] as int), style: const TextStyle(fontWeight: FontWeight.w800)),
                  ]),
                  subtitle: Text('Son ödeme ${date(ch['dueDate'] as String)}', style: TextStyle(color: daysUntil(ch['dueDate'] as String) < 0 ? c.c.danger : c.c.text3)),
                ),
                Text(picked.isEmpty ? 'Seçmezseniz en eski borçtan başlayarak kapanır.' : 'Seçilenler önce kapanır; fazlası avans olur.',
                    style: TextStyle(color: c.c.text3, fontSize: 12)),
              ],
            )),
          ]))),
          // The action stays in view under the scrolling form.
          SafeArea(top: false, child: Padding(padding: const EdgeInsets.fromLTRB(20, 8, 20, 12), child: FilledButton.icon(
            onPressed: typed > 0 && accountId != null ? () => Navigator.pop(c, true) : null,
            icon: const Icon(Icons.check_rounded),
            label: Text(typed > 0 ? '${money(typed)} tahsil et' : 'Tahsil et')))),
        ]),
      );
    }));
  final minor = parseMoney(amount.text);
  if (go != true || minor == null || minor <= 0 || accountId == null || !context.mounted) return false;
  final chargeIds = selectedChargeSummary(open, picked, fallbackOpenMinorUnits: full).chargeIds;
  try {
    final r = await api.post(api.p('/payments'), {'unitId': unitId, 'financialAccountId': accountId, 'paymentMethod': method, 'amountMinorUnits': minor,
      'paymentDate': todayIso(), 'description': null, 'chargeIds': ?chargeIds}) as Json;
    if (!context.mounted) return true;
    // The receipt goes to the payer straight away (WhatsApp, e-posta…); a transfer's bank receipt can be attached.
    await showDialog(context: context, builder: (c) => AlertDialog(
      icon: Icon(Icons.check_circle_rounded, color: c.c.success, size: 40),
      title: const Text('Tahsilat kaydedildi'),
      content: Text('$label · ${money(minor)}\nMakbuz ${r['receiptNumber']}'),
      actions: [
        TextButton(onPressed: () => Navigator.pop(c), child: const Text('Kapat')),
        if (method == 2) TextButton.icon(icon: const Icon(Icons.attach_file_rounded), label: const Text('Dekont ekle'),
            onPressed: () => attachPaymentReceipt(c, ref, r['ledgerEntryId'] as String)),
        FilledButton.icon(icon: const Icon(Icons.ios_share_rounded), label: const Text('Makbuz'),
            onPressed: () => shareFile(c, () => api.bytes(api.p('/ledger/${r['ledgerEntryId']}/receipt/pdf')), 'makbuz-${r['receiptNumber']}.pdf')),
      ]));
    return true;
  } on ApiError catch (e) {
    if (context.mounted) toast(context, e.message, error: true);
    return false;
  }
}
