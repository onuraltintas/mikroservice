# Ortak ödeme servisi (payment-service) — işletim

28.11.2026'dan beri kartla ödeme ve havale yardımcıları tüm ürünler için tek serviste. Para her zaman hesap sahibinin
(Site Takip'te sitenin) kendi iyzico/PayTR hesabına gider; OnAl kart verisi görmez.

## Bileşenler

| Parça | Görevi |
| --- | --- |
| `payment-service` | Hesaplar (ürün + sahip başına), kart ödemesi başlatma, sağlayıcı geri çağrıları, ekstre okuma, IBAN denetimi. |
| `payment-migrations` | Her sürümde şemayı günceller (`--migrate-only`), sonra kapanır. |
| Veritabanı `payment` | Paylaşılan PostgreSQL üzerinde ayrı veritabanı ve en az yetkili rol. |
| Volume `payment_data_protection` | Data Protection anahtar halkası: sağlayıcı anahtarları bununla şifrelenir. |

Ürünler (Site Takip: kart ve ekstre; Abonelik/Billing: ekstre) servise iç servis anahtarıyla (`INTERNAL_SERVICE_API_KEY`) bağlanır; kullanıcı
yetkisini ürün denetler. Ağ geçidinden yalnız `/api/payments/callbacks/*` açıktır (`Payments:Enabled`).

## İlk kurulum

1. Veritabanı ve rol:
   ```sql
   CREATE ROLE payment LOGIN PASSWORD '<güçlü parola>';
   CREATE DATABASE payment OWNER payment;
   ```
2. `.env`: `PAYMENT_CONNECTION_STRING=Host=postgres;Port=5432;Database=payment;Username=payment;Password=<parola>`
   (Site Takip'in ortak `INTERNAL_SERVICE_API_KEY`, `RABBITMQ_*`, `DATAPROTECTION_CERTIFICATE_PASSWORD` değerleri kullanılır).
3. Compose dosya sırası: `docker-compose.yml`, `docker-compose.production.yml`, `docker-compose.production.litespeed.yml`,
   (`docker-compose.billing.production.yml`), `docker-compose.payment.production.yml`, `docker-compose.site-management.production.yml`.
   `infrastructure/scripts/pull-release-images.sh` `.env`'de `PAYMENT_CONNECTION_STRING` görünce imajı ve overlay'i ekler.
4. Sağlık: `payment-service` sağlıklı olmadan ağ geçidi geri çağrıları iletemez; `docker compose ps payment-service`.

## Kartla ödeme akışı

1. Ürün kullanıcısını ve tutarı denetler, `POST /api/internal/payments/checkouts` ile ödemeyi kendi kimliğiyle
   (`reference`) başlatır. Aynı kimlikle tekrar başlatma aynı ödemeyi döndürür.
2. Ödeyen sağlayıcının sayfasında öder.
   - iyzico tarayıcıyı `/api/payments/callbacks/iyzico/{ödeme}` adresine gönderir; servis sonucu iyzico'dan sorgular ve
     tarayıcıyı ürünün sonuç sayfasına (`returnUrl?checkout=…`) yönlendirir.
   - PayTR bildirimi `/api/payments/callbacks/paytr` adresine gelir (imza denetlenir, yanıt `OK`).
     **PayTR mağaza panelinde "Bildirim URL" `https://onalsitetakip.com/api/payments/callbacks/paytr` olmalıdır.**
3. Sonuç bir kez `PaymentCheckoutCompletedV1` olarak yayınlanır (eşzamanlı iki bildirim bir kez işlenir; ödenen tutar
   istenenle aynı değilse başarısız sayılır). Ürün borcu kapatır.

## Havale yardımcıları

- `POST /api/internal/payments/statements/parse`: Excel (.xlsx), CSV ya da MT940; en çok 5 MB ve 5.000 satır. Her satır
  için tekrar yüklemede aynı kalan bir anahtar ve istenirse açıklamadaki ödeme kodu (`codePrefix`, ör. `OST`) döner.
- `POST /api/internal/payments/statements/preview` ve `/statements/read`: sütunları kullanıcının onayladığı tablo okuma
  (Abonelik/Billing yönetim ekranı). Önizleme ilk 40 satırı ve tahmin edilen sütunları verir (Halkbank'ın "B/A" sütunu dahil);
  okuma yalnız gelen ödemeleri, ekstrenin kendi IBAN'ını ve `EDU-` kodlarını (Billing'in alfabesiyle) döndürür.
- `GET /api/internal/payments/iban/{iban}`: TR IBAN denetimi ve banka adı. `POST /api/internal/payments/payment-codes/{önek}`: yeni kod.
- Borçlarla eşleştirme ve onay ürünündedir (Site Takip'te yönetici ekranı).

## Ürünlerde kalanlar

- Site Takip: komisyon kuralı, alt sınır, tahsilat hesabı, borç kapatma, ekstre satırlarının borçlarla eşleştirilmesi.
  Ödeme sonucu `site-management-payment-checkout-completed` kuyruğundan gelir; sonuç sayfası gecikmiş sonucu servisten sorar.
- Billing: sipariş, ödeme kodu üretimi, satırın kimliği (aynı dosya ikinci kez eklenmez), siparişle eşleştirme ve onay.
- Servis yoksa: kartla ödeme ve ekstre yükleme "ödeme servisine ulaşılamıyor" der; havale bildirimi ve elle tahsilat çalışır.

## Yedekleme

Veritabanı gece yedeğindedir. **`payment_data_protection` volume'ü ayrıca yedeklenmelidir**: yalnız veritabanı geri
yüklenirse kayıtlı sağlayıcı anahtarları çözülemez ve sahipler anahtarlarını yeniden girmek zorunda kalır.

## Yerel uçtan uca deneme (28.11.2026)

Site Takip (5010) + ödeme servisi (5011) + RabbitMQ ile denendi: kart ayarı ödeme servisine kaydedildi (anahtar geri
dönmedi), iç anahtarsız çağrı 401, ödeme başlatma gerçek PayTR'ye ulaştı (sahte mağaza reddedildi, mesaj kullanıcıya
döndü), imzalı PayTR bildirimi kabul edildi, sahte imza reddedildi, sonuç RabbitMQ ile Site Takip'e geldi ve borç bir kez
kapandı; ekstre ödeme servisinde okunup Site Takip'te koduyla eşleşti. Gerçek mağaza hesabıyla deneme canlı ortamda yapılacak.

## Sorun giderme

- Ödeme başlamıyor (`Payment.Disabled`): sahibin hesabı kapalı ya da eksik (PayTR'de salt da gerekir).
- PayTR ödemesi "beklemede" kalıyor: mağaza panelindeki Bildirim URL yanlış ya da ağ geçidinde `Payments:Enabled` kapalı.
- `Payment.StartFailed`: sağlayıcının hata metni döner (çoğunlukla yanlış anahtar ya da test/canlı modu karışıklığı).
