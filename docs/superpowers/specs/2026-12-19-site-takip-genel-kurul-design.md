# Site Takip — Genel kurul modülü (tasarım)

Tarih: 19.12.2026 · Durum: kullanıcı onayladı (19.12.2026) · Ürün: Site Takip (`site-management-service`, `clients/site-management`, `clients/site-management-mobile`)

## 1. Amaç ve neden

Site yöneticisi her yıl genel kurul evrakını (çağrı yazısı, teslim listesi, hazirun cetveli, vekâletname, tutanak) elle hazırlıyor. Modül bu evrakı sistemdeki daire, malik ve arsa payı verisinden üretir. Toplantıyı da (katılım, vekâlet, oylama) sistemde yürütmeyi mümkün kılar.

Bir amaç daha var: çağrının her malike ulaştığını hem platform kaydıyla hem elden teslim imzasıyla kanıtlayabilmek.

Bu modülün ilk gerçek kullanımı Bulvar 1071 Sitesi G-H Blok'un 04.01.2027 olağan genel kurulu (2. toplantı 11.01.2027). Bu toplantının teslim listesi şimdilik modül dışında, elle üretildi.

## 2. Hedefler

1. **Toplantı kaydı:** Tür (olağan / olağanüstü), 1. toplantı tarih-saat-yer, 2. toplantı tarih-saat-yer, gündem maddeleri. Standart maddeler hazır gelir, düzenlenebilir.
2. **Çağrı yazısı PDF'i.**
3. **Çağrıyı platformdan gönderme:** uygulama bildirimi, e-posta, SMS. Alıcılar varsayılan olarak kat malikleri, kiracılar isteğe bağlı olarak eklenir. Kime hangi kanaldan gittiği kaydedilir.
4. **Teslim imza listesi PDF'i:** Elden dağıtım için. Platformdan alanlar bir sütunda gösterilir.
5. **Hazirun cetveli PDF'i:** Toplantıda imzaya açılan katılım listesi.
6. **Vekâletname örneği PDF'i.**
7. **Toplantı günü:** Katılım ve vekâlet işaretlenebilir, yeter sayı (kişi ve varsa arsa payı) ekranda görünür.
8. **Oylama:** Katılım işaretlendiyse kişi kişi oylanır, herkes "kabul" ile başlar. İşaretlenmediyse her madde için kabul, ret ve çekimser sayıları elle girilir.
9. **Karar metinleri ve tutanak PDF'i:** Tutanakta imza bölümü bulunur. Yönetim defterine yapıştırılmak üzere basılır.
10. **Kararları yayınlama:** Sakinlere (mevcut duyuru altyapısıyla) yayınlanır, uygulamada okunur.
11. **Mobil:** Yönetici toplantıyı görür, katılım ve oylamayı işaretleyebilir, belgeleri paylaşabilir. Sakin çağrıyı ve yayınlanan kararları görür.

## 3. Hedef olmayanlar

- **E-imza ve uzaktan oylama yok.** İmzalar kâğıt üzerinde.
- **Noter onaylı karar defterinin yerine geçmiyor.** Sistem metni ve çıktıyı üretir.
- **Hukuki geçerlilik denetimi yok.** Sistem yeter sayı ve çoğunluğu hesaplar ve gösterir, ama hiçbir kararı engellemez.
- **İşletme projesi ve borç ihtarnamesi kapsam dışı.** Sonraki bir iş.
- **Daireye "boş" işareti kapsam dışı.**

## 4. Anti-hedefler (çalışsa bile başarısızlık sayılacak durumlar)

- **Adımlar zorunlu olmamalı.** Herhangi bir adım bir sonrakini engellerse başarısızlıktır. Katılım işaretlenmeden tutanak alınabilmeli, platformdan gönderilmeden teslim listesi basılabilmeli.
- **Görünmeyen şey kesin gösterilmemeli.** Arsa payı girilmemiş sitede pay sütunları veya "arsa payı çoğunluğu sağlandı" gibi ifadeler görünmemeli.
- **Kişisel veri sızmamalı.** Sakinlerin gördüğü tutanakta başkalarının telefon ve e-postası yer almamalı.

## 5. Kurallar (kullanıcıyla kararlaştırıldı)

