import 'package:flutter_test/flutter_test.dart';
import 'package:site_management_mobile/app/router.dart';
import 'package:site_management_mobile/app/shell.dart';
import 'package:site_management_mobile/core/session.dart';

SessionState _s(List<int> roles) => SessionState(
      ready: true, token: 't', profile: const {'fullName': 'Ayşe Yılmaz', 'isProfileCompleted': true},
      sites: [SiteRef('s1', 'Çınar Sitesi', roles, 40)], siteId: 's1');

/// 15.12.2026 (mobil Faz 5): the gate, parcels, bookings and maintenance.
void main() {
  test('staff work from the gate tabs', () {
    expect(visibleTabs(_s([Role.staff])).map((t) => t.path), ['/', '/ziyaretciler', '/kargolar', '/talepler', '/hesap']);
  });
  test('residents reach visitors, parcels and bookings, not the maintenance plan', () {
    for (final p in ['/ziyaretciler', '/kargolar', '/rezervasyonlar']) {
      expect(redirectFor(_s([Role.tenant]), Uri.parse(p)), isNull, reason: p);
    }
    expect(redirectFor(_s([Role.tenant]), Uri.parse('/bakim')), '/');
    expect(redirectFor(_s([Role.staff]), Uri.parse('/bakim')), isNull);
    expect(redirectFor(_s([Role.auditor]), Uri.parse('/kargolar')), '/');
  });
}
