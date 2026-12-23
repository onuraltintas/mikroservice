import 'package:flutter_test/flutter_test.dart';
import 'package:site_management_mobile/app/router.dart';
import 'package:site_management_mobile/core/session.dart';
import 'package:site_management_mobile/features/reports/report_screens.dart';
import 'package:site_management_mobile/ui/kit.dart';

SessionState _s(List<int> roles) => SessionState(
      ready: true, token: 't', profile: const {'fullName': 'Ayşe Yılmaz', 'isProfileCompleted': true},
      sites: [SiteRef('s1', 'Çınar Sitesi', roles, 40)], siteId: 's1');

/// 15.12.2026 (mobil Faz 4): reports.
void main() {
  test('eight reports, each with a distinct address', () {
    expect(reportKinds.length, 9);
    expect(reportKinds.map((k) => k.id).toSet().length, 9);
  });
  test('a period report sends from/to, the budget a year, ageing nothing', () {
    final oct = PeriodRange.month(2026, 10);
    expect(reportQuery(reportKinds.firstWhere((k) => k.id == 'gelir-gider'), oct), {'from': '2026-10-01', 'to': '2026-10-31'});
    expect(reportQuery(reportKinds.firstWhere((k) => k.id == 'butce'), oct), {'year': 2026});
    // 23.12.2026: the board report takes a period and shares Excel too.
    final board = reportKinds.firstWhere((k) => k.id == 'kurul');
    expect(reportQuery(board, oct), {'from': '2026-10-01', 'to': '2026-10-31'});
    expect(board.excel, 'kurul');
    expect(reportQuery(reportKinds.firstWhere((k) => k.id == 'yaslandirma'), oct), isEmpty);
  });
  test('auditors and the board open reports; residents and staff do not', () {
    expect(redirectFor(_s([Role.auditor]), Uri.parse('/raporlar/mizan')), isNull);
    expect(redirectFor(_s([Role.board]), Uri.parse('/raporlar/gelir-gider')), isNull);
    expect(redirectFor(_s([Role.owner]), Uri.parse('/raporlar/mizan')), '/');
    expect(redirectFor(_s([Role.staff]), Uri.parse('/raporlar')), '/');
  });
}
