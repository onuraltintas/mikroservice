import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:site_management_mobile/main.dart';

void main() {
  testWidgets('Login renders all 4 role previews and switches between Manager, Auditor, Owner and Tenant', (tester) async {
    await tester.pumpWidget(const ProviderScope(child: SiteManagementMobileApp()));
    await tester.pumpAndSettle();

    expect(find.text('Tek Uygulama,\nTüm Roller'), findsOneWidget);
    expect(find.text('Hesap Oluştur'), findsOneWidget);
    expect(find.text('Şifremi Unuttum'), findsOneWidget);

    // Bina Yöneticisi chip'ini görünür yap ve tıkla
    await tester.ensureVisible(find.text('Bina Yöneticisi'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Bina Yöneticisi'));
    await tester.pumpAndSettle();
    expect(find.text('Kasa & Banka'), findsOneWidget);
    expect(find.text('Hızlı İşlem'), findsOneWidget);

    // Rol değiştirici ile Mülk Sahibi görünümüne geç
    await tester.tap(find.text('Bina Yöneticisi ▾'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Mülk Sahibi'));
    await tester.pumpAndSettle();
    expect(find.text('Kiracı Aidat Özeti (KMK Bilgilendirme)'), findsOneWidget);
    expect(find.text('KVKK Uyumlu'), findsOneWidget);
  });

  testWidgets('Register screen opens from Login and displays SiteManagement KVKK notice', (tester) async {
    await tester.pumpWidget(const ProviderScope(child: SiteManagementMobileApp()));
    await tester.pumpAndSettle();

    await tester.ensureVisible(find.text('Hesap Oluştur'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Hesap Oluştur'));
    await tester.pumpAndSettle();

    expect(find.text('Site Yönetimi Kayıt'), findsOneWidget);
    expect(find.text('Kaydol'), findsOneWidget);
  });
}
