import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:site_management_mobile/app/router.dart';
import 'package:site_management_mobile/core/session.dart';
import 'package:site_management_mobile/ui/kit.dart';

SessionState _s(List<int> roles) => SessionState(
      ready: true, token: 't', profile: const {'fullName': 'Ayşe Yılmaz', 'isProfileCompleted': true},
      sites: [SiteRef('s1', 'Çınar Sitesi', roles, 40)], siteId: 's1');

/// 15.12.2026: receipts and bills as photos or PDFs.
void main() {
  test('a shared receipt gets the extension of what it is', () {
    expect(sniffExtension(Uint8List.fromList('%PDF-1.4'.codeUnits)), '.pdf');
    expect(sniffExtension(Uint8List.fromList([0xFF, 0xD8, 0xFF, 0xE0])), '.jpg');
    expect(sniffExtension(Uint8List.fromList([0x89, 0x50, 0x4E, 0x47])), '.png');
    expect(sniffExtension(Uint8List.fromList([1, 2, 3])), '');
  });
  test('the PDF check goes by the name', () {
    expect(PickedDocument('Dekont.PDF', Uint8List(0)).isPdf, isTrue);
    expect(PickedDocument('dekont.jpg', Uint8List(0)).isPdf, isFalse);
  });
  test('every member may open the shared bills', () {
    for (final r in [Role.tenant, Role.owner, Role.manager, Role.staff]) {
      expect(redirectFor(_s([r]), Uri.parse('/faturalar')), isNull, reason: '$r');
    }
  });
}
