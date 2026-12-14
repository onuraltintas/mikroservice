import 'package:flutter_test/flutter_test.dart';
import 'package:site_management_mobile/app/links.dart';
import 'package:site_management_mobile/app/router.dart';
import 'package:site_management_mobile/core/session.dart';

SessionState _s(List<int> roles) => SessionState(
      ready: true, token: 't', profile: const {'fullName': 'Ayşe Yılmaz', 'isProfileCompleted': true},
      sites: [SiteRef('s1', 'Çınar Sitesi', roles, 40)], siteId: 's1');

/// 15.12.2026 (mobil Faz 2): a request's notification opens the request itself.
void main() {
  test('a request link opens its thread', () {
    expect(mobileRoute('https://onalsitetakip.com/panel/talepler?talep=abc'), '/talepler/abc');
    expect(mobileRoute('/panel/talepler'), '/talepler');
  });
  test('residents, staff and management may open a request', () {
    for (final r in [Role.tenant, Role.owner, Role.staff, Role.manager, Role.board]) {
      expect(redirectFor(_s([r]), Uri.parse('/talepler/abc')), isNull, reason: '$r');
    }
  });
}
