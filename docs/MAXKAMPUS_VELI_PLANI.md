# MaxKampüs veli paneli, duyuru ve mesajlaşma planı

Durum (18.12.2026): web tarafındaki altı aşama kodlandı; her biri kendi PR'ında, sırayla birleştirilmeyi bekliyor. Flutter veli uygulamasının ilk sürümü de kodlandı (`clients/maxkampus-mobile`); mağazaya çıkması Firebase projesi ve mağaza hesaplarını bekliyor.

| Aşama | Dal / PR | Açma anahtarı (varsayılan kapalı) |
|---|---|---|
| 1 — Duyuru e-postası | `feat/maxkampus-duyuru` / #438 | `CourseManagement:Features:Announcements` |
| 2 — Ödev değerlendirme | `feat/maxkampus-odev-degerlendirme` / #440 | — |
| 3 — Veli hesabı | `feat/maxkampus-veli-hesabi` / #442 | `CourseManagement:Features:GuardianPortal` |
| 4 — Veli paneli | `feat/maxkampus-veli-paneli` / #446 | `GuardianPortal` |
| 5 — Mesajlaşma | `feat/maxkampus-mesajlasma` / #448 | `CourseManagement:Features:Messaging` |
| 6 — Bildirim kanalları (web) | `feat/maxkampus-veli-web` | Mesaj eki: `CourseManagement:Features:MessageAttachments` (virüs tarayıcı açık olmalı) |

## Özet

- İlk iş **duyuru e-postası**. Veli hesabı gerektirmez, bugünkü e-posta altyapısının üzerine kurulur, en hızlı faydayı verir.
- Sonra öğretmen tarafındaki **ödev değerlendirme boşlukları** kapatılır. Böylece veli panelinde gösterilecek veri oluşur.
- Ardından **veli hesabı**, **veli paneli** (web) ve **mesajlaşma** gelir. Mesajlaşma ve duyuru için maxkoç'taki yapı örnek alınır.
- Her yeni özellik bugünkü gibi bir anahtarın (`CourseManagement:Features`) arkasında açılır.
- Kod maxkoç'tan **kopyalanıp uyarlanır**, paylaşılmaz. MaxKampüs kendi veritabanını kullanır (yol haritası, bölüm 2).

## Bugünkü durum

| Konu | Durum | Kaynak |
|---|---|---|
| Veli kaydı | Yalnızca iletişim kaydı (ad, e-posta, telefon); hesap yok | `CourseManagement.Domain/GuardianContact.cs`, `StudentGuardianLink.cs` |
| Veli rolü | Yok; roller Öğrenci, Öğretmen, Sahip | `CourseManagement.Domain/WorkspaceMembership.cs:3` |
| Veliye e-posta | 7 sabit otomatik tür; rıza, susturma ve abonelikten çıkma var | `CourseManagement.Domain/CourseEmail.cs`, `CourseManagement.API/CourseEmails.cs` |
| **Duyuru e-postası** | **Yok.** Elle yazılmış bir metin veliye gönderilemiyor | — |
| Mesajlaşma | Yok | — |
| Ödev puanı ve geri bildirimi | Var, ama öğrenci teslimi gerekiyor; öğrenci portalı kapalı olduğu için kullanılmıyor | `AssignmentEndpoints.cs:177-202`, `CourseManagementFeatures.cs` |
| Yapıldı/yapılmadı notu | Sunucu destekliyor, panel her zaman boş gönderiyor | `staff-portal/.../sections/attendance.component.ts:304` |
| Kurs ürününde bildirim kanalları | Yalnızca uygulama içi; e-posta ve push bağlı değil | `Notification.Application/Services/RecipientNotificationDispatcher.cs:52` |

### maxkoç'ta örnek alınacaklar

