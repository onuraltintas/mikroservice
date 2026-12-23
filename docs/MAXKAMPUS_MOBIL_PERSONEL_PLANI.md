# maxkampüs mobil uygulaması: öğretmen ve kurum sahibi

Durum (23.12.2026): M1 (PR #480), M2 (PR #481), M3 (PR #482), M4 (PR #484), M5 (PR #485) ve M6 kodlandı: öğretmenin Bugün ve Ödevler sekmeleri, bütün personelin Mesajlar sekmesi ve bildirimleri, kurum açtıysa öğretmenin Ben bölümündeki hakedişi, kurum sahibinin Özet, Ödemeler ve Giderler sekmeleri çalışır. Para ekranları telefonun kilidiyle açılır, bir dakikadan uzun ayrılınca yeniden kilitlenir; ayar Ben bölümündedir. Ekran kilidi olmayan telefonda sorulmaz. M4'ün yoklama hatırlatması (`AttendanceMissing`) için önce bildirim servisi, sonra kurs servisi yayına alınır; eski bildirim servisi bu türü tanımaz. M2, kurs servisinin `PUT /workspaces/{id}/lessons/{dersId}/attendance` ucunu içeren sürümünü ister; uygulama ondan önce dağıtılmaz. Kapsamı ve "Kararlar" bölümündeki önerileri kullanıcı 23.12.2026'da kabul etti.

## Amaç

`clients/maxkampus-mobile` bugün yalnızca veliler için. Aynı uygulamaya iki rol daha eklenir:

1. **Öğretmen:** günün dersleri, yoklama, ödev işaretleme, velilerle mesajlaşma, kurum açtıysa kendi hakedişi.
2. **Kurum sahibi (ve bağımsız öğretmen):** günün özeti, geciken ödemeler, ödeme ve gider kaydetme.

**Kapsam dışı, web'de kalır:** ayrıntılı raporlar, Excel ve PDF, kurulum rehberi, kurs/grup/öğrenci tanımları, tekrarlayan ders ekleme, hakediş kuralları, duyuru yazma, e-posta ayarları.

## Bugünkü durum

| Konu | Durum |
|---|---|
| Sunucu uçları | İhtiyacın büyük kısmı hazır; web paneli aynı uçları kullanıyor |
| Personelin girişi | Sunucu girişi reddetmiyor; uygulama, veli olmayan hesabı kendisi geri çeviriyor (`session.dart`, `UserRole { guardian }`) |
| İki adımlı doğrulama | Kod doğrulaması uygulamada hazır; ilk kurulumu isteyen hesap web'e yönlendirilir |
| Mesaj ekranları | Veli için var; personelin uçları ayrı (`/workspaces/{id}/conversations`) |
| Telefon bildirimi | Yeni mesaj ve teslim edilen ödev için metin hazır; dersle ilgili personel bildirimi yok |
| Gezinme | Sekmeler tek role göre sabit (`guardianTabs`) |

## Ekranlar

### Öğretmen
| Sekme | İçerik | Sunucu ucu |
|---|---|---|
| Bugün | Bugünün dersleri, yoklaması bekleyen dersler, başka güne geçiş | `overview`, `lessons?from&to` |
| Ödevler | Ödev listesi, öğrenci öğrenci yaptı / eksik / yapmadı, not, puan | `assignments`, `assignments/{id}/completions` |
| Mesajlar | Yazışmalar, yanıt, veliye yeni mesaj | `conversations` |
| Ben | Hakedişim (kurum açtıysa), bildirim tercihleri, çıkış | `me/pay`, `notifications/preferences` |

**Ders ekranı:** öğrenci listesi, tek dokunuşla geldi / gelmedi / geç kaldı / izinli, "Kalanların hepsi geldi", "Dersi tamamla".
Sunucunun kuralları ekranda anlatılır: ders başlamadan yoklama alınmaz; ders bitmeden ya da yoklaması eksikken tamamlanmaz.

### Kurum sahibi
| Sekme | İçerik | Sunucu ucu |
|---|---|---|
| Özet | Bugünün dersleri, yoklaması bekleyenler, geciken tutar, bu ayın tahsilatı | `overview` |
| Ödemeler | Geciken ve yaklaşan taksitler, ödeme kaydetme, son ödemeler | `finance/installments`, `finance/payments` |
| Giderler | Bu ayın giderleri, gider ekleme | `finance/expenses` |
| Mesajlar | Kurumun yazışmaları | `conversations` |
| Ben | Bildirim tercihleri, çıkış | |

- Ders veren kurum sahibi ve bağımsız öğretmen, derse dokununca aynı yoklama ekranını açar. Ödevler onlara "Ben" bölümünden açılır.
- Birden fazla kurumda çalışan kişi için üstte kurum seçimi vardır; son seçim hatırlanır. Hem veli hem personel olan kişi veli sayfalarıyla başlar, aynı yerden kurum sayfalarına geçer.

## Aşamalar

Her aşama ayrı PR'dır ve öncekinin üstüne kurulur.

### M1. Personel girişi ve gezinme
- `UserRole` yerine hesabın görünümleri: veli, öğretmen, kurum sahibi. Personelin kurumları ve rolü `/me/memberships`'ten okunur.
- İki adımlı doğrulama akışının personel hesabıyla denenmesi (kod hazır, bugüne kadar yalnızca veli hesabı girebiliyordu).
- Role göre sekmeler, kurum seçimi, salt okunur kurum uyarısı.
- Kurumdan çıkarılan öğretmenin ekranı, uygulamaya dönünce kapanır. Personel verisi telefona kaydedilmez.
- **Bitti sayılır:** veli akışı değişmeden çalışır; öğretmen ve kurum sahibi girip boş sekmelerini görür; öğrenci hesabı bugünkü gibi geri çevrilir.

### M2. Öğretmen: dersler ve yoklama
- Bugün sekmesi ve ders ekranı.
- **Sunucuda bir ekleme:** yoklama bugün öğrenci başına bir istek. Yirmi kişilik sınıfta yavaş ve yarım kalabilir; tek istekte bütün sınıfı kaydeden bir uç eklenir. Web'deki uç aynen kalır.
- Bağlantı koparsa işaretler ekranda durur, "Kaydedilmedi, tekrar deneyin" denir. Arka planda kendiliğinden gönderilmez.

### M3. Öğretmen: ödevler
- Ödev listesi ve işaretleme; puan ve not. Virgüllü puan kabul edilir.
- Yeni ödev verme (başlık, açıklama, son gün, grup). Dosya eklemek web'de kalır.

### M4. Personel mesajlaşması ve bildirimler
- Veli ekranları yeniden kullanılır, uçlar role göre değişir. Yeni yazışmada önce öğrenci, sonra veli seçilir.
- Kurum sahibinin öğretmen yazışmasını gerekçe yazarak incelemesi web'de kalır.
- Bildirime dokununca doğru kurumun doğru ekranı açılır.
- **Yeni bildirim:** "Yoklaması alınmamış dersiniz var" (ders bittikten 30 dakika sonra, öğretmene, tercihlerden kapatılabilir). Telefonda ad, tutar ya da mesaj metni görünmez.

### M5. Öğretmenin hakedişi
- Ay seçimi, hakediş / ödenen / kalan, hesabın açıklaması, dersler ve ödemeler. Salt okunur.
- Kurum kapattıysa satır hiç görünmez.
- PR #478'in canlıda olması gerekir.

### M6. Kurum sahibi: özet, ödemeler, giderler
- Özet sekmesi, geciken taksitler ve öğrenci arama.
- **Ödeme kaydetme:** öğrenci, tutar, yöntem, tarih, hangi taksitlere yazılacağı. Kaydetmeden önce özet onaylatılır. Her kayıt telefonda üretilen bir kimlikle gider; bağlantı kopup yeniden denenirse ikinci kez yazılmaz.
- **Gider ekleme:** kategori, tutar, tarih, açıklama, her ay tekrar.
- Yanlış ödemeyi geri alma ve gideri düzeltme ilk sürümde web'de kalır.

### M7. Son kontrol ve test APK'sı
- Bütün roller için ekran testleri, büyük yazı ve küçük ekran, erişilebilirlik.
- Yeni test APK'sı ve gerçek telefonda deneme.

**Sıra:** M1 → M2 → M3 → M4 → M5 → M6 → M7. M5 ve M6, M1'den sonra istenirse öne alınabilir.

## Güvenlik ve gizlilik
- Yetkiyi sunucu verir; uygulama yalnızca ekranı seçer. Kuruma bağlı öğretmen para bilgisi görmez.
- Öğrenci ve para verisi telefonda kalıcı saklanmaz; önbellek hesaba ve kuruma bağlıdır, çıkışta silinir.
- Kurum sahibinin ekranlarında telefon kilidi istenmesi (parmak izi / yüz) kararlara bağlıdır.
- Aydınlatma metninde personelin telefon bildirimi ve cihaz kaydı geçiyor mu, hukukla kontrol edilir.

## Doğrulama
- Uygulama: `flutter analyze`, `flutter test`, Android derlemesi.
- Sunucu eklemeleri (toplu yoklama, yoklama hatırlatması): birim testleri ve CI'daki PostgreSQL testleri.
- Gerçek telefon: her rol için giriş, bir yoklama, bir mesaj, bir ödeme.

## Kararlar

| No | Soru | Karar (23.12.2026) |
|---|---|---|
| M-K1 | Tek uygulama mı, personel için ayrı uygulama mı? | **Tek uygulama.** Kod, Firebase kaydı ve mağaza kaydı bir kez yapılır; ekranlar role göre açılır |
| M-K2 | Öğretmen telefondan yeni ödev verebilsin mi? | **Evet**, dosyasız |
| M-K3 | Bağlantı yokken yoklama alınıp sonra gönderilsin mi? | **İlk sürümde hayır.** İşaretler ekranda kalır, bağlantı gelince elle kaydedilir |
| M-K4 | Kurum sahibi telefondan ödeme geri alabilsin mi? | **İlk sürümde hayır**, web'de |
| M-K5 | Para ekranları için telefon kilidi istensin mi? | **Evet**, kapatılabilir ayar olarak |
| M-K6 | Yoklaması alınmamış ders için öğretmene bildirim gitsin mi? | **Evet**, ders bittikten 30 dakika sonra |
