import 'package:flutter_test/flutter_test.dart';
import 'package:site_management_mobile/app/links.dart';
import 'package:site_management_mobile/app/router.dart';
import 'package:site_management_mobile/app/shell.dart';
import 'package:site_management_mobile/core/session.dart';
import 'package:site_management_mobile/ui/kit.dart';

SessionState _s({bool signedIn = true, List<int>? roles}) => SessionState(
      ready: true,
      token: signedIn ? 't' : null,
      profile: const {'fullName': 'Ayşe Yılmaz', 'isProfileCompleted': true},
      sites: roles == null ? const [] : [SiteRef('s1', 'Çınar Sitesi', roles, 40)],
      siteId: roles == null ? null : 's1',
    );

/// 15.12.2026 (mobil Faz 0): role tabs, links that open in the app, the intro, and periods.
void main() {
  group('tabs by role', () {
    List<String> paths(List<int> roles) => tabsFor(_s(roles: roles)).map((t) => t.path).toList();
    test('at most five tabs for every role and mix of roles', () {
      for (final roles in [[Role.manager], [Role.board], [Role.auditor], [Role.owner], [Role.tenant], [Role.staff], [Role.manager, Role.owner], [Role.auditor, Role.tenant]]) {
        expect(tabsFor(_s(roles: roles)).length, lessThanOrEqualTo(5), reason: '$roles');
      }
    });
    test('each role gets its daily work', () {
      expect(paths([Role.manager]), ['/', '/borclular', '/tahsilat', '/talepler', '/daha-fazla']);
      expect(paths([Role.auditor]), ['/', '/raporlar', '/daha-fazla']);
      expect(paths([Role.owner]), ['/', '/odemeler', '/talepler', '/duyurular', '/hesap']);
      expect(paths([Role.staff]), ['/', '/ziyaretciler', '/kargolar', '/talepler', '/hesap']);
    });
    test('the manager sees tickets (they were hidden before)', () => expect(paths([Role.manager]), contains('/talepler')));
    test('a manager who also lives there finds their own payments under Daha fazla', () {
      final sections = moreFor(_s(roles: [Role.manager, Role.owner]));
      expect(sections.expand((s) => s.$2).map((i) => i.path), contains('/odemeler'));
      expect(sections.expand((s) => s.$2).map((i) => i.path), isNot(contains('/tahsilat')));   // already a tab
    });
    test('only managers get messages, members and settings', () {
      final board = moreFor(_s(roles: [Role.board])).expand((s) => s.$2).map((i) => i.path).toList();
      expect(board, isNot(contains('/mesaj')));
      expect(board, isNot(contains('/ayarlar')));
      final manager = moreFor(_s(roles: [Role.manager])).expand((s) => s.$2).map((i) => i.path).toList();
      expect(manager, containsAll(['/mesaj', '/uyeler', '/ayarlar']));
    });
  });

  group('links open in the app', () {
    test('verification, reset and payment links keep their parameters', () {
      expect(mobileRoute('https://onalsitetakip.com/eposta-dogrula?userId=u&token=t'), '/eposta-dogrula?userId=u&token=t');
      expect(mobileRoute('https://onalsitetakip.com/sifre-yenile?email=a%40b.com&token=t'), '/sifre-yenile?email=a%40b.com&token=t');
      expect(mobileRoute('https://onalsitetakip.com/o/abcdefghjkmn'), '/o/abcdefghjkmn');
      expect(mobileRoute('https://onalsitetakip.com/o/abcdefghjkmn?odeme=7'), '/o/abcdefghjkmn?odeme=7');
    });
    test('anyone may open them, signed in or not', () {
      for (final s in [_s(signedIn: false), _s(roles: [Role.tenant])]) {
        expect(redirectFor(s, Uri.parse('/o/abcdefghjkmn')), isNull);
        expect(redirectFor(s, Uri.parse('/eposta-dogrula?userId=u&token=t')), isNull);
        expect(redirectFor(s, Uri.parse('/sifre-yenile?email=e&token=t')), isNull);
      }
    });
    test('the intro comes first for a new phone, once', () {
      expect(redirectFor(_s(signedIn: false), Uri.parse('/giris'), introSeen: false), '/tanitim');
      expect(redirectFor(_s(signedIn: false), Uri.parse('/tanitim'), introSeen: false), isNull);
      expect(redirectFor(_s(signedIn: false), Uri.parse('/giris')), isNull);
      expect(redirectFor(_s(roles: [Role.owner]), Uri.parse('/tanitim')), '/');
    });
    test('the More screen and announcements are open to every role', () {
      expect(redirectFor(_s(roles: [Role.auditor]), Uri.parse('/daha-fazla')), isNull);
      expect(redirectFor(_s(roles: [Role.staff]), Uri.parse('/duyurular')), isNull);
      expect(redirectFor(_s(roles: [Role.tenant]), Uri.parse('/borclular')), '/');
    });
  });

  group('periods', () {
    test('a month is a one-month range with its period key', () {
      final p = PeriodRange.month(2026, 10);
      expect((p.fromIso, p.toIso, p.label, p.periodKey), ('2026-10-01', '2026-10-31', 'Ekim 2026', '2026-10'));
      expect(PeriodRange.month(2026, 2).toIso, '2026-02-28');
    });
    test('a quarter or a year has no period key', () {
      expect(PeriodRange.quarter(2026, 4).fromIso, '2026-10-01');
      expect(PeriodRange.quarter(2026, 4).toIso, '2026-12-31');
      expect(PeriodRange.year(2026).periodKey, isNull);
    });
  });
}