| Konu | Kaynak |
|---|---|
| Yazışma (öğretmen–veli, kurum–veli), okundu bilgisi, dosya, kurum incelemesi | `Coaching.Domain/Entities/CoachingMessaging.cs`, `Coaching.Infrastructure/Management/CoachingMessagingService.cs` |
| Kurum duyurusu ve alıcı listesi | `Coaching.Domain/Entities/CoachingAnnouncement.cs`, `CoachingAnnouncementService.cs` |
| Uç noktalar | `Coaching.API/Controllers/CoachingMessagesController.cs` |
| Sınırlar | Mesaj 4000 karakter, mesaj başına 5 dosya, toplu gönderim en fazla 500 kişi, saklama 730 gün |

maxkoç'taki veli bağlantısı (`Identity.Domain/Entities/ParentStudentRelationship.cs`) **MaxKampüs'e uymaz**. O akışta öğrenci kod üretir ve bağlantıyı kendisi onaylar. MaxKampüs'te öğrencilerin çoğunun hesabı yok, öğrenci portalı da kapalı. Bu yüzden veliyi kurum davet etmeli (Aşama 3).

### maxkoç ile aynı olanlar, farklı olanlar

Ekranlar ve akışlar kullanıcıya maxkoç'takiyle aynı görünür. Farklar altyapıda ve kimin neye ulaşabildiğindedir.

| Konu | maxkoç | MaxKampüs | Neden farklı |
|---|---|---|---|
| Velinin sisteme bağlanması | Öğrenci kod üretir, veli kodu girer, öğrenci onaylar (kimlik servisi) | Kurum veliyi e-postasından davet eder; bağlantı kurs servisinde | Öğrencilerin çoğunun hesabı yok, öğrenci portalı kapalı |
| Hesabı olmayan veli | Hiçbir şey almaz | Otomatik e-postaları ve duyuru e-postasını alır | Veli zaten iletişim kaydı olarak var; e-posta altyapısı hazır |
| Duyurunun alıcısı | Yalnızca kurumun, hesabı olan bağlı velileri | Tüm kurum, kurs, grup veya tek öğrenci; veli, öğrenci ya da ikisi | Kursta hedef grup ve kurs bazlı |
| Duyuruyu kim gönderir | Yalnızca kurum yönetimi | Kurum sahibi; öğretmen kendi gruplarına (K1) | Kursta öğretmen grubun sorumlusu |
| Duyurunun ulaşma yolu | Uygulama içi; kişinin tercihine göre e-posta ve push | E-posta (rıza, susturma, abonelikten çıkma ile); hesabı varsa panelde de | Kurs ürününde e-posta dışında kanal bağlı değil |
| Yazışma türleri | Öğretmen–öğrenci, öğretmen–veli, kurum–veli | Öğretmen–veli, kurum–veli | Öğrenci portalı kapalı; açılınca öğretmen–öğrenci eklenebilir |
| Velinin gördüğü | Koçluk, hızlı okuma, maxöğren sekmeleri, plan uyumu, haftalık özet, ödemeler | Ders programı, yoklama, ödevler, duyurular; ödemeler kararla (K5) | Ürünün içeriği farklı |
| Neyin görüneceğine kim karar verir | Öğrenci, ürün bazında gizleyebilir | Kurum (küçük öğrencilerin kursu) | Hesapsız öğrenci karar veremez |
| Veri ve kod | Koçluk veritabanı | Kurs veritabanı; kod koçluktan kopyalanıp uyarlanır | Ürünler ayrı veritabanı kullanır (yol haritası, bölüm 2) |
| Mobil | Flutter uygulaması hazır | Önce web | Aşama 6 |

## Karar bekleyen konular

