import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:share_plus/share_plus.dart';

import '../../core/api.dart';
import '../../core/format.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';

/// 21.12.2026: the site's bank details as a message, for a manager to send a flat's residents or a resident to send
/// whoever pays for them. Pure parts are tested.

/// "TR12 0001 0000 …": spaces every four characters.
String groupIban(String iban) {
  final s = iban.replaceAll(' ', '').toUpperCase().trim();
  return [for (var i = 0; i < s.length; i += 4) s.substring(i, i + 4 > s.length ? s.length : i + 4)].join(' ');
}

String bankShareText({required String siteName, required List<Map> accounts, String? unitLabel, String? reference, int openMinorUnits = 0}) => [
      '$siteName – aidat ödeme bilgisi',
      for (final a in accounts) ...[
        '${(a['bankName'] as String?)?.isNotEmpty == true ? a['bankName'] : a['name']} · ${groupIban(a['iban'] as String)}',
        if ((a['accountHolderName'] as String?)?.isNotEmpty == true) 'Hesap sahibi: ${a['accountHolderName']}',
      ],
      if (reference != null) 'Açıklamaya yazın: $reference${unitLabel == null ? '' : ' ($unitLabel)'}',
      if (openMinorUnits > 0) 'Güncel borç: ${money(openMinorUnits)}',
    ].join('\n');

Future<void> copyText(BuildContext context, String text, String done) async {
  await Clipboard.setData(ClipboardData(text: text));
  if (context.mounted) toast(context, done);
}

/// The manager's "Banka bilgisini paylaş" on a flat: the accounts shown to residents and the flat's code.
Future<void> shareUnitBank(BuildContext context, WidgetRef ref, String unitId, String unitLabel, int openMinorUnits) async {
  final api = ref.read(apiProvider);
  try {
    final info = await api.get(api.p('/units/$unitId/payment-info')) as Json;
    final accounts = (info['accounts'] as List).cast<Map>();
    if (!context.mounted) return;
    if (accounts.isEmpty) {
      toast(context, 'Sakinlere gösterilen bir banka hesabı yok. Web\'de Site ayarları › Hesaplar bölümünden ekleyin.');
      return;
    }
    final unit = (info['units'] as List).cast<Map>().first;
    await Share.share(bankShareText(siteName: ref.read(sessionProvider).site?.name ?? 'Site', accounts: accounts,
        unitLabel: unitLabel, reference: unit['paymentReference'] as String, openMinorUnits: openMinorUnits));
  } on ApiError catch (e) {
    if (context.mounted) toast(context, e.message, error: true);
  }
}
