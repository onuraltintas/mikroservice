import 'package:flutter_test/flutter_test.dart';
import 'package:site_management_mobile/app/links.dart';
import 'package:site_management_mobile/features/manage/payables_screens.dart';

void main() {
  group('Ödenecekler (16.12.2026)', () {
    test('a scan fills the form and marks what to check', () {
      final f = BillForm.fromScan({
        'fileId': 'f1', 'source': 'qr+ocr', 'payeeName': 'Kılıç Asansör', 'category': 'Asansör Bakım', 'title': 'Asansör Bakım faturası (Aralık 2026)',
        'amountMinorUnits': 360000, 'dueDate': '2026-12-25', 'invoiceNumber': 'KAS2026000000118', 'uncertain': ['dueDate'],
        'knownVendor': true, 'duplicatePayableId': null, 'message': null,
      });
      expect(f.amount, '3600,00');
      expect(f.warn('dueDate'), isTrue);
      expect(f.warn('amount'), isFalse);
      expect(f.sourceText, 'Faturanın karekodundan okundu');
      final (body, problem) = f.toRequest();
      expect(problem, isNull);
      expect(body!['amountMinorUnits'], 360000);
      expect(body['fileIds'], ['f1']);
      expect(body['dueDate'], '2026-12-25');
    });

    test('an unreadable bill gives an empty form that asks for the missing fields', () {
      final f = BillForm.fromScan({'fileId': 'f2', 'source': 'ocr', 'uncertain': [], 'message': 'Faturadan bilgi okunamadı; alanları siz doldurun.'});
      expect(f.payee, '');
      expect(f.sourceText, 'Fotoğraftaki yazıdan okundu');
      final (body, problem) = f.toRequest();
      expect(body, isNull);
      expect(problem, contains('zorunludur'));
    });

    test('a bill typed by hand has no file', () {
      final f = BillForm(payee: 'Bekir Bey', category: 'Muhasebe', amount: '1.500', dueDate: '2027-01-15');
      final (body, _) = f.toRequest();
      expect(body!['amountMinorUnits'], 150000);
      expect(body.containsKey('fileIds'), isFalse);
      expect(body['title'], 'Muhasebe');
    });

    test('amounts as a Turkish keyboard types them', () {
      expect(parseMoneyInput('3.600,00'), 360000);
      expect(parseMoneyInput('3600,5'), 360050);
      expect(parseMoneyInput('14000'), 1400000);
      expect(parseMoneyInput('₺ 1.500,00'), 150000);
      expect(parseMoneyInput('abc'), isNull);
      expect(parseMoneyInput(''), isNull);
      expect(moneyInput(5), '0,05');
      expect(moneyInput(10083000), '100830,00');
    });

    test('due texts and statuses', () {
      expect(dueText(-2), '2 gün gecikti');
      expect(dueText(0), 'Bugün');
      expect(dueText(1), 'Yarın');
      expect(dueText(6), '6 gün kaldı');
      expect(statusText({'status': 'open', 'isOverdue': true}), 'Gecikti');
      expect(statusText({'status': 'partial'}), 'Kısmen ödendi');
      expect(statusText({'status': 'paid'}), 'Ödendi');
      expect(isoDate(DateTime(2027, 1, 5)), '2027-01-05');
    });

    test('a payables reminder opens the Ödenecekler screen', () {
      expect(mobileRoute('/panel/yonetim/odenecekler'), '/odenecekler');
    });
  });
}