| # | Soru | Önerim |
|---|---|---|
| K1 | Duyuruyu kim gönderebilir? | Kurum sahibi herkese gönderir. Öğretmen yalnızca kendi gruplarına ve öğrencilerine gönderir |
| K2 | Duyuru abonelikten çıkan veliye gider mi? | Gitmez. Abonelikten çıkma ve öğrenci susturma bugünkü gibi geçerli kalır |
| K3 | Öğrenci teslim etmeden öğretmen puan verebilsin mi? | Evet. Puan ve geri bildirim teslim kaydına değil öğrencinin ödev kaydına yazılsın |
| K4 | Veli hesabı nasıl açılır? | Kurum, velinin kayıtlı e-postasına davet gönderir. Veli hesap açar veya mevcut hesabıyla girer |
| K5 | Veli panelinde ne görünür? | Ders programı, yoklama, ödevler (durum, puan, geri bildirim), duyurular. **Karar (18.12.2026):** borç ve taksitleri yalnızca kurumun "ödeme sorumlusu" olarak işaretlediği veli görür, salt okunur |
| K6 | Öğretmen veliyle doğrudan yazışabilir mi? | Evet, yalnızca kendi öğrencilerinin velileriyle. Kurum sahibi gerekçe yazarak yazışmayı inceleyebilir (maxkoç'taki gibi) |
| K7 | Veli paneli nerede? | Önce web: öğrenci uygulaması (`clients/course-management`) veli görünümüyle genişletilir. Mobil sonraki aşama |
| K8 | Hukuk | Veliye görünürlük, mesaj saklama süresi ve rıza metni yayından önce hukuk onayına gider. **Kodun varsayılanı (18.12.2026):** yazışma son mesajdan 1 yıl sonra dosyalarıyla silinir (`CourseManagement:Messaging:RetentionDays`, 365); hukuk onayı hâlâ gerekli |

## Aşamalar

### Aşama 1 — Duyuru e-postası (veli hesabı gerekmez)

Sunucu (`course-management-service`):
- `CourseAnnouncement` ve `CourseAnnouncementRecipient` varlıkları eklenir.
  - Duyuru alanları: çalışma alanı, gönderen, başlık (120 karakter), metin (4000 karakter), gönderim zamanı.
  - Hedef: tüm kurum, bir kurs, bir grup ya da tek öğrenci.
  - Alıcı: veliler, öğrenci ya da ikisi.
  - Alıcılar gönderim anında listeye kaydedilir.
- `POST /workspaces/{id}/announcements` ve `GET /workspaces/{id}/announcements` uç noktaları eklenir. Duyuru kimliğini ekran üretir, böylece aynı istek iki kez gönderilmez.
- Gönderim bugünkü e-posta kuyruğundan geçer (`CourseEmails.cs`, `CourseManagementEmailRequestedV1`):
  - Sahibin rıza onayı aranır.
  - Abonelikten çıkma ve öğrenci susturma dikkate alınır.
  - E-posta adresi olmayan veli sayılır ve gönderene "e-postası olmayan N veli" diye gösterilir.
- Kötüye kullanımı önlemek için kurum başına günlük duyuru sınırı konur (örneğin 10).
- Her gönderim denetim kaydına (audit) yazılır.

Bildirim servisi:
- E-posta şablonu eklenir. Duyuru metni düz metin olarak, HTML'e dönüştürülmeden gönderilir. E-postada abonelikten çıkma bağlantısı bulunur.

Panel (`staff-portal`):
- "Duyurular" bölümü eklenir: yazma, hedef ve alıcı seçimi, alıcı sayısı önizlemesi, gönderilmiş duyurular listesi.

Testler:
- Birim testleri: varlık kuralları, hedef çözümleme, rıza, abonelikten çıkma ve susturma.
- Uç nokta yetkileri: öğretmen başka grubun öğrencilerine gönderemez.
- Bildirim servisinin e-posta tüketicisi için entegrasyon testi.

### Aşama 2 — Ödev değerlendirme boşlukları

- K3 onaylanırsa: puan ve geri bildirim öğrencinin ödev kaydına (`CourseAssignmentRecipient`) taşınır. Teslim kaydı yalnızca teslim içeriğini tutar. Mevcut veriler bir migration ile aktarılır.
- Panelde puan ve geri bildirim teslim beklenmeden girilebilir.
- Yapıldı/yapılmadı işaretlerken not yazılabilir (`attendance.component.ts:304`).
- Puan kutusu iki ondalığı kabul eder (`homework-files.component.ts:53`).
- İsteğe bağlı: velinin "yapılmadı" e-postası yanında haftalık ödev özeti gönderilir (yeni e-posta türü, kurum açarsa).

### Aşama 3 — Veli hesabı ve giriş

Kimlik servisi:
- `CourseGuardian` rolü eklenir (`JoinCourseManagementCommandHandler.cs` içinde `"Guardian" => "CourseGuardian"`).
- Kurs oturumu açılırken (`OpenCourseManagementSessionCommandHandler.cs:34-41`) bu rol de kabul edilir.

Kurs servisi:
- `GuardianContact` kaydına `UserId` alanı eklenir. Bu alan boş olabilir.
- `GuardianInvitation` eklenir. Öğretmen davetinin benzeridir: tek kullanımlık kod saklanmaz, yalnızca özeti (hash) tutulur, 7 gün geçerlidir, velinin kayıtlı e-postasına gönderilir.
- Davet kabul edilince veli hesabı iletişim kaydına bağlanır. Bağlantıyı kurum kurduğu için ayrıca doğrulanmış sayılır.
- Kurum bağlantıyı kaldırabilir. Kaldırınca velinin erişimi hemen kapanır.
- Yeni anahtar: `GuardianPortal` (varsayılan kapalı).

Testler:
- Velinin yalnızca kendi çocuğunu görmesi; başka kurumun ve başka öğrencinin verisine erişememesi (olumsuz erişim testleri).
- Bağlantı kaldırılınca erişimin kapanması.

### Aşama 4 — Veli paneli (web)

Sunucu (`/me/guardian/...`, yalnızca bağlı ve aktif çocuklar için):
- `children`: çocuk listesi.
- `children/{studentId}/lessons`: ders programı.
- `children/{studentId}/attendance`: yoklama.
- `children/{studentId}/assignments`: ödevler; durum, puan, geri bildirim ve öğretmen notu.
- `announcements`: duyurular ve okundu bilgisi.
- `children/{studentId}/finance`: yalnızca ödeme sorumlusu veli için (K5, Aşama 6'da eklendi).

Arayüz (`clients/course-management`):
- Girişten sonra role göre öğrenci ya da veli görünümü açılır.
- Veli için sekmeler: Çocuklarım, Ödevler, Duyurular, Mesajlar (Aşama 5).

Aşama 1'de gönderilen duyurular, velinin hesabı varsa panelde de görünür. E-posta gitmeye devam eder.

### Aşama 5 — Mesajlaşma

- `CourseConversation`, `CourseMessage`, `CourseMessageAttachment` ve `CourseConversationAccess` eklenir. Model `CoachingMessaging.cs`'ten uyarlanır.
- Yazışma türleri: öğretmen–veli, kurum–veli.
  - Kurum–veli yazışmasında kurumun bütün yöneticileri aynı gelen kutusunu görür.
  - Her yazışma tek bir öğrenci hakkındadır.
- Okundu bilgisi tutulur. Öğretmen birden çok veliye aynı mesajı gönderebilir (en fazla 500 kişi).
- Kurum sahibi gerekçe yazarak yazışmayı inceleyebilir. İnceleme kaydedilir ve iki taraf da incelendiğini görür.
- Dosya eki yalnızca virüs tarayıcısı (ClamAV) açıkken etkinleşir. Bugünkü ödev dosyası kuralları kullanılır.
- Bildirim: uygulama içi bildirim gider. Ayrıca "Yeni mesajınız var" e-postası gider; e-postada mesaj metni bulunmaz.
- Saklama süresi K8 ile belirlenir: son mesajdan 365 gün (maxkoç'ta 730 gün). Hesap silme akışına eklenir.
- Hesabı olmayan veliye mesaj gönderilemez. Panelde "Önce veliyi davet edin" uyarısı gösterilir.

### Aşama 6 — Bildirim kanalları ve mobil

Web kısmı kodlandı (18.12.2026):

- **Veli bildirimleri:** hesabı olan veliye uygulama içi bildirim gider: ders değişikliği ve iptal, yeni ödev, ödev değerlendirmesi, devamsızlık, kurum duyurusu, yeni mesaj. E-postalardaki gibi 10 dakikalık düzeltme süresinden sonra toplanır ve gönderilirken yeniden denetlenir; düzeltilen bir işaret kimseye gitmez (`CourseGuardianNotices.cs`).
- **Seçilebilir kanallar:** veli ve personel her konu için bildirimin panelde, e-postayla ve telefonda gelip gelmeyeceğini seçer (`/api/course-management/notifications/preferences`). Kurumun otomatik e-postaları kendi abonelikten çıkma kuralıyla sürer.
- **Veli paneli:** "Bildirimler" sekmesi (liste, okundu, ayarlar); ödeme sorumlusu için çocuk başına "Ödemeler" sekmesi; mesajlara PDF/JPG/PNG eki.
- **Personel paneli:** veli satırında "Ödeme sorumlusu yap" (yalnızca kurum sahibi) ve "Mesaj yaz"; mesajlara dosya eki; bildirim merkezinde kurs bildirim tercihleri.
- **Telefon bildirimi:** sunucu `maxkampus` uygulaması için hazır (`CoursePushTexts.App`); mobil uygulama gelene kadar telefon seçeneği kapalı görünür.

### Flutter veli uygulaması (`clients/maxkampus-mobile`)

maxkoç uygulamasının yapısı kopyalanıp uyarlandı (kod paylaşılmaz). Paket adı `com.onalyazilim.maxkampus`, bildirim anahtarı `maxkampus`.

- **Giriş:** maxkampüs girişi ve iki adımlı doğrulama; yalnızca `CourseGuardian` rolü girer. Oturum maxkampüs'ün kendi yenileme çereziyle tutulur.
- **Sekmeler:** Öğrenciler (kuruma göre gruplu), Mesajlar, Duyurular, Ben.
- **Öğrenci sayfası:** Program, Yoklama, Ödevler (not, puan, geri bildirim) ve ödeme sorumlusuysa Ödemeler; salt okunur.
- **Mesajlar:** yazışma listesi, yeni mesaj (öğrenci ve alıcı seçimi), yanıt, okundu bilgisi, sunucu açtıysa PDF/JPG/PNG gönderme ve dosya açma.
- **Bildirimler ve tercihler:** uygulama içi bildirim listesi; veliye ait kategorilerde uygulama içi, e-posta ve (Firebase varsa) telefon bildirimi seçimi.
- **Telefon bildirimi:** Firebase ayarları derlemeye verilince açılır; bildirime dokununca ilgili sayfa açılır.
- **Sunucu:** kimlik servisinde App Check artık `/api/auth/course-management/login` için de kabul edilir (web reCAPTCHA'sı değişmedi).

Mağazaya çıkmak için gerekenler: MaxKampüs Firebase projesi (App Check ve bildirim), kimlik servisinde `AppCheck:AppIds` listesine uygulamanın app id'si, bildirim servisinde `maxkampus` uygulamasının Firebase ayarı, yayın anahtarı, App Store ve Google Play hesapları. iOS klasörü henüz yok.

## Sıra ve bağımlılıklar

```
Aşama 1 (duyuru e-postası) ── bağımsız, hemen başlanabilir
Aşama 2 (ödev değerlendirme) ── bağımsız
Aşama 3 (veli hesabı) ── Aşama 4 ── Aşama 5 ── Aşama 6 (web) ── Flutter veli uygulaması (kodlandı)
```

Aşama 1 ve 2 birbirinden bağımsızdır, aynı anda yürütülebilir.
