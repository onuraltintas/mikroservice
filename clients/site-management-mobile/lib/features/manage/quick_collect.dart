import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api.dart';
import '../../core/format.dart';
import '../../core/session.dart';
import '../../ui/kit.dart';
import '../../ui/widgets.dart';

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
    overdueMinorUnits: overdueMinor,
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

/// One-tap full-balance collection via bank transfer with confirmation dialog and receipt snack.
Future<bool> quickCollect(
  BuildContext context,
  WidgetRef ref, {
  required String unitId,
  required String label,
}) async {
  final api = ref.read(apiProvider);
  try {
    final res = await Future.wait([
      api.get(api.p('/units/$unitId/account')),
      api.get(api.p('/accounts')),
    ]);
    final account = res[0] as Json;
    final accounts = (res[1] as List).cast<Json>();

    final amount = quickCollectAmount(account);
    if (amount <= 0) {
      if (context.mounted) toast(context, 'Açık borç yok.');
      return false;
    }

    final dest = defaultPaymentAccount(accounts);
    if (dest == null) {
      if (context.mounted) toast(context, 'Aktif hesap bulunamadı.', error: true);
      return false;
    }

    if (!context.mounted) return false;
    final ok = await confirm(
      context,
      'Tamamını tahsil et',
      '$label · ${money(amount)} havale olarak ${dest['name']} hesabına işlensin mi? Makbuz kesilir.',
      ok: 'Tahsil et',
    );
    if (!ok) return false;

    final r = await api.post(api.p('/payments'), {
      'unitId': unitId,
      'financialAccountId': dest['id'],
      'paymentMethod': 2,
      'amountMinorUnits': amount,
      'paymentDate': todayIso(),
      'description': 'Tahsilat',
    }) as Json;

    final receipt = r['receiptNumber']?.toString();
    if (context.mounted) {
      toast(
        context,
        receipt != null && receipt.isNotEmpty ? 'Tahsilat kaydedildi · makbuz $receipt' : 'Tahsilat kaydedildi.',
      );
    }
    return true;
  } on ApiError catch (e) {
    if (context.mounted) toast(context, e.message, error: true);
    return false;
  } catch (_) {
    if (context.mounted) toast(context, 'Bir sorun oluştu. Lütfen tekrar deneyin.', error: true);
    return false;
  }
}
