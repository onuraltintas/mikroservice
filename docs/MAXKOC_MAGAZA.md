# maxkoç mobil: mağazaya hazırlık

Plan: [MAXKOC_MOBIL_PLANI.md](MAXKOC_MOBIL_PLANI.md), Aşama 6. Görseller: `clients/coaching-mobile/store/`
(simge, tanıtım görseli ve örnek verilerle çekilmiş 7 ekran görüntüsü).
Google Play kuralları 17.12.2026'da resmî yardım sayfalarından okundu; bağlantılar en altta. Apple tarafı henüz okunmadı.

## Senin yapacakların, sırasıyla

1. **Firebase projesi** (maxkoç için ayrı): Android uygulaması olarak `com.onalyazilim.maxkoc` eklenir, App Check'te Play
   Integrity açılır.
2. Uygulama bilgileri `clients/coaching-mobile/config/firebase.json` dosyasına yazılır (örneği yanında; depoya girmez).
   Hizmet hesabını yönetim panelindeki telefon bildirimi ayarlarına sen girersin.
3. **Canlı sunucu ayarı:** `.env` içinde `APP_CHECK_ENABLED=true`, `APP_CHECK_PROJECT_NUMBER`, `APP_CHECK_ANDROID_APP_ID`. Bunlar girilmeden mobil
   uygulama canlıda giriş yapamaz.
4. **Yayın anahtarı:** aşağıdaki komutla oluşturulur, depo dışında ve yedekli saklanır. `android/key.properties` dosyasına
   `storeFile`, `storePassword`, `keyAlias`, `keyPassword` yazılır. Bu dosya da depoya girmez.
5. **Google Play hesabı.** 13.11.2023'ten sonra açılmış kişisel hesapsa, yayından önce en az 12 denemecinin aralıksız 14 gün
   katıldığı kapalı test şarttır. Kurum hesabı için bu sayfada böyle bir şart yazmıyor.
6. **İnceleme için deneme hesapları:** bir öğrenci, bir veli. Şifreleri yalnızca Play Console'daki "Uygulama erişimi"
   alanına yazılır.

```powershell
keytool -genkeypair -v -keystore maxkoc-release.jks -alias maxkoc -keyalg RSA -keysize 2048 -validity 10000
```

Yayın paketi:

```powershell
flutter build appbundle --release --dart-define-from-file=config/firebase.json
```

## Mağaza metinleri

- **Ad (en çok 30 karakter):** maxkoç: Öğrenci Koçluğu
- **Kısa açıklama (en çok 80):** Çalışma planın, ödevlerin, denemelerin ve öğretmeninle yazışman tek yerde.
- **Gizlilik politikası:** https://maxkoc.com/legal/privacy
- **Kategori:** Eğitim. **Reklam:** yok. **Uygulama içi satın alma:** yok.

**Uzun açıklama**

> maxkoç, öğrencinin çalışmasını düzene koyar, veliye haftanın özetini gösterir.
>
> Öğrenci için
> - Bugün ne çalışacağını gör, bitirdiğini işaretle.
> - Haftalık planına bak, görevini başka güne taşı.
> - Ödevinin fotoğrafını çekip teslim et, öğretmeninin değerlendirmesini oku.
> - Deneme sonucunu gir, netlerinin nasıl değiştiğini izle.
> - Hedefini ve sıradaki seansını gör.
>
> Veli için
> - Çocuğunun haftasını, planını ve ödevlerini gör.
> - Öğretmenin değerlendirmesini ve kurumun duyurularını oku.
> - Ücret ve taksitlerine bak.
>
> İkiniz için
> - Öğretmenle yazış, dosya ekle.
> - Hangi bildirimleri almak istediğini seç.
>
> maxkoç hesabı olan öğrenci ve veliler içindir. Öğretmen ve kurum panelleri web sitesindedir. Uygulamada reklam yoktur.

## Veri güvenliği formu

