import 'package:flutter_test/flutter_test.dart';
import 'package:site_management_mobile/features/manage/quick_collect.dart';

void main() {
  test('default account is the first active bank account, else the first active one', () {
    expect(defaultPaymentAccount([
      {'id': 'k', 'accountType': 1, 'isActive': true},
      {'id': 'b0', 'accountType': 2, 'isActive': false},
      {'id': 'b', 'accountType': 2, 'isActive': true},
    ])?['id'], 'b');
    expect(defaultPaymentAccount([{'id': 'k', 'accountType': 1, 'isActive': true}])?['id'], 'k');
    expect(defaultPaymentAccount([]), isNull);
  });

  test('full amount is open minus credit; ticked charges fill the amount in due-date order', () {
    final account = {
      'openMinorUnits': 300000, 'creditMinorUnits': 5000,
      'charges': [
        {'id': 'dec', 'dueDate': '2026-12-15', 'remainingMinorUnits': 150000, 'status': 1},
        {'id': 'paid', 'dueDate': '2026-10-15', 'remainingMinorUnits': 0, 'status': 3},
        {'id': 'nov', 'dueDate': '2026-11-15', 'remainingMinorUnits': 150000, 'status': 2},
      ],
    };
    expect(quickCollectAmount(account), 295000);
    final open = openChargesByDueDate(account);
    expect(open.map((c) => c['id']), ['nov', 'dec']);
    final none = selectedChargeSummary(open, {}, fallbackOpenMinorUnits: 295000);
    expect(none.amountMinorUnits, 295000);
    expect(none.chargeIds, isNull);
    final some = selectedChargeSummary(open, {'dec', 'nov'}, fallbackOpenMinorUnits: 295000);
    expect(some.amountMinorUnits, 300000);
    expect(some.chargeIds, ['nov', 'dec']);
    expect(formatEditableAmount(295000), '2950,00');
  });

  test('home card totals and the reminder message', () {
    final s = summarizeDebtors([
      {'unitId': 'a', 'balanceMinorUnits': 1000, 'maxOverdueDays': 0},
      {'unitId': 'b', 'balanceMinorUnits': 5000, 'maxOverdueDays': 20},
      {'unitId': 'c', 'balanceMinorUnits': 0, 'maxOverdueDays': 0},
    ]);
    expect((s.debtorCount, s.totalOpenMinorUnits, s.overdueCount, s.overdueMinorUnits), (2, 6000, 1, 5000));
    expect(s.topDebtors.first['unitId'], 'b');
    // 19.12.2026: a flat with an overdue item also owes not-yet-due charges; the card shows the summary's overdue total.
    final exact = summarizeDebtors([
      {'unitId': 'b', 'balanceMinorUnits': 5000, 'maxOverdueDays': 20},
    ], overdueTotalMinorUnits: 3500);
    expect((exact.overdueCount, exact.overdueMinorUnits), (1, 3500));
    expect(debtReminderResultMessage({'people': 3, 'unreachable': 1, 'smsAllowed': false}, smsRequested: true),
        '3 kişiye gönderildi · 1 kişiye ulaşılamadı · SMS kapalı');
  });
}