- **Alıcılar:** Çağrı varsayılan olarak kat maliklerine gider. Kiracılar gönderim sırasında seçilebilir ve bilgi amaçlıdır; hazirun cetvelinde ve oylamada yer almazlar.
- **Arsa payı sütunu:** Sitede hiçbir dairenin arsa payı girilmemişse (`LandShareRatio = 0`) pay sütunu hiçbir belgede ve ekranda görünmez. Yeter sayı ve çoğunluk yalnızca kişi sayısıyla hesaplanır, bu bir uyarıyla belirtilir. En az bir dairede pay varsa sütun görünür. Payı eksik daireler "—" olarak gösterilir ve ekranda "x dairenin arsa payı eksik" uyarısı çıkar.
- **Tutanaktaki imza bölümü:** Katılım işaretlendiyse yalnızca katılanları ve vekilleri listeler. İşaretlenmediyse tüm malikleri boş imza satırlarıyla basar.
- **Oylama:** Katılım işaretlendiyse kişi kişi (herkes "kabul" başlar), değilse toplam sayı.
- **Ortak alanlar listelerden çıkarılır.** `UnitType.CommonArea` olan daireler hiçbir malik listesine, yeter sayıya ve oylamaya girmez. Bulvar 1071'de G-0 zaten bu türde.
- **Kapsam tüm sitedir.** Toplantının blok sınırı yoktur. Bulvar 1071 kaydı yalnızca G ve H bloklarını içerir.
- **Çağrı zorunlu bildirimdir** (kullanıcı onayı, 19.12.2026). Malikin kapattığı duyuru ayarı çağrıyı engellemez; ödeme bildirimlerindeki `Mandatory` gibi davranır. `NoContact` işaretli kişiler platformdan atlanır; teslim listesinde "platformdan ulaşılamadı, elden teslim edilmeli" olarak işaretlenir.
- **Hesabı olmayan malik için kişiye özel bağlantı** (kullanıcı onayı). E-posta ve SMS'teki bağlantı, giriş gerektirmeyen ve tahmin edilemeyen bir belirteçle çağrı PDF'ini açar. Ödeme bağlantısıyla aynı mantıkta çalışır, toplantı tarihinden 3 ay sonra geçersiz olur. Hesabı olanlar PDF'i uygulamada açar.
- **Birden çok dairesi olan malik** (kullanıcı onayı, hukuki kontrol önerildi):
  - Listeler (teslim, hazirun, katılım) daire dairedir.
  - Yeter sayıda kişi sayısı tekilleştirilir: aynı `IdentityUserId`, yoksa aynı ad + telefon tek kişi sayılır. Arsa payları toplanır.
  - **21.12.2026 değişikliği (KMK md. 31):** Oyda her dairenin bir oyu vardır; hisseli daire tek oy kullanır. Birden çok dairesi olan malikin oyu tüm oyların üçte birini geçemez (kesir atılır, en az 1). Bir vekil 40 ve daha az daireli sitede en fazla 2, daha büyük sitede oyların %5'i kadar malike vekâlet edebilir; aşılırsa katılım ekranında uyarı çıkar, işlem engellenmez.
  - Hisseli dairede birden çok aktif malik varsa daire tek satırdır ve adları " / " ile birleştirilir.

## 6. Yaklaşımlar

1. **Ayrı genel kurul modülü (seçildi).** Toplantı, gündem, katılım, vekâlet, oy ve elden teslim kendi tablolarında tutulur. PDF'ler sunucuda QuestPDF ile üretilir. Gönderim mevcut bildirim altyapısıyla (§7.4), yayın mevcut duyuruyla yapılır.
   - **Neden:** Web ve mobil aynı veriyi ve aynı belgeleri kullanır. Yeter sayı hesabı tek yerde ve test edilebilir. Geçmiş toplantılar arşivlenir.
2. **Belge üretici + tek kayıt (JSON).** Yarı sürede biterdi. Ama katılım ve oy sorgulanamaz, mobilde toplantı yürütmek zorlaşır, sonradan 1'e geçmek yeniden yazmak demektir. Elendi.
3. **PDF'i istemcide üretmek.** Web ve mobilde iki kopya yazmak ve görünüş farkları demek. Elendi.

## 7. Tasarım

### 7.1 Veri modeli (`site-management-service`, yeni migration)

