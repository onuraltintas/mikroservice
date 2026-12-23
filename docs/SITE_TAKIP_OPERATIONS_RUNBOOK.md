# OnAl Site Takip üretim işletim rehberi

Alan adı: **onalsitetakip.com** (açık sayfalar, giriş, `/panel`). Mobil uygulama paketi `com.onalyazilim.sitetakip`.
Site Takip yalnız `docker-compose.site-management.production.yml` kullanılan ortamda çalışır; bu dosya olmadan gateway
`/api/site-management` için 404 döner ve hiçbir Site Takip container'ı başlamaz. Kartla ödeme ve ekstre okuma için ortak
ödeme servisi gerekir (`docker-compose.payment.production.yml`, bu dosyadan önce; kurulumu docs/PAYMENT_SERVICE_RUNBOOK.md).

## Bileşenler

| Parça | Ne yapar |
| --- | --- |
| `site-management-migrations` | Şemayı bir kez uygular (`--migrate-only`), sonra çıkar. Servis bu iş başarılı bitmeden başlamaz. |
| `site-management-service` | API, zamanlanmış işler (aidat planları, gecikme faizi, hatırlatmalar), bildirim dağıtımı. |
| `site-management-web` | onalsitetakip.com web uygulaması (nginx, 8080). |
| `production-edge` (Caddy) | `onalsitetakip.com` bloğu: `/api` ve `/health` gateway'e, geri kalanı web uygulamasına. |
| Paylaşılan PostgreSQL | Ayrı veritabanı ve en az yetkili rol (aşağıda). Gece yedeği tüm veritabanlarını alır. |
| Volume `site_management_data_protection` | Servisin Data Protection anahtar halkası. Sitelerin iyzico/PayTR anahtarları 28.11.2026'dan beri ödeme servisinde (`payment_data_protection`). |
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
files="-f docker-compose.yml -f docker-compose.production.yml -f docker-compose.production.litespeed.yml -f docker-compose.billing.production.yml -f docker-compose.payment.production.yml -f docker-compose.site-management.production.yml"
infrastructure/scripts/pull-release-images.sh <7 haneli commit>
RELEASE_TAG=<commit> docker compose --env-file .env -p eduivme-production $files config --quiet
SITE_MANAGEMENT_SERVICE_TAG=<commit> docker compose --env-file .env -p eduivme-production $files run --rm site-management-migrations
SITE_MANAGEMENT_SERVICE_TAG=<commit> SITE_MANAGEMENT_WEB_TAG=<commit> IDENTITY_SERVICE_TAG=<commit> NOTIFICATION_SERVICE_TAG=<commit> API_GATEWAY_TAG=<commit> docker compose --env-file .env -p eduivme-production $files up -d site-management-service site-management-web identity-service notification-service api-gateway production-edge
# Sonra .env'deki aynı *_TAG değişkenlerini <commit> yapın; yoksa yeniden oluşturulan konteyner eski imaja döner (docs/CI_CD_AND_PRODUCTION_MONITORING.md, "Servis başına sürüm etiketi").
```

Migration başarısız olursa servisi başlatmayın. Billing kullanılmıyorsa `docker-compose.billing.production.yml`'ı çıkarın
ve `BILLING_ENABLED` vermeyin; o zaman siteler admin planı ya da deneme süresiyle çalışır.

### 5. Kontroller

- `https://onalsitetakip.com/` açılır; `https://onalsitetakip.com/health/ready` 200 döner.
- Test hesabıyla kayıt → profil → site kurulumu (30 gün deneme başlar) → aidat planı → borçlandırma → davet → kiracının
  kabulü → havale bildirimi → onay → makbuz → rapor ve denetim PDF'i.
