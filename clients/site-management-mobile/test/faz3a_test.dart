import 'package:flutter_test/flutter_test.dart';
import 'package:site_management_mobile/app/router.dart';
import 'package:site_management_mobile/app/shell.dart';
import 'package:site_management_mobile/core/session.dart';
import 'package:site_management_mobile/features/manage/daily_screens.dart';

SessionState _s(List<int> roles) => SessionState(
      ready: true, token: 't', profile: const {'fullName': 'Ayşe Yılmaz', 'isProfileCompleted': true},
      sites: [SiteRef('s1', 'Çınar Sitesi', roles, 40)], siteId: 's1');

Map<String, dynamic> _row(String block, String unit, int balance, int days, String bucket, [String? name]) =>
    {'unitId': '$block$unit', 'blockName': block, 'unitNumber': unit, 'primaryResidentName': name, 'balanceMinorUnits': balance, 'maxOverdueDays': days, 'agingBucket': bucket};

/// 15.12.2026 (mobil Faz 3a): the manager's daily screens.
void main() {
  final rows = [
    _row('A', '2', 50000, 0, 'Güncel', 'Ali Kaya'),
    _row('A', '10', 120000, 45, '31–60 Gün', 'Zeynep Ak'),
    _row('B', '1', 0, 0, 'Güncel'),
    _row('B', '3', 30000, 100, '90+ Gün', 'Mehmet Er'),
  ];

  test('the board sees debtors as a tab now that it is built', () {
    expect(visibleTabs(_s([Role.board])).map((t) => t.path), contains('/borclular'));
  });
  test('every debtor by default, as the home card counts them; late payers on request', () {
    expect(const DebtorFilter().apply(rows).map((r) => r['unitId']), ['A10', 'A2', 'B3']);
    expect(const DebtorFilter(show: 'late').apply(rows).map((r) => r['unitId']), ['A10', 'B3']);
  });
  test('all debtors, a block, an age bucket, search and sort', () {
    expect(const DebtorFilter(show: 'debt').apply(rows).length, 3);
    expect(const DebtorFilter(show: 'all', block: 'B').apply(rows).map((r) => r['unitId']), ['B3', 'B1']);
    expect(const DebtorFilter(show: 'all', bucket: '90+ Gün').apply(rows).single['unitId'], 'B3');
    expect(const DebtorFilter(show: 'all', query: 'zeynep').apply(rows).single['unitId'], 'A10');
    expect(const DebtorFilter(show: 'all', sort: 'unit').apply(rows).map((r) => r['unitId']), ['A2', 'A10', 'B1', 'B3']);
    expect(const DebtorFilter(show: 'all', sort: 'days').apply(rows).first['unitId'], 'B3');
  });
  test('phone links use the Turkish number in international form', () {
    final l = phoneLinks('0 (532) 111 22 33', text: 'Merhaba')!;
    expect(l.call.toString(), 'tel:+905321112233');
    expect(l.whatsapp.toString(), 'https://wa.me/905321112233?text=Merhaba');
    expect(phoneLinks(null), isNull);
    expect(phoneLinks('123'), isNull);
  });
  test('only the board opens a flat and the expenses; residents are sent home', () {
    expect(redirectFor(_s([Role.board]), Uri.parse('/daire/x')), isNull);
    expect(redirectFor(_s([Role.manager]), Uri.parse('/giderler')), isNull);
    expect(redirectFor(_s([Role.tenant]), Uri.parse('/daire/x')), '/');
    expect(redirectFor(_s([Role.staff]), Uri.parse('/giderler')), '/');
  });
}
