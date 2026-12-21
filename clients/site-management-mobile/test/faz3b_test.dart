import 'package:flutter_test/flutter_test.dart';
import 'package:site_management_mobile/app/router.dart';
import 'package:site_management_mobile/app/shell.dart';
import 'package:site_management_mobile/core/format.dart';
import 'package:site_management_mobile/core/session.dart';
import 'package:site_management_mobile/features/manage/admin_screens.dart';

SessionState _s(List<int> roles) => SessionState(
      ready: true, token: 't', profile: const {'fullName': 'Ayşe Yılmaz', 'isProfileCompleted': true},
      sites: [SiteRef('s1', 'Çınar Sitesi', roles, 40)], siteId: 's1');

List<String> _more(List<int> roles) => moreFor(_s(roles)).expand((s) => s.$2).where((i) => i.web || builtRoutes.contains(i.path)).map((i) => i.path).toList();

/// 15.12.2026 (mobil Faz 3b): management screens.
void main() {
  test('a new charge is described by its type and month', () {
    expect(chargeDescription('Aidat', '2026-11'), 'Aidat Kasım 2026');
    expect(chargeDescription('Isınma', '2027-01'), 'Isınma Ocak 2027');
    // 21.12.2026: the publish result tells the manager what the advances covered.
    expect(creditAppliedNote({'creditAppliedMinorUnits': 0, 'creditAppliedUnitCount': 0}), '');
    expect(creditAppliedNote(null), '');
    expect(creditAppliedNote({'creditAppliedMinorUnits': 420000, 'creditAppliedUnitCount': 3}), ' 3 dairede toplam ${money(420000)} avans düşüldü.');
  });
  test('the request names the blocks only when some are chosen, and the due date as a date', () {
    final all = chargeRequest(typeId: 't', method: 2, amount: 100000, period: '2026-11', due: DateTime(2026, 11, 5), description: 'Aidat Kasım 2026',
        blockIds: {}, unitIds: {}, includeVacant: true, publish: false);
    expect(all['dueDate'], '2026-11-05');
    expect((all['scope'] as Map)['blockIds'], isNull);
    final some = chargeRequest(typeId: 't', method: 1, amount: 50000, period: '2026-11', due: DateTime(2026, 11, 15), description: 'x',
        blockIds: {'b1'}, unitIds: {}, includeVacant: false, publish: true);
    expect((some['scope'] as Map)['blockIds'], ['b1']);
    expect(some['publish'], isTrue);
  });
  test('the manager finds every management screen under Daha fazla; the board not the manager-only ones', () {
    expect(_more([Role.manager]), containsAll(['/borclandirma', '/giderler', '/daireler', '/uyeler', '/ayarlar', '/havaleler']));
    final board = _more([Role.board]);
    expect(board, containsAll(['/borclandirma', '/giderler', '/daireler']));
    expect(board, isNot(contains('/uyeler')));
    expect(redirectFor(_s([Role.board]), Uri.parse('/uyeler')), '/');
    expect(redirectFor(_s([Role.manager]), Uri.parse('/uyeler')), isNull);
  });
}