- Admin panelinde (admin.eduivme.com) Site Takip sekmesi: site listesi, plan durumu, şirket bilgileri.
- Kartla ödeme: bir sitenin kendi iyzico/PayTR test anahtarlarıyla ödeme. Anahtarlar ve sağlayıcı dönüşleri ortak ödeme
  servisindedir (docs/PAYMENT_SERVICE_RUNBOOK.md): PayTR mağaza panelinde Bildirim URL
  `https://onalsitetakip.com/api/payments/callbacks/paytr`; ödeyen `https://onalsitetakip.com/panel/odeme-sonuc`'a döner.
  Ödeme servisi olmadan (overlay'i yoksa) kartla ödeme ve ekstre yükleme çalışmaz; havale bildirimi ve elle tahsilat çalışır.

## SMS (Netgsm)

Tüm siteler için tek OnAl Netgsm hesabı kullanılır (karar 28.11.2026). Gönderimi bildirim servisi yapar.

1. Netgsm'de "API Kullanıcısı" türünde bir alt kullanıcı açın ve bir gönderici adı (başlık, ör. `ONALSITE`) onaylatın.
   Hesapta IP kısıtı varsa VPS'in çıkış IP'sini ekleyin.
2. `.env`'e `TEXT_MESSAGING_ENABLED=true` yazıp `notification-service`'i yeniden başlatın. Bu olmadan hiçbir SMS gitmez.
   Overlay yalnız Site Takip mesajlarına izin verir (`TextMessaging__Consumers__0=SiteManagementText`); koçluk gibi diğer
   ürünlerdeki eski SMS tercihleri kapalı kalır.
3. Admin paneli → Destek ve bildirim → **SMS (Netgsm)**: abone numarası, API şifresi ve gönderici adı girilip "SMS gönderimini aç"
   ile kaydedilir. Kaydederken hesap ve başlık Netgsm'den doğrulanır (kredi harcamaz); şifre şifreli saklanır.
   "Deneme SMS'i" ile bir numaraya gerçek SMS gönderilir.
4. Her siteye **Siteler & Paketler → Plan/Ayar → Aylık SMS hakkı** verilir (0 = SMS yok). Site yöneticisi Ayarlar →
   Hatırlatmalar'daki SMS kartından hangi mesajların SMS ile de gideceğini seçer: son ödeme öncesi/son gün hatırlatması,
   gecikmiş borç, ödeme alındı, toplu mesaj. Kullanıcı profilinden konu bazında SMS'i kapatabilir.

Davranış:
- SMS yalnız profilinde Türkiye cep numarası (5XXXXXXXXX) olan kişiye ve tek mesaj olarak gider (en çok 155 karakter: site adı,
  başlık, metin). Bilgilendirme iletisidir (`iysfilter=0`); ticari/kampanya SMS'i için İYS entegrasyonu gerekir ve yoktur.
- Aylık hak İstanbul takvim ayına göre sayılır. Hak dolunca otomatik mesajların SMS'i o ay atlanır (uygulama ve e-posta devam
  eder); toplu mesaj hak yetmiyorsa gönderilmez ve yönetici uyarılır.
- Geçici hatalar (bağlantı, Netgsm 80/85) beklemeli olarak en çok 8 kez denenir; kalıcı hatalar (kimlik 30, başlık 40, metin 20,
  İYS 50/51, parametre 70) denenmez. 24 saatte gönderilemeyen SMS gönderilmez (`TEXT_MESSAGING_MAX_AGE_HOURS`).
- Son 30 günün gönderildi/bekliyor/gitmedi sayıları ve son hatalar SMS sayfasında görünür.

## Push bildirimleri

Push gönderimi 28.11.2026'dan beri ortak bildirim servisindedir; her mobil uygulamanın kendi Firebase projesi olur.

1. Firebase konsolunda projeyi açın, Android/iOS uygulamasını ekleyin; Proje ayarları → Hizmet hesapları → "Yeni özel anahtar
   oluştur" ile JSON dosyasını indirin.
2. Admin paneli → Destek ve bildirim → **Push bildirimleri** → uygulama anahtarı `site-takip`, ad "OnAl Site Takip",
   JSON'u yapıştırın, "Açık" işaretleyip kaydedin. Özel anahtar şifreli saklanır (bildirim servisinin anahtar halkası).
3. "Deneme" ile kendi telefonunuza (boş token) ya da bir cihaz token'ına bildirim gönderin.

Davranış:
- Uygulama girişte cihazını `POST /api/notifications/push/devices` ile kaydeder, çıkışta siler. Firebase'in reddettiği
  token'lar kendiliğinden pasife alınır.
- Site Takip sessiz saatlerde (22:00–08:00) gelen bildirimlerin push'unu 08:00'e erteler; uygulama içi bildirim hemen düşer.
- Geçici hatalar (401/429/5xx) beklemeli 6 kez denenir; 12 saatte gidemeyen push gönderilmez.

## Uygulama içi bildirimler (zil)

