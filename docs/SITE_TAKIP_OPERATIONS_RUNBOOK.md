# OnAl Site Takip üretim işletim rehberi

Alan adı: **onalsitetakip.com** (açık sayfalar, giriş, `/panel`). Mobil uygulama paketi `com.onalyazilim.sitetakip`.
Site Takip yalnız `docker-compose.site-management.production.yml` kullanılan ortamda çalışır; bu dosya olmadan gateway
`/api/site-management` için 404 döner ve hiçbir Site Takip container'ı başlamaz.

## Bileşenler

| Parça | Ne yapar |
| --- | --- |
| `site-management-migrations` | Şemayı bir kez uygular (`--migrate-only`), sonra çıkar. Servis bu iş başarılı bitmeden başlamaz. |
| `site-management-service` | API, zamanlanmış işler (aidat planları, gecikme faizi, hatırlatmalar), bildirim dağıtımı. |
| `site-management-web` | onalsitetakip.com web uygulaması (nginx, 8080). |
| `production-edge` (Caddy) | `onalsitetakip.com` bloğu: `/api` ve `/health` gateway'e, geri kalanı web uygulamasına. |
| Paylaşılan PostgreSQL | Ayrı veritabanı ve en az yetkili rol (aşağıda). Gece yedeği tüm veritabanlarını alır. |
| Volume `site_management_data_protection` | Data Protection anahtar halkası. Sitelerin iyzico/PayTR anahtarları ve push ayarı bununla şifrelenir. |
| Volume `site_management_attachments` | Havale dekontları ve ek dosyalar. |

## İlk kurulum

### 1. Veritabanı ve rol

Paylaşılan PostgreSQL'de (superuser ile), parolayı gizli anahtar yöneticisinden üretip:

```sql
CREATE ROLE site_management LOGIN PASSWORD '<güçlü parola>';
CREATE DATABASE site_management OWNER site_management;
REVOKE ALL ON DATABASE site_management FROM PUBLIC;
```

### 2. `.env` değerleri

```
SITE_MANAGEMENT_CONNECTION_STRING=Host=postgres;Port=5432;Database=site_management;Username=site_management;Password=<parola>;SSL Mode=Prefer
# İsteğe bağlı (varsayılanlar parantezde)
SITE_MANAGEMENT_PUBLIC_URL=https://onalsitetakip.com
SITE_MANAGEMENT_TRIAL_DAYS=30
SITE_MANAGEMENT_TRIAL_UNIT_LIMIT=300
SITE_MANAGEMENT_ALLOWED_HOSTS=site-management-service
BILLING_ENABLED=true          # planlar Billing üzerinden satılacaksa (billing overlay'i de kullanılır)
```

`SITE_MANAGEMENT_CONNECTION_STRING` satırı `.env`'de olduğunda `infrastructure/scripts/pull-release-images.sh` Site Takip
imajlarını (`site-management-service`, `site-management-web`) da çeker ve overlay'i ekler. JWT, `INTERNAL_SERVICE_API_KEY`,
RabbitMQ ve Data Protection sertifikası diğer servislerle aynı değerlerdir.

### 3. LiteSpeed sanal sunucusu

LiteSpeed'de `onalsitetakip.com` ve `www.onalsitetakip.com` için TLS'i sonlandıran bir vhost açın ve eduivme.com'daki gibi
`127.0.0.1:5200`'e (production-edge) yönlendirin; `Host` başlığı korunmalıdır. DNS A/AAAA kayıtları VPS'i göstermelidir.

### 4. Dağıtım

```sh
files="-f docker-compose.yml -f docker-compose.production.yml -f docker-compose.production.litespeed.yml -f docker-compose.billing.production.yml -f docker-compose.site-management.production.yml"
infrastructure/scripts/pull-release-images.sh <7 haneli commit>
RELEASE_TAG=<commit> docker compose --env-file .env -p eduivme-production $files config --quiet
RELEASE_TAG=<commit> docker compose --env-file .env -p eduivme-production $files run --rm site-management-migrations
RELEASE_TAG=<commit> docker compose --env-file .env -p eduivme-production $files up -d site-management-service site-management-web identity-service notification-service api-gateway production-edge
```

Migration başarısız olursa servisi başlatmayın. Billing kullanılmıyorsa `docker-compose.billing.production.yml`'ı çıkarın
ve `BILLING_ENABLED` vermeyin; o zaman siteler admin planı ya da deneme süresiyle çalışır.

### 5. Kontroller

- `https://onalsitetakip.com/` açılır; `https://onalsitetakip.com/health/ready` 200 döner.
- Test hesabıyla kayıt → profil → site kurulumu (30 gün deneme başlar) → aidat planı → borçlandırma → davet → kiracının
  kabulü → havale bildirimi → onay → makbuz → rapor ve denetim PDF'i.
- Admin panelinde (admin.eduivme.com) Site Takip sekmesi: site listesi, plan durumu, şirket bilgileri.
- Kartla ödeme: bir sitenin kendi iyzico/PayTR test anahtarlarıyla ödeme; dönüş adresi
  `https://onalsitetakip.com/panel/odeme-sonuc`, bildirim (callback) adresi `/api/site-management/v1/webhooks/...` olmalıdır.

## Yedekleme ve geri yükleme

- Veritabanı gece yedeğindedir (`infrastructure/backup/eduivme-db-backup.sh` tüm veritabanlarını alır).
- **Anahtar halkası volume'ü (`site_management_data_protection`) ayrıca yedeklenmelidir.** Yalnız veritabanı geri yüklenip
  anahtar halkası kaybolursa sitelerin kayıtlı ödeme anahtarları ve push ayarı çözülemez; her site yöneticisi anahtarlarını
  yeniden girmek zorunda kalır. Anahtarlar Data Protection sertifikasıyla şifreli durur; sertifika ayrı saklanır.
- Ek dosyalar (`site_management_attachments`) veritabanıyla aynı zaman noktasında yedeklenmelidir.

## Mobil uygulama

- Derleme: `flutter build appbundle --dart-define=API_BASE_URL=https://onalsitetakip.com --dart-define=FIREBASE_API_KEY=...
  --dart-define=FIREBASE_APP_ID=... --dart-define=FIREBASE_SENDER_ID=... --dart-define=FIREBASE_PROJECT_ID=...`
  (Firebase değerleri yoksa uygulama push'suz çalışır). iOS için aynı tanımlarla `flutter build ipa`.
- Uygulama bağlantıları (davet ve kartla ödeme dönüşü uygulamada açılsın diye): imzalama sertifikasının SHA-256 parmak izi ve
  Apple ekip kimliği belli olunca `clients/site-management/public/.well-known/assetlinks.json` ve
  `apple-app-site-association` eklenir; nginx bunları `application/json` olarak sunar. Bu dosyalar olmadan bağlantılar
  tarayıcıda açılır, uygulama yine çalışır.
- Push için site yöneticisi değil sistem yöneticisi admin panelinden Firebase hizmet hesabını girer (şifreli saklanır).

## Geri alma

- Önceki imaja dönmek ancak yeni migration eski sürümle uyumluysa mümkündür; migration'ları üretimde geri sarmayın,
  ileri düzeltme tercih edin.
- Site Takip'i tamamen kapatmak için overlay'i birleşimden çıkarıp gateway ve edge'i yeniden başlatın: `/api/site-management`
  404 döner, onalsitetakip.com 502 verir; veriler ve volume'ler korunur.