- **`GeneralMeeting`:** `Id`, `PropertyId`, `Kind` (Ordinary/Extraordinary), `Title`, `FirstAt`, `FirstPlace`, `SecondAt?`, `SecondPlace?`, `HeldSession?` (First/Second, toplantı hangi oturumda yapıldı), `Status` (Draft / Called / Held / Closed), `CallText` (çağrı yazısının serbest metni), `ChairName?`, `SecretaryNames?`, `CreatedByUserId`, `CreatedAtUtc`, `UpdatedAtUtc`, `CalledAtUtc?`, `PublishedAnnouncementId?`.
- **`MeetingAgendaItem`:** `Id`, `MeetingId`, `Order`, `Title`, `DecisionText?`, `VoteMode` (None / PerPerson / Totals), `YesCount`, `NoCount`, `AbstainCount` (Totals modunda elle girilir, PerPerson modunda hesaplanır ve saklanır).
- **`MeetingAttendee`:** `Id`, `MeetingId`, `UnitId`, `OccupancyId` (o anki malik kaydı), `OwnerName` (o anki ad, tarihsel doğruluk için kopyalanır), `LandShare` (kopya), `Presence` (Absent / InPerson / ByProxy), `ProxyName?`. Satırlar katılım ilk açıldığında o anki aktif maliklerden oluşturulur.
- **`MeetingVote`:** `MeetingId`, `AgendaItemId`, `AttendeeId`, `Choice` (Yes/No/Abstain). Yalnızca PerPerson modunda.
- **`MeetingDelivery`:** `MeetingId`, `UnitId`, `OccupancyId`, `Channel` (Hand), `DeliveredOn?`, `ReceivedBy?`. Elden teslim isteğe bağlı olarak sisteme de işlenebilir.
- **`MeetingRecipient`:** Platform teslimi için. `MeetingId`, `UnitId`, `OccupancyId`, `UserId?`, `Channels` (push / e-posta / SMS), `SentAtUtc`, `Skipped` (NoContact, iletişim bilgisi yok), `AccessToken` (hesabı olmayanlar için, tekil ve indeksli), `TokenExpiresAt`.
  - *Benim kararım:* Mevcut `MessageLog` bu iş için kullanılmıyor. `Category` alanı 40 karakterle kesiliyor ve bildirim ayarlarıyla eşleştiriliyor. Ayrıca toplu mesajda uygulama kullanıcılarının `UnitId` ve `OccupancyId` alanları boş kalıyor. Gönderim, alıcıyı daire ve malik kaydıyla birlikte bu tabloya yazar.
- **`Announcement`:** Yayınlanan kararın tutanak PDF'ine bağlantı verebilmesi için isteğe bağlı bir `GeneralMeetingId` alanı eklenir.

### 7.2 Hesaplar (saf, birim testli)

- **Arsa payı biçimi** (*benim kararım*): `LandShareRatio` girildiği gibi yazdırılır. Oranlar toplam paya bölünerek hesaplanır, yüzde olarak da gösterilir. Payda varsayımı yapılmaz.
- **Yeter sayı:** Katılan + vekâletle temsil edilen malik sayısı / toplam malik sayısı. Pay varsa: katılanların arsa payı toplamı / toplam arsa payı. Ekranda "Toplantı yeter sayısı: kişi ✓/✗, arsa payı ✓/✗/—" olarak gösterilir. İkinci toplantıda yeter sayı aranmadığı not edilir. **Sistem hiçbir şeyi engellemez.**
- **Madde sonucu:** Kabul > ret ise "kabul edildi". Pay varsa ayrıca arsa payıyla kabul oranı gösterilir.
- **Kuralların hukuki ifadesi** (hangi oran, ikinci toplantı kuralı) uygulamadan önce bir uzmana doğrulatılmalı. Metinler tek bir yerde (sabitler) tutulur.

### 7.3 Belgeler (sunucuda PDF, A4, Türkçe, mevcut QuestPDF düzeni)

