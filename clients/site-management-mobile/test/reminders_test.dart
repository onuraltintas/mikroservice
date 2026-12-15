import 'package:flutter_test/flutter_test.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:site_management_mobile/core/reminders.dart';

void main() {
  setUpAll(() => initializeDateFormatting('tr_TR'));

  final now = DateTime(2026, 12, 15, 9);
  Map<String, dynamic> charge(String due, int left) => {'dueDate': '${due}T00:00:00', 'remainingMinorUnits': left};

  test('3 days before, on the day and 3 days after, at 10:00; past times skipped', () {
    final p = DueReminders.plan([charge('2026-12-20', 150000), charge('2026-12-20', 50000)], 'Bulvar', now);
    expect(p.map((r) => r.at), [DateTime(2026, 12, 17, 10), DateTime(2026, 12, 20, 10), DateTime(2026, 12, 23, 10)]);
    expect(p.first.body, contains('Bulvar'));
    expect(p.first.body, contains('2.000'));
  });

  test('an overdue charge only gets the late reminder if it is still ahead', () {
    final p = DueReminders.plan([charge('2026-12-14', 1000)], 'S', now);
    expect(p.map((r) => r.at), [DateTime(2026, 12, 17, 10)]);
    expect(p.single.title, 'Ödemeniz gecikti');
  });

  test('paid charges and far-off dates give no reminders', () {
    expect(DueReminders.plan([charge('2026-12-20', 0), charge('2027-06-01', 1000)], 'S', now), isEmpty);
  });

  test('payload names the site so a tap opens that site', () {
    expect(DueReminders.payloadPrefix('abc'), '/odemeler?site=abc');
  });
}
