import 'package:flutter_test/flutter_test.dart';
import 'package:site_management_mobile/app/router.dart';
import 'package:site_management_mobile/core/session.dart';
import 'package:site_management_mobile/features/meetings/meeting_logic.dart';

SessionState _s(List<int> roles) => SessionState(
      ready: true, token: 't', profile: const {'fullName': 'Ayşe Yılmaz', 'isProfileCompleted': true},
      sites: [SiteRef('s1', 'Çınar Sitesi', roles, 40)], siteId: 's1');

/// 19.12.2026: general assembly on the phone.
void main() {
  // 21.12.2026: KMK md. 31 proxy limit, reported under the quorum.
  test('a proxy over the legal limit is reported', () {
    expect(proxyWarningLines({'proxyWarnings': [{'name': 'Vekil Kişi', 'count': 3, 'limit': 2}]}),
        ['Vekil Kişi 3 kat malikine vekâlet ediyor; bu sitede en fazla 2 kişiye vekâlet edilebilir (KMK md. 31).']);
    expect(proxyWarningLines({}), isEmpty);
  });
  test('quorum line hides land share when none is entered', () {
    expect(quorumLine({'people': 1, 'peopleTotal': 2, 'peopleMet': false, 'share': null, 'shareMet': null}), 'Toplantı yeter sayısı: kişi ✗');
  });
  test('quorum line shows land share when entered', () {
    expect(quorumLine({'people': 2, 'peopleTotal': 3, 'peopleMet': true, 'share': 60, 'shareTotal': 100, 'shareMet': true}),
        'Toplantı yeter sayısı: kişi ✓ · arsa payı ✓');
  });
  test('only present attendees get a default yes', () {
    expect(defaultVotes([{'id': 'a', 'presence': 1}, {'id': 'b', 'presence': 0}, {'id': 'c', 'presence': 2}]), {'a': 'Yes', 'c': 'Yes'});
  });
  test('board can open the meeting list, residents cannot', () {
    expect(redirectFor(_s([2]), Uri.parse('/genel-kurul')), isNull);
    expect(redirectFor(_s([3]), Uri.parse('/genel-kurul')), isNull);
    expect(redirectFor(_s([4]), Uri.parse('/genel-kurul')), '/');
    expect(redirectFor(_s([4]), Uri.parse('/genel-kurul-sakin/m1')), isNull);
  });
}
