# maxöğren (learning-service) yayın talimatı

ADR-004'e göre maxöğren, L3 bitince **tek yayında** canlıya çıkar. Bu belge o yayının adımlarını sıralar.

Kod tarafı (L3.4) 09.12.2026'da hazırlandı. Sunucu, `.env` dosyasına `LEARNING_CONNECTION_STRING` yazıldığı yayında maxöğren'i de alır. Anahtar yoksa hiçbir şey değişmez.

maxöğren yayımlanmış içeriği okur. Bu yüzden içerik servisinin (docs/CONTENT_RELEASE_RUNBOOK.md) aynı yayında ya da daha önce açılmış olması gerekir.

## 1. Kararlar (yayından önce kullanıcı verir)
1. **Alan adı.** Karar (10.12.2026): ilk yayın `maxogren.eduivme.com` ile yapılır; `maxogren.com` satıştan önce alınırsa
   yalnız bu değer ve DNS değişir. Kodun varsayılanı `maxogren.com`.
   - `.env` dosyasına `MAXOGREN_HOST=maxogren.eduivme.com` yazılır. Caddy, Identity'nin reCAPTCHA listesi ve paylaşım bağlantıları bu değeri okur.
   - DNS: `maxogren` için `A` kaydı (eduivme.com ile aynı adres). Alt alan adında `www` kaydı gerekmez; Caddyfile'daki `www.` bloğu
     karşılıksız kalır ve zararsızdır.
   - Alt alan adı güvenli: oturum çerezi alan adına özgü (`Domain` yok) ve `SameSite=Strict`; etkileşimli içerik
     `sandbox.eduivme.com`'dan `sandbox="allow-scripts"` (allow-same-origin yok) ile açıldığı için çerçeve opak kökenlidir ve
     öğrenci oturumuna istek gönderemez.
   - reCAPTCHA anahtarının alan listesine (Google Cloud, anahtar "eduivme") bu ad eklenir.
