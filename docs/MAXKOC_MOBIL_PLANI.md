# maxkoç mobil uygulama planı

Durum: ekran kapsamı ve Aşama 0 onaylandı (17.12.2026); Aşama 2 tamamlandı, Aşama 3 ve 4'ün ekranları `clients/coaching-mobile` içinde hazır (gerçek sunucu ve telefonla denenmedi).

## Özet

- Öğrenci ve veli için tek bir Flutter uygulaması (Android ve iOS). Kullanıcı girişten sonra kendi rolünün ekranlarını görür.
- Öğretmen sonraki aşamadadır. Kurum yönetimi web'de kalır.
- Uygulama mevcut koçluk API'lerini kullanır; yeni bir mobil sunucu yazılmaz.
- Uygulamadan önce sunucuda iki iş gerekir: **mobil giriş** ve **koçluk için anlık bildirim**.
- İlk sürümde kayıt ve satın alma yoktur; ikisi de web'de yapılır.

## Bugünkü durum

| Konu | Durum | Kaynak |
|---|---|---|
| Koçluk API'leri | Öğrenci ve veli ekranlarının verisi hazır | `services/coaching-service/Coaching.API/Controllers` |
| Oturum yenileme | Çerezle çalışıyor; Site Takip uygulaması aynı yolu kullanıyor | `clients/site-management-mobile/lib/core/api.dart` |
| Giriş koruması | Web reCAPTCHA ile, mobil uygulama Firebase App Check ile doğrulanır; App Check canlıda açık (18.12.2026) | `Identity.API/Security/AppCheckSecurity.cs` |
| Anlık bildirim altyapısı | Var: cihaz kaydı, ürün başına Firebase projesi, gönderim kuyruğu | `Notification.API/Controllers/PushController.cs` |
| Koçluk bildirimlerinin telefona gitmesi | Var (Aşama 1 ve 5); maxkoç Firebase projesi `maxkoc-85014` | `Notification.Application/Services/CoachingPushTexts.cs` |
| Hesap silme | Uygulama içinde başlatılamıyor; kullanıcı KVKK adresine yönlendiriliyor (karar 17.11.2026) | `account-erasure-note.component.ts` |
| Siteyi telefona ekleme | Aşama 0 ile eklendi (17.12.2026) | `clients/admin-panel/src/server-site.ts` |

Canlı ayarlar `.env` içinde: `AUTH_RECAPTCHA_ENABLED` (web) ve `APP_CHECK_ENABLED`, `APP_CHECK_PROJECT_NUMBER`, `APP_CHECK_ANDROID_APP_ID` (mobil).

## İlk sürümün ekranları

### Öğrenci (alt menüde 5 sekme)

| Sekme | İçerik | API |
|---|---|---|
| Bugün | Günün görevleri, yaklaşan seans ve ödevler; görevi tamamlama | `coaching/students/me/today`, `coaching/study-planning/daily-agenda`, `.../plans/{id}/tasks/{taskId}/completion` |
| Plan | Haftalık program; görevi tamamlama, atlama, ilerleme girme | `coaching/study-planning/plans` |
| Ödevler | Liste, ayrıntı, kamerayla teslim, not ve geri bildirim | `assignments` |
| Mesajlar | Öğretmenle yazışma, dosya ekleme | `coaching/messages` |
| Ben | Denemeler (sonuç girme dahil), hedefler, seanslar, bildirimler, ayarlar | `exams`, `goals`, `sessions`, `notifications` |

### Veli (alt menüde 4 sekme)

| Sekme | İçerik | API |
|---|---|---|
| Çocuklarım | Çocuk seçimi, haftanın özeti, plana uyum, plan | `coaching/parents/me/children/{studentId}/week`, `/adherence`, `/plan`, `/weekly-review` |
| Mesajlar | Öğretmen ve kurumla yazışma | `coaching/messages` |
| Duyurular | Kurum duyuruları | `coaching/parents/me/announcements` |
| Ben | Ücretler (yalnızca görüntüleme), bildirim tercihleri, hesap | `coaching/finance/children/{studentId}`, `notifications/preferences` |

Veli yalnızca çocuğun paylaştığı bilgileri görür; bu kural sunucuda uygulanıyor ve değişmez.

### İlk sürümde olmayanlar (web'de kalır)

Kayıt, veli bağlantısı kurma, plan sihirbazı, takvimde sürükleyerek düzenleme, haftalık değerlendirmenin doldurulması,
satın alma, sözleşme onayı, veri indirme.

## Teknik yaklaşım

- **Yer:** `clients/coaching-mobile`. Paket adı önerisi: `com.onalyazilim.maxkoc`. Bildirim anahtarı: `maxkoc`.
- **Yapı:** Site Takip uygulamasıyla aynı paketler (Riverpod, go_router, Dio, Firebase Messaging). Giriş, ağ, bildirim ve
  dosya seçme kodu oradan uyarlanır. Ortak paket ancak ikinci uygulama çalıştıktan sonra ayrılır; şimdiden ayırmak Site
  Takip'i riske atar.
