/// Maps a web link (as notifications and emails carry it) to the app's own route.
String? mobileRoute(String? link) {
  if (link == null || link.isEmpty) return null;
  final uri = Uri.tryParse(link);
  if (uri == null) return null;
  var path = uri.path;
  if (path.startsWith('/panel')) path = path.substring('/panel'.length);
  if (path.isEmpty) path = '/';
  final q = uri.hasQuery ? '?${uri.query}' : '';
  if (path.startsWith('/davet/')) return path;
  // 15.12.2026: e-mail verification, password reset and a personal payment link open in the app as well.
  if (path.startsWith('/o/')) return '$path$q';
  if (path == '/eposta-dogrula' || path == '/sifre-yenile') return '$path$q';
  final ticket = uri.queryParameters['talep'];
  if (path == '/talepler' && ticket != null && ticket.isNotEmpty) return '/talepler/$ticket';
  return switch (path) {
    '/' => '/',
    '/odemeler' => '/odemeler',
    '/odeme-sonuc' => '/odeme-sonuc$q',
    '/duyurular' => '/duyurular',
    '/talepler' => '/talepler',
    '/bildirimler' => '/bildirimler',
    '/yonetim/odeme-bildirimleri' => '/havaleler',
    '/yonetim/tahsilat' => '/tahsilat',
    '/yonetim/odenecekler' => '/odenecekler',
    '/raporlar' => '/raporlar',
    '/yonetim/mesajlar' => '/mesaj',
    _ => '/',
  };
}