2. **Satışa açılacak paketler.** Faturalamadaki 27 maxöğren paketi pasif girildi. Yönetim panelinde, "Abonelik ve Ödeme" bölümünde satışa açılacak olanlar seçilir. maxöğren ürününde "abonelik gerekir" seçeneği açılır.
3. **Hukuk.** Yasal taslaklar (https://claude.ai/artifact/BFjBUiYFu2jVJ5GP9TBKdQ) hukukçu tarafından onaylanır. Öğretmen ve kurum satışında kurumsal belge kullanılır ve cayma hakkı yoktur (L3.1).

## 2. Sunucu hazırlığı
1. PostgreSQL'de ayrı bir veritabanı ve en az yetkili bir rol açılır: `learning` veritabanı, yalnız `learning` şeması. Bağlantı dizesi `.env` dosyasına `LEARNING_CONNECTION_STRING` olarak yazılır.
2. LiteSpeed:
   - **`maxogren.eduivme.com` (10.12.2026 kararı):** `sandbox.eduivme.com` gibi eduivme.com sanal sunucusuna takma ad olarak
     eklenir (`vhAliases` ve dinleyici `map` satırları) ve eduivme.com sertifikası bu adla genişletilir (`--expand`); kanca
     zaten bu sertifikayı kapsar. Ayrı sanal sunucu gerekmez.
   - **Kendi alan adı (`maxogren.com`) alınırsa:** `infrastructure/litespeed/maxogren.vhost.conf.template` dosyasındaki
     `__HOST__` alan adıyla değiştirilip sanal sunucu olarak eklenir (127.0.0.1:5200'deki üretim kenarına yönlendirir),
     sertifika certbot ile alınır ve `eduivme-certbot-deploy-hook.sh` dosyasına alan adı eklenir.
3. İçerik servisi: sandbox paketleri maxöğren'de çerçeve içinde açıldığı için `.env`'e
   `CONTENT_SANDBOX_FRAME_ANCESTORS="https://admin.eduivme.com https://<MAXOGREN_HOST>"` yazılır ve content-service yeniden
   oluşturulur (varsayılan yalnız yönetim panelidir).
4. Yedek: gece yedeği bütün veritabanlarını kendisi bulur; `learning` için ayrıca bir şey gerekmez (10.12 envanteri).

## 3. Yayın PR'ı (kod), tamam (09.12.2026)
- **İmajlar:** `production-images.yml`, her main birleştirmesinde `learning-service` ve `maxogren` (öğrenci uygulaması, yetkisiz nginx) imajlarını yapar.
- **Overlay:** `docker-compose.learning.production.yml` şunları içerir:
  - geçiş işi ve servis (faturalama açık, RabbitMQ, sağlık denetimi, port yok);
  - öğrenci uygulaması;
  - Identity'de `Learning__Enabled` ve reCAPTCHA adı;
  - gateway'de `Learning__Enabled`;
  - üretim kenarının uygulamayı beklemesi.
- **Caddy:** `Caddyfile.production.litespeed` içinde `{$MAXOGREN_HOST:maxogren.com}` bloğu var. `/api` gateway'e gider, diğer her şey uygulamaya.
- **Çekme betiği:** `pull-release-images.sh`, `.env` dosyasında `LEARNING_CONNECTION_STRING` varsa iki imajı da çeker ve overlay'i listeye ekler. `CONTENT_CONNECTION_STRING` yoksa durur.
- **Prova:** `infrastructure/scripts/learning-rehearsal.sh <commit>` şunları denetler:
  - boş veritabanında geçişlerin çalıştığını;
  - ikinci çalıştırmanın hiçbir şey değiştirmediğini;
  - uygulama imajının sağlık yanıtını, güvenlik başlıklarını ve derin bağlantıyı.
- **CI:** üretim overlay'ini derleyip denetler. Sözleşme testi imaj listesini korur.

## 4. Yayın sırası
1. Veritabanı yedeği alınır.
2. `pull-release-images.sh <commit>` çalıştırılır. Çıktıda `OK …/learning-service` ve `OK …/maxogren` görünmelidir.
3. `learning-rehearsal.sh <commit>` çalıştırılır. Sonuç `PASS` olmalıdır.
4. Aynı overlay listesiyle şu komutlar çalıştırılır:
   ```bash
   LEARNING_SERVICE_TAG=<commit> docker compose --env-file .env -p eduivme-production <overlay listesi> run --rm learning-migrations
   LEARNING_SERVICE_TAG=<commit> MAXOGREN_TAG=<commit> docker compose --env-file .env -p eduivme-production <overlay listesi> up -d learning-service maxogren
   IDENTITY_SERVICE_TAG=<commit> API_GATEWAY_TAG=<commit> docker compose --env-file .env -p eduivme-production <overlay listesi> up -d identity-service api-gateway production-edge
   # Sonra .env'deki aynı *_TAG değişkenlerini <commit> yapın; yoksa yeniden oluşturulan konteyner eski imaja döner (docs/CI_CD_AND_PRODUCTION_MONITORING.md, "Servis başına sürüm etiketi").
   ```
5. Doğrulama:
   - Yönetim panelinde "Konu paketleri" ekranında bir konunun paketi yayımlanır.
   - Bir deneme öğrencisi `https://<alan adı>/giris` adresinden girer ve konuyu açar, testi çözer.
   - Öğretmen portalının sol menüsünde "maxöğren" görünür (yalnız geçerli maxöğren paketi olan öğretmen ve kurumda) ve açılır. Sınıf, koltuk ve ödev denenir.
   - Veli panelinde "maxöğren" sekmesi görünür.
   - Hesap silme zinciri Identity'de "Learning" yanıtını bekler.

## Öğrenci kaydı (11.12.2026)
- `maxogren…/kayit`: ad, soyad, e-posta, şifre ve üç onay (`kvkk`, `privacy`, `learning-terms`). Yeni hesap e-postasını
  `/eposta-dogrula` bağlantısıyla doğrular; maxkoç ya da Hızlı Okuma hesabı aynı e-posta ve şifreyle maxöğren'e katılır.
  `/sifremi-unuttum`, `/sifre-yenile` ve `/yasal/{slug}` de öğrenci uygulamasında.
- **Kayıt açılmadan önce:** yönetim panelinde Yasal metinler → "maxöğren kullanım koşulları" (`learning-terms`) taslağı
  oluşturulup hukuk incelemesinden sonra yayımlanır. Yayımlanmamışsa kayıt formu kapalı kalır.
- E-posta bağlantıları `PublicApp__LearningBaseUrl` ile öğrenci uygulamasına gider (learning katmanı `https://${MAXOGREN_HOST}`
  verir); notification-service bu katmanla yeniden oluşturulmalıdır.

## Çalışma yardımcısı (yapay zekâ)
- maxöğren'deki "Çalışma yardımcısı", `.env` dosyasında `AI_SERVICE_URL` (örn. `http://ai-service:8080`) varsa açılır. Değer yoksa menüde hiç görünmez.
- ai-service yayını ayrıdır: `docs/AI_RELEASE_RUNBOOK.md`. Kullanım alanı `learning.tutor` yalnız kendi sunucumuzdaki modelle çalışır; yerel model yoksa öğrenci "şu an kullanılamıyor" görür.
- Öğrenci, bilgilendirme metnini onaylamadan konuşma başlatamaz. Metin hukuk taslağıdır (`docs/legal/YAPAY_ZEKA_YASAL_TASLAKLAR_2026-12-09.md`); hukuk onayından sonra metin ve sürümü (`TutorService.ConsentVersion`) güncellenir, öğrencilerden yeniden onay istenir.

## 5. Geri dönüş
- Overlay listeden çıkarılıp `identity-service`, `api-gateway` ve `production-edge` yeniden başlatılır. Bu durumda gateway `/api/learning` yolunu kapatır.
- Veritabanı yerinde kalır. Başka hiçbir servisin verisi maxöğren'e bağlı değildir.
- Veli bağlantısındaki `learning_visible` sütunu Identity'de kalır; zararsızdır.