- **Tasarım:** `eduivme-design` kurallarındaki maxkoç renkleri ve yazıları; açık tema varsayılan, koyu tema seçilebilir.
- **İnternetsiz kullanım:** Son görülen Bugün, Plan ve Ödevler okunur; değişiklik yapmak internet ister.
- **Güvenlik:** Oturum bilgisi cihazın güvenli alanında tutulur. Telefon bildiriminde mesaj metni, not veya ücret yazmaz;
  yalnızca "Yeni mesajın var" gibi genel bir metin çıkar.
- **Çocuk verisi:** Reklam ve davranış izleme eklenmez.
- **CI:** Site Takip mobil işinin kopyası; yalnızca `clients/coaching-mobile` değişince çalışır.

## Aşamalar

Her aşama ayrı PR'dır. Büyüklükler birbirine göredir.

### Aşama 0: Siteyi telefona eklenebilir yapmak (küçük) — kodu yazıldı

- maxkoç adı, simgesi ve tanım dosyası; yalnızca maxkoc.com ve veli.maxkoc.com adreslerinde.
- **Bitti sayılır:** Android ve iPhone'da ana ekrana eklenen maxkoç kendi simgesiyle, tam ekran açılır; eduivme.com değişmez.

### Aşama 1: Sunucu hazırlığı (orta)

- **Mobil giriş:** reCAPTCHA yerine Firebase App Check ile uygulama doğrulaması. Web'deki koruma aynen kalır; doğrulaması
  olmayan istek reddedilir; deneme sınırı korunur.
- **Anlık bildirim kanalı:** Bildirim tercihlerine "Telefon bildirimi" eklenir. Ödev, mesaj, duyuru ve seans bildirimleri
  kullanıcının tercihine göre gönderilir. Gece 22.00–08.00 arasındakiler sabaha kalır.
- **Çıkış ve silme:** Çıkışta cihaz kaydı silinir. KVKK silmesi cihaz kayıtlarını zaten kapsıyor; koçluk için testi eklenir.
- **En düşük sürüm:** Sunucu eski uygulamaya "güncelleyin" diyebilir.
- **Bitti sayılır:** Giriş yalnızca doğrulanmış uygulamadan yapılır; tercihi kapalı kullanıcıya bildirim gitmez; aynı olay
  iki kez bildirim üretmez.

### Aşama 2: İskelet ve giriş (orta)

- Proje, tema, e-posta ve şifreyle giriş, şifremi unuttum, role göre menü, oturum yenileme, hata ve boş durumlar, CI.
- **Kod hazır (17.12.2026):** `clients/coaching-mobile`.
- **Canlıda denendi (18.12.2026):** App Check açık; öykünücüden gerçek veli hesabıyla canlı sunucuya giriş yapıldı, sahte doğrulama reddedildi.
- **Bitti sayılır:** Öğrenci ve veli gerçek telefonda girer, uygulamayı kapatıp açınca oturumu sürer.

### Aşama 3: Öğrenci (büyük)

- Sırayla: Bugün ve Plan, Ödevler (kamerayla teslim dahil), Denemeler (sonuç girme dahil), hedefler ve seanslar.
- **Bitti sayılır:** Öğrenci web'e girmeden gününü görür, görevini tamamlar, ödevini teslim eder ve deneme sonucunu girer; aynı veri web'de görünür.
- **Yapılanlar (17.12.2026):** Bugün, Plan, Ödevler, Denemeler, Hedefim ve Seanslar. Son görülen bilgiler internetsiz de okunur, değişiklik için internet gerekir.
- **Web'de kalanlar:** plan oluşturma, hedef okul ya da bölüm seçme, derslere göre girilmiş deneme sonucunu düzenleme, ertelenen iş kararları.
- **Kalan deneme:** gerçek telefon ve gerçek hesapla bir gün boyunca kullanım; aynı verinin web'de göründüğünün kontrolü.

### Aşama 4: Veli (orta)

- Çocuklarım, haftanın özeti, duyurular, ücretler, bildirim tercihleri.
- **Bitti sayılır:** İki çocuğu olan veli aralarında geçebilir; paylaşımı kapatılan çocuğun bilgisi görünmez.
- **Yapılanlar (17.12.2026):** Çocuklarım, çocuğun haftası, haftalık planı, son haftaları, öğretmen değerlendirmesi ve ödevleri; Duyurular; Ücretler (yalnızca görüntüleme); Bildirim tercihleri (öğrencide de var).
- Çocuğa ait bilgiler telefona kaydedilmez; bu yüzden internetsiz görünmez, paylaşım kapanınca telefonda kopya kalmaz.
- **Web'de kalanlar:** veli kodu girme ve bağlantı kaldırma, çocuğun denemeleri, hedefi, kaynakları ve seans listesi, Hızlı Okuma ve maxöğren özetleri.
- **Canlıda denendi (18.12.2026):** tek çocuklu test veli hesabıyla çocuğun sayfası, geçmiş haftalar, duyurular, ücretler, bildirimler ve tercihler.
- **Kalan deneme:** iki çocuklu veli hesabı.

### Aşama 5: Mesajlar ve anlık bildirim (orta)