Taslaktır; göndermeden önce gizlilik politikasıyla karşılaştır. "Toplanan", telefondan sunucuya giden demektir.

| Veri türü | Toplanıyor mu | Amaç |
|---|---|---|
| Ad, e-posta, kullanıcı kimliği | Evet | Hesap ve uygulamanın çalışması |
| Uygulama içi mesajlar | Evet | Öğretmen ve kurumla yazışma |
| Fotoğraf, dosya ve belge | Evet, kullanıcı seçerse | Ödev teslimi, mesaja ek |
| Kullanıcının ürettiği diğer içerik | Evet | Plan işaretleri, deneme sonuçları, notlar |
| Cihaz kimliği (Firebase kurulum ve bildirim kimliği) | Evet | Bildirim, giriş güvenliği |
| Konum, rehber, reklam kimliği, kullanım ölçümü | Hayır | |

- **Aktarımda şifreleme:** Evet, canlı adres HTTPS.
- **Üçüncü tarafla paylaşım:** Reklam ya da ölçüm için yok. Firebase, hizmet sağlayıcı olarak çalışır.
- **Veri silme talebi:** Evet. Ben ekranında ve https://maxkoc.com/legal/kvkk adresinde yolu yazar.

## Karar bekleyen iki konu

1. **Hesap silme.** Google, uygulama içinde hesap açılabiliyorsa ya da uygulama kullanıcıyı kayıt sayfasına gönderiyorsa,
   hem uygulama içi silme yolu hem web bağlantısı ister. Bizde ikisi de yok; giriş ekranı yalnızca hesabın maxkoc.com'da
   olduğunu söyler. Bu yüzden 17.11.2026 kararı (düğme yok, yol gösterilir) korundu. İnceleme itiraz ederse "silme talebi
   gönder" düğmesi gerekir.
2. **Hedef yaş.** 13 yaşından küçük grup seçilirse Google'ın Aile kuralları uygulanır. Bunlardan biri, çocuğun yazışma gibi
   sosyal özellikleri kullanmasını bir yetişkinin açmasıdır; bizde böyle bir adım yok. LGS öğrencilerinin bir bölümü 13
   yaşında ya da daha küçük olabilir. Formda gerçek yaş grubu işaretlenmeli, gerekirse önce veli onayı eklenmelidir.

## Kontroller (17.12.2026)

| Kontrol | Sonuç |
|---|---|
| 360 x 640 ekran, iki kat yazı, açık ve koyu tema | Otomatik testlerde taşma yok; dokunma alanı, etiket ve yazı kontrastı yeterli |
| Yayın derlemesi | Derlendi (57 MB paket, hedef Android 16), öykünücüde açıldı. İzinler: internet, ağ durumu, bildirim; konum, rehber ve depolama izni yok |
| Yavaş ve kesik internet | Öykünücüde: EDGE hızında açılış ve fotoğraf yükleme çalıştı; internet kesilince yazılan mesaj ve ek yerinde kaldı, bağlantı gelince bir kez gitti; Bugün kayıtlı bilgiyi gösterdi |
| Gerçek telefon, gerçek hesap, gerçek bildirim | Denenmedi |
| iPhone | Yapılmadı; Mac ya da macOS çalıştıran bir CI gerekir |

## Kaynaklar

- [Hesap silme](https://support.google.com/googleplay/android-developer/answer/13327111)
- [Hedef API düzeyi](https://support.google.com/googleplay/android-developer/answer/11926878)
- [Yeni kişisel hesaplarda test](https://support.google.com/googleplay/android-developer/answer/14151465)
- [Veri güvenliği formu](https://support.google.com/googleplay/android-developer/answer/10787469)
- [Aile kuralları](https://support.google.com/googleplay/android-developer/answer/9893335)
- [Görseller](https://support.google.com/googleplay/android-developer/answer/9866151), [metin uzunlukları](https://support.google.com/googleplay/android-developer/answer/9859152)
