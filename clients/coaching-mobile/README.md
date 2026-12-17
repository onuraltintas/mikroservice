# maxkoç mobil (öğrenci ve veli)

Plan: `docs/MAXKOC_MOBIL_PLANI.md`. Paket adı: `com.onalyazilim.maxkoc`.

```
flutter pub get
flutter analyze --no-fatal-infos
flutter test
flutter run --dart-define=API_BASE_URL=http://10.0.2.2:5000
```

- Sunucu adresi verilmezse uygulama `https://maxkoc.com` adresine bağlanır.
- Canlıda giriş için Firebase App Check gerekir. `config/firebase.example.json` dosyasını `config/firebase.json` olarak
  kopyala, değerleri doldur ve `--dart-define-from-file=config/firebase.json` ekle. Bu dosya depoya girmez.
- Yayın anahtarı `android/key.properties` dosyasından okunur; dosya yoksa derleme deneme anahtarıyla imzalanır.
- Yazı tipi (IBM Plex Sans) uygulamanın içindedir; hiçbir şey Google'dan indirilmez.