- Yazışma, dosya ekleme, bildirime dokununca ilgili ekranın açılması, okunmamış sayısı.
- **Bitti sayılır:** Uygulama kapalıyken gelen bildirim doğru ekranı açar; çıkış yapan telefona bildirim gelmez.
- **Yapılanlar (17.12.2026):** Yazışma listesi, yeni yazışma, mesaj ve dosya gönderme (mesaj başına 5 dosya, dosya başına 10 MB), eski mesajlar, okunmamış sayısı; Bildirimler listesi; telefon bildirimi (girişten sonra izin ve kayıt, dokununca ilgili ekran, çıkışta kaydın silinmesi).
- Açık yazışma 20 saniyede bir yenilenir; bildirim gelirse hemen. Mesajlar telefona kaydedilmez, internetsiz görünmez.
- **Firebase (18.12.2026):** proje `maxkoc-85014`; hizmet hesabı yönetim panelinde (Bildirimler, Push). Uygulama `config/firebase.json` ile derlenir (depoya girmez).
- **Canlıda denendi (18.12.2026):** öğretmene ve kuruma mesaj, fotoğraf eki gönderme ve açma, internetsiz gönderme; uygulama kapalıyken öğretmen yanıtı telefona bildirim olarak geldi, dokununca ilgili yazışma açıldı.
- **Bildirim metni (karar 18.12.2026):** mesaj bildirimi gönderenin adını söyler ("Ahmet Keke sana mesaj gönderdi."); mesajın içeriği, not ve tutar telefonda görünmez.

### Aşama 6: Deneme ve mağaza (orta)

- Küçük bir öğrenci ve veli grubuyla kapalı deneme (Google Play kapalı test, TestFlight).
- Erişilebilirlik, büyük yazı, küçük ekran ve yavaş internet kontrolü.
- Mağaza metinleri, ekran görüntüleri, gizlilik formları, inceleme için deneme hesabı.
- **Bitti sayılır:** Denemede veri kaybı ve giriş hatası kalmaz; iki mağaza da onay verir.
- **Hazırlanan (17.12.2026):** Mağaza metinleri, görseller, veri güvenliği taslağı ve sıradaki adımlar: [MAXKOC_MAGAZA.md](MAXKOC_MAGAZA.md). Ben ekranına gizlilik metinleri ve hesap silme yolu eklendi.
- **Bekleyen:** mağaza hesapları, yayın anahtarı, gerçek telefonda kapalı deneme, iPhone derlemesi. Play hesabı açılınca imzalama anahtarının SHA-256'sı Firebase'e eklenir.

### Sonraki sürüm

Öğretmen ekranları (öğrenci takibi, ödev değerlendirme, mesaj), mobil kayıt, Google ve Apple ile giriş, haftalık değerlendirme.

## Riskler

| Risk | Önlem |
|---|---|
| Mağaza, hesap silmenin uygulamadan başlatılmasını isteyebilir | İlk sürümde kayıt yok; yine de "silme talebi gönder" düğmesi önerilir (Karar 3) |
| Uygulamada ücretli abonelik satmak mağaza komisyonu ve kuralları getirir | Uygulamada satın alma ve satın almaya yönlendiren bağlantı yok |
| Google ile giriş eklenirse Apple eşdeğer bir seçenek isteyebilir | İlk sürümde yalnızca e-posta ve şifre |
| Yalnızca Google ile kayıt olmuş kullanıcının şifresi olmayabilir | Girişte "şifre belirle" yolu gösterilir; Aşama 2'de denenir |
| API değişince eski uygulama bozulabilir | En düşük sürüm kontrolü; mobilin kullandığı API'ler için sözleşme testleri |
| 18 yaş altı kullanıcı | Mağazaların çocuk ve aile kuralları yayından önce güncel hâliyle kontrol edilir |

Mağaza kuralları sık değişir; bu tablo genel bilgiye dayanır, Aşama 6'dan önce resmi sayfalardan doğrulanmalıdır.

## Senden gereken kararlar

Karar 4 onaylandı. 1, 2 ve 3 için Aşama 2'ye öneriyle başlandı; 3 numaralı düğme henüz yapılmadı.

| # | Karar | Öneri |
|---|---|---|
| 1 | Tek uygulama mı, öğrenci ve veliye ayrı mı? | Tek uygulama: tek mağaza kaydı, tek bakım |
| 2 | Önce Android mi, ikisi birden mi? | Kod ortak; önce Android kapalı denemesi, ardından iOS |
| 3 | Uygulamada "hesap silme talebi" düğmesi olsun mu? (17.11.2026 kararını değiştirir) | Evet: düğme talep açar, silmeyi yine yönetim onaylar |
| 4 | Telefon bildirimi varsayılan açık mı? | Mesaj, ödev ve seansta açık; duyuruda da açık, kullanıcı kapatabilir |

## Senin açman gereken hesaplar

- Google Play geliştirici hesabı ve Apple Developer üyeliği (Site Takip için açıldıysa aynısı kullanılabilir).
- ~~maxkoç için ayrı bir Firebase projesi~~ açıldı (18.12.2026).
- iOS derlemesi için bir Mac ya da macOS çalıştıran bir CI.