28.11.2026'dan beri bildirim kutusu ortak bildirim servisindedir. Site Takip her bildirimi
`InboxNotificationsRequestedV1` (uygulama `site-takip`, kapsam site kimliği, toplu mesajda grup = mesaj kimliği) olarak yayınlar.
Web ve mobil `GET /api/notifications/inbox?app=site-takip` ve `POST /api/notifications/inbox/read` kullanır. Toplu mesajların
okunma sayısını Site Takip `POST /api/internal/notifications/inbox/group-reads` ile (iç servis anahtarı,
`INTERNAL_SERVICE_API_KEY`) alır; bildirim servisine ulaşılamazsa sayfada "—" görünür.

## SEO (arama motorları)

28.11.2026'dan beri açık sayfalar derlemede hazır HTML olarak üretilir (Angular `outputMode: static`): `/`, `/fiyatlar`,
`/iletisim`, `/yasal/{kvkk,gizlilik,kullanim,cerez}`. Her birinde kendi başlığı, açıklaması, kanonik adresi, bağlantı önizlemesi
(og/twitter, `brand/onal-site-takip-og.png`) ve yapılandırılmış veri (ana sayfa: kuruluş + yazılım, fiyatlar: SSS, iletişim)
var. Giriş, kayıt, davet ve `/panel` uygulama kabuğudur (`index.csr.html`, noindex) ve robots.txt'te kapalıdır.

- Yeni açık sayfa eklenirse: rotaya `data.seo` (açıklama, `index: true`), `app.routes.server.ts`'e Prerender ve `public/sitemap.xml`'e
  adres eklenir; sözleşme testi üçünün aynı olduğunu denetler.
- Canlıya çıkınca: Google Search Console'da `onalsitetakip.com` alan adı mülkü (Hostinger DNS'e `google-site-verification`
  TXT kaydı), site haritası `https://onalsitetakip.com/sitemap.xml` gönderilir; Bing Webmaster Tools'a Search Console'dan aktarılabilir.
- Denetim: `curl -s https://onalsitetakip.com/fiyatlar | grep -o '<title>[^<]*'` başlığı göstermeli (JavaScript gerekmez);
  `curl -s https://onalsitetakip.com/panel | grep robots` → `noindex, nofollow`.

## Yedekleme ve geri yükleme

- Veritabanı gece yedeğindedir (`infrastructure/backup/eduivme-db-backup.sh` tüm veritabanlarını alır).
- **Anahtar halkası volume'leri ayrıca yedeklenmelidir.** Sitelerin kart anahtarları ödeme servisinin
  (`payment_data_protection`), push ve SMS anahtarları bildirim servisinin halkasındadır. Yalnız veritabanı geri yüklenip
  halka kaybolursa kayıtlı anahtarlar çözülemez ve yeniden girilmesi gerekir. Halkalar Data Protection sertifikasıyla şifreli
  durur; sertifika ayrı saklanır.
- Ek dosyalar (`site_management_attachments`) veritabanıyla aynı zaman noktasında yedeklenmelidir.

## Mobil uygulama

- Derleme: `flutter build appbundle --dart-define=API_BASE_URL=https://onalsitetakip.com --dart-define=FIREBASE_API_KEY=...
  --dart-define=FIREBASE_APP_ID=... --dart-define=FIREBASE_SENDER_ID=... --dart-define=FIREBASE_PROJECT_ID=...`
  (Firebase değerleri yoksa uygulama push'suz çalışır). iOS için aynı tanımlarla `flutter build ipa`.
- Uygulama bağlantıları (davet ve kartla ödeme dönüşü uygulamada açılsın diye): imzalama sertifikasının SHA-256 parmak izi ve
  Apple ekip kimliği belli olunca `clients/site-management/public/.well-known/assetlinks.json` ve
  `apple-app-site-association` eklenir; nginx bunları `application/json` olarak sunar. Bu dosyalar olmadan bağlantılar
  tarayıcıda açılır, uygulama yine çalışır.
- Push için sistem yöneticisi admin panelinden Firebase hizmet hesabını girer (bkz. Push bildirimleri).

## Geri alma

- Önceki imaja dönmek ancak yeni migration eski sürümle uyumluysa mümkündür; migration'ları üretimde geri sarmayın,
  ileri düzeltme tercih edin.
- Site Takip'i tamamen kapatmak için overlay'i birleşimden çıkarıp gateway ve edge'i yeniden başlatın: `/api/site-management`
  404 döner, onalsitetakip.com 502 verir; veriler ve volume'ler korunur.