1. **Çağrı yazısı:** Site adı, "Kat Malikleri Kurulu", tür, 1. ve 2. toplantı bilgileri, gündem listesi, serbest metin, yönetici imza alanı.
2. **Teslim imza listesi:** 19.12.2026'da elle üretilen listenin düzeni. Sıra, blok, daire, kat maliki, platformdan (✓ tarih / —), teslim tarihi, teslim alan, imza. Altta tebliğ eden. Sisteme işlenmiş elden teslimler dolu basılır.
3. **Hazirun cetveli:** Sıra, blok, daire, kat maliki, [arsa payı], vekil adı, imza. Altta toplamlar (kişi, [arsa payı]) ve divan imzaları.
4. **Vekâletname örneği:** Tek sayfa, boş alanlı. Malik ve daire bilgisi seçilen daire için doldurulabilir.
5. **Tutanak:** Toplantı bilgileri, hangi oturum, katılım özeti ve yeter sayı, gündem maddeleri ile her maddenin karar metni ve oy sonucu (PerPerson'da ret ve çekimser verenlerin adları), imza bölümü (§5 kuralı), divan imzaları.

### 7.4 Gönderim ve yayın

- **"Çağrıyı gönder":**
  - *Benim kararım:* Kendi alıcı listesiyle gider: aktif malikler, seçilirse kiracılar, ortak alanlar hariç. Mevcut bildirim gönderme altyapısı (`NotificationOperations` içindeki tekil gönderim) `Mandatory = true` ile kullanılır. Toplu mesaj (`Broadcast`, tek hedefli, gövdesi 2000 karakterle sınırlı) kullanılmaz.
  - Mesaj kısa özet ve bağlantıdan oluşur. SMS tek parçadır, bağlantı içerir.
  - Her alıcı `MeetingRecipient`'a yazılır. Gönderim isteğe bağlıdır. Tekrar gönderimde yalnızca önceki gönderimde atlananlar ya da yeni eklenen malikler seçilebilir.
  - Ayrıca bir duyuru açılmaz; "AlsoAnnouncement" benzeri ikinci kayıt olmaz. Sakinler çağrıyı uygulamadaki toplantı özetinden görür.
- **15 gün uyarısı:** 1. toplantıya 15 günden az kaldıysa uyarı gösterilir, engellenmez.
- **"Kararları yayınla":** Kararların kişisel iletişim bilgisi içermeyen özeti, `GeneralMeetingId` dolu tek bir duyuru olarak yayınlanır. Duyuru tutanak PDF'ine bağlantı verir. Yeniden yayınlamak aynı duyuruyu günceller, ikinci bir duyuru açmaz.

### 7.5 Ekranlar

- **Web (yönetici ve yönetim kurulu):** Menüde "Genel kurul". Liste (geçmiş ve taslak toplantılar) → toplantı sayfası, sekmeler:
  - **Bilgiler ve gündem**
  - **Çağrı:** PDF, gönder, teslim durumu, teslim listesi PDF'i, elden teslim işaretleme
  - **Toplantı:** hazirun PDF'i, vekâletname, katılım/vekâlet, yeter sayı
  - **Kararlar:** madde madde metin ve oylama
  - **Tutanak:** PDF, yayınla
  - Denetçi salt okur.
- **Mobil (yönetici):** "Daha fazla → Genel kurul". Toplantı özeti, belgeleri paylaşma, katılım işaretleme ve oylama (toplantı günü telefondan kullanım için). Toplantı oluşturma ve gündem düzenleme web'de kalabilir.
- **Mobil ve web (sakin):** Duyurularda çağrı ve kararlar. Toplantı sayfasının salt okunur özeti (tarih, yer, gündem, PDF'ler).

### 7.6 Yetki

- **Oluşturma, düzenleme, gönderme, işaretleme:** `PropertyRoleSets.Manager`.
- **Okuma:** `Oversight` (yönetim kurulu ve denetçi).
- **Sakinlerin gördüğü:** Yalnızca "Called" ve sonrası durumdaki toplantının bilgileri ve yayınlanmış kararlar.

## 8. Kısıtlar

- **Kod stili:** Mevcut kod düzeni korunur. Kullanıcıya görünen metinler Türkçe, kod yorumları İngilizce.
- **Migration:** Tek, yalnızca ekleyen bir migration.
- **Testler:** Sunucu entegrasyon testleri (`tests/Integration/SiteManagement.IntegrationTests`) ve hesaplar için birim testleri. Mobil için `flutter test`.
- **Canlıya alma:** `site-management-service`, `site-management-web` ve mobil APK.

## 9. İnşa edene kalanlar

- **Ekran ayrıntıları:** Sekme düzeni ve mobil ekranların ayrıntısı.
- **Standart gündem maddelerinin tam metinleri.**
- **Hukuki metinler:** Yeter sayı ve çoğunluk kuralının metni ile birden çok daireli malik kuralı, canlıya almadan önce kullanıcıya hukuki kontrol için hatırlatılır.
