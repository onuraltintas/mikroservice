import 'package:flutter_test/flutter_test.dart';
import 'package:site_management_mobile/features/payments/bank_share.dart';

/// 21.12.2026: the bank details a manager or a resident shares by WhatsApp.
void main() {
  final account = {'name': 'Site hesabı', 'bankName': 'Ziraat Bankası', 'iban': 'TR120001000000000000000001', 'accountHolderName': 'Bulvar 1071 Sitesi Yönetimi'};

  test('IBAN is grouped by four', () {
    expect(groupIban('TR120001000000000000000001'), 'TR12 0001 0000 0000 0000 0000 01');
    expect(groupIban(' tr12 0001 0000 0000 0000 0000 01 '), 'TR12 0001 0000 0000 0000 0000 01');
  });

  test('flat text has the bank, the code and the open debt', () {
    expect(bankShareText(siteName: 'Bulvar 1071 Sitesi G-H Blok', accounts: [account], unitLabel: 'G Blok / 7', reference: 'OST-ABC234', openMinorUnits: 393998),
        'Bulvar 1071 Sitesi G-H Blok – aidat ödeme bilgisi\n'
        'Ziraat Bankası · TR12 0001 0000 0000 0000 0000 01\n'
        'Hesap sahibi: Bulvar 1071 Sitesi Yönetimi\n'
        'Açıklamaya yazın: OST-ABC234 (G Blok / 7)\n'
        'Güncel borç: ${'₺3.939,98'}');
  });

  test('no debt line when nothing is owed, bank name falls back to the account name', () {
    final text = bankShareText(siteName: 'Site', accounts: [{'name': 'Site hesabı', 'iban': 'TR120001000000000000000001'}], unitLabel: 'A / 1', reference: 'OST-X', openMinorUnits: 0);
    expect(text, contains('Site hesabı · TR12'));
    expect(text, isNot(contains('Hesap sahibi')));
    expect(text, isNot(contains('Güncel borç')));
  });

  test('one account alone, for a resident', () {
    expect(bankShareText(siteName: 'Site', accounts: [account]),
        'Site – aidat ödeme bilgisi\nZiraat Bankası · TR12 0001 0000 0000 0000 0000 01\nHesap sahibi: Bulvar 1071 Sitesi Yönetimi');
  });
}
