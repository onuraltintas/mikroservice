import 'package:flutter_test/flutter_test.dart';
import 'package:site_management_mobile/app/links.dart';
import 'package:site_management_mobile/app/router.dart';
import 'package:site_management_mobile/core/session.dart';

SessionState _s({bool signedIn = true, bool profile = true, List<int>? roles}) => SessionState(
      ready: true,
      token: signedIn ? 't' : null,
      profile: {'fullName': 'Ayşe Yılmaz', 'isProfileCompleted': profile},
      sites: roles == null ? const [] : [SiteRef('s1', 'Çınar Sitesi', roles, 40)],
      siteId: roles == null ? null : 's1',
    );

void main() {
  group('redirectFor', () {
    test('waits on the splash until the session is ready', () {
      expect(redirectFor(const SessionState(), Uri.parse('/talepler')), '/acilis?to=%2Ftalepler');
      // Once ready the remembered address is opened (and checked again).
      expect(redirectFor(_s(roles: [Role.tenant]), Uri.parse('/acilis?to=%2Ftalepler')), '/talepler');
      expect(redirectFor(_s(roles: [Role.tenant]), Uri.parse('/acilis')), '/');
      expect(redirectFor(_s(signedIn: false), Uri.parse('/acilis?to=%2Fodemeler')), '/odemeler');
    });
    test('guests go to sign-in but may open an invitation', () {
      final s = _s(signedIn: false);
      expect(redirectFor(s, Uri.parse('/odemeler')), '/giris');
      expect(redirectFor(s, Uri.parse('/kayit')), isNull);
      expect(redirectFor(s, Uri.parse('/davet/abc')), isNull);
    });
    test('profile first, then a site', () {
      expect(redirectFor(_s(profile: false, roles: [Role.tenant]), Uri.parse('/')), '/profil-tamamla');
      expect(redirectFor(_s(), Uri.parse('/')), '/katil');
      expect(redirectFor(_s(), Uri.parse('/hesap')), isNull);
    });
    test('management screens are for the board only', () {
      final tenant = _s(roles: [Role.tenant]);
      expect(redirectFor(tenant, Uri.parse('/havaleler')), '/');
      expect(redirectFor(tenant, Uri.parse('/raporlar')), '/');
      expect(redirectFor(tenant, Uri.parse('/odemeler')), isNull);
      final auditor = _s(roles: [Role.auditor]);
      expect(redirectFor(auditor, Uri.parse('/raporlar')), isNull);
      expect(redirectFor(auditor, Uri.parse('/tahsilat')), '/');
      final board = _s(roles: [Role.board]);
      expect(redirectFor(board, Uri.parse('/havaleler')), isNull);
      expect(redirectFor(board, Uri.parse('/mesaj')), '/');
      expect(redirectFor(_s(roles: [Role.manager]), Uri.parse('/mesaj')), isNull);
    });
    test('signed-in users leave the sign-in page', () {
      expect(redirectFor(_s(roles: [Role.owner]), Uri.parse('/giris')), '/');
    });
  });

  test('web links map to app routes', () {
    expect(mobileRoute('/panel/odemeler'), '/odemeler');
    expect(mobileRoute('https://onalsitetakip.com/panel/odeme-sonuc?odeme=42'), '/odeme-sonuc?odeme=42');
    expect(mobileRoute('/panel/yonetim/odeme-bildirimleri'), '/havaleler');
    expect(mobileRoute('https://onalsitetakip.com/davet/tok'), '/davet/tok');
    expect(mobileRoute('/panel/bilinmeyen'), '/');
    expect(mobileRoute(null), isNull);
  });
}
