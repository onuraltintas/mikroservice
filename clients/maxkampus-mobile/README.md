# maxkampüs mobil (veli, öğretmen, kurum sahibi)

Plan: `docs/MAXKAMPUS_VELI_PLANI.md` (Aşama 6, mobil) ve `docs/MAXKAMPUS_MOBIL_PERSONEL_PLANI.md` (öğretmen ve kurum sahibi). Paket adı: `com.onalyazilim.maxkampus`.
Yapı maxkoç uygulamasından (`clients/coaching-mobile`) alındı; kod paylaşılmaz, kopyalanıp uyarlandı.

```
flutter pub get
flutter analyze --no-fatal-infos
flutter test
flutter run --dart-define=API_BASE_URL=http://10.0.2.2:5000
```

- Sunucu adresi verilmezse uygulama `https://maxkampus.com` adresine bağlanır.
- `CourseGuardian`, `CourseTeacher` ve `CourseInstitutionOwner` rolleri girer; öğrenci hesabı açıklamayla geri çevrilir.
  Öğretmen mi kurum sahibi mi olduğu, seçili kurumdaki üyelikten (`/me/memberships`) belirlenir.
- Oturum maxkampüs'ün kendi yenileme çerezini (`eduplatform_course_management_refresh`) kullanır; diğer ürünlerin oturumundan ayrıdır.
- Canlıda giriş için Firebase App Check gerekir. `config/firebase.example.json` dosyasını `config/firebase.json` olarak
  kopyalayın, MaxKampüs Firebase projesinin değerlerini doldurun ve `--dart-define-from-file=config/firebase.json` ekleyin. Bu dosya depoya girmez.
  Sunucuda kimlik servisinin `AppCheck:AppIds` listesine bu uygulamanın Firebase app id'si eklenmelidir.
- **Mağaza dışı test APK'sı:** Google Play'den kurulmayan uygulamaya Play Integrity kefil olmaz. Firebase konsolunda
  App Check > uygulama > *Hata ayıklama jetonlarını yönet* ile bir jeton oluşturup `config/firebase.json` içindeki
  `APP_CHECK_DEBUG_TOKEN` alanına yazın, sonra `flutter build apk --release --dart-define-from-file=config/firebase.json`.
  Bu jetonla derlenen APK'yı yalnızca denemecilere verin; jetonu konsoldan silmek o APK'ların girişini kapatır.
  Mağaza paketinde bu alan boş bırakılır.
- Sunucuda: maxkampüs, maxkoç'la aynı Firebase projesinde ikinci Android uygulamasıdır. Kimlik servisi için `.env`'deki
  `APP_CHECK_MAXKAMPUS_ANDROID_APP_ID` bu uygulamanın app id'sidir (`APP_CHECK_PROJECT_NUMBER` ortak).
- Telefon bildirimleri Firebase ayarları verilince açılır. Bildirim servisinde `maxkampus` uygulamasının Firebase projesi
  sistem yöneticisi panelinden girilmelidir. Firebase ayarı yoksa uygulama bildirimsiz çalışır; uygulama içi bildirimler ve e-posta etkilenmez.
- Yayın anahtarı `android/key.properties` dosyasından okunur; dosya yoksa derleme deneme anahtarıyla imzalanır.
- Yazı tipi (IBM Plex Sans) uygulamanın içindedir; hiçbir şey Google'dan indirilmez.
- Çocuk bilgileri telefonda saklanmaz: kurum veli bağlantısını kaldırınca telefonda bir kopyası kalmaz.
