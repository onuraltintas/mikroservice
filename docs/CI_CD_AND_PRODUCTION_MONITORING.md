# CI/CD ve Production Monitoring

Bu paket iki farklı problemi çözer:

- **CI/CD**, yeni kodun kullanıcıya ulaşmadan önce derlenmesini, test edilmesini
  ve güvenli bir container olarak üretilebilmesini sağlar.
- **Production monitoring**, deploy edilmiş sistemin gecikme, hata, kuyruk,
  cache ve readiness durumunu sürekli ölçer; sorun kullanıcı etkisine
  dönüşmeden alarm üretir.

Bunlar birbirinin alternatifi değildir. CI/CD değişiklik öncesi kalite kapısıdır;
monitoring değişiklik sonrası çalışma kontrolüdür.

## CI pipeline

`.github/workflows/ci.yml` şu olaylarda çalışır:

- Pull request
- `main` veya `master` branch'ine push
- Manuel `workflow_dispatch`

Kapılar sırasıyla:

1. Tracked dosyalarda private key ve yaygın cloud key formatı taraması.
2. JSON ve Docker Compose base/scale/production/observability yapı doğrulaması.
3. Angular admin paneli ve ayrı Staff Portal için locked `npm ci`, yüksek önem
   seviyesinde npm audit, unit test ve production build.
4. Beş .NET 9 servisi için restore ve `Release --warnaserror` build.
5. Docker-backed integration test suite ve coverage artifact'i.
6. Ayrı Gateway process'i ile gerçek `/health` smoke testi.
7. Identity, Coaching ve Notification EF modellerinde unapplied migration drift
   kontrolü.
8. Tüm uygulama projelerinde NuGet vulnerability taraması.
9. Monitoring Compose, Prometheus/Alertmanager/OTel/Tempo/Blackbox config doğrulaması.
10. Servis ve frontend Docker image'larının (admin paneli, Staff Portal ve Hızlı
    Okuma dahil) push edilmeden reproducible build edilmesi.

`.github/workflows/performance.yml` ayrıca yalnızca manuel olarak ve `staging`
environment onayıyla çalışır. `PERF_BASE_URL` HTTPS staging secret'ı zorunludur;
workflow yalnız GET isteği kabul eder, 1--128 worker ve 1--600 saniye sınırları
uygular. İsteğe bağlı `PERF_TOKEN` secret'ı authenticated read senaryosu için
Bearer header olarak kullanılır. Her koşunun JSON sonucu 14 gün saklanan bir
artifact'tir. Bu workflow production URL'si veya yazma endpoint'i için
tasarlanmamıştır; gerçek staging adresi ve disposable veri seti olmadan
çalıştırılmamalıdır.

Bu workflow dış bir registry'ye veya production cluster'a otomatik deploy etmez.
Registry, imaj adlandırma, Kubernetes/VM hedefi ve rollback politikası
belirlenmeden source-derived image'ı dışarı göndermek güvenli değildir. Hedef
ortam netleştiğinde aynı son gate'in arkasına manuel onaylı publish/deploy job'ı
eklenmelidir.

Frontend job'ı Angular build'inin yalnızca TypeScript derlemesini değil, SSR
prerender akışını da çalıştırır. Browser-only auth ve dashboard çağrıları SSR'de
çalıştırılmadığı için build logunda yetkisiz API çağrıları veya `uncaughtException`
görülmemelidir. `npm audit` çıktısının sıfır yüksek/critical açık göstermesi
release ön koşuludur; Angular'ın upstream deprecation uyarıları ayrı bir
bakım maddesi olarak takip edilir.

## Monitoring bileşenleri

`docker-compose.observability.yml` ile eklenen ücretsiz OSS bileşenleri:

```text
ASP.NET services ──OTLP──> OpenTelemetry Collector ──> Prometheus ──> Grafana
                                     │                      │
                                     └──────────> Tempo      └──> Alertmanager

RabbitMQ / PostgreSQL / Redis exporters ────────────────> Prometheus
Gateway + service readiness ──HTTP probe──> Blackbox exporter ─> Prometheus
```

- Shared `OpenTelemetryExtensions` ASP.NET Core, HttpClient ve .NET Runtime
  metrik/trace instrumentation'ını tek yerden kaydeder.
- Geliştirmede exporter endpoint'i boşsa uygulamalar collector'a bağlanmayı
  denemez. Monitoring overlay'i eklendiğinde endpoint otomatik olarak
  `http://otel-collector:4317` olur.
- Prometheus ve Grafana yalnız `127.0.0.1` üzerinde yayınlanır. Dışarıdan
  erişim gerekiyorsa VPN/SSH tunnel veya kimlik doğrulamalı ayrı ingress
  kullanılmalıdır; portlar internete doğrudan açılmamalıdır.
- RabbitMQ'nun native Prometheus endpoint'i ve PostgreSQL/Redis exporter'ları
  iç Compose ağında kalır.
- cAdvisor veya Docker socket mount'u kullanılmaz; host güvenlik sınırı
  monitoring uğruna zayıflatılmaz. Host CPU/memory metrikleri production'da
  orkestratörün güvenli node metrics çözümünden alınmalıdır.

Bu Compose overlay'i tek host üzerinde çalışan bir başlangıç/topoloji referansıdır;
Prometheus, Tempo, Grafana ve Alertmanager verileri named volume'larda tutulur ve
tek başına HA sağlamaz. Production'da host kaybına karşı düzenli volume yedeği,
Tempo için S3-uyumlu object storage, Prometheus için remote-write/uzun süreli
storage ve en az iki replica'lı izleme katmanı planlanmalıdır. OTLP ve Tempo
trafiği bu örnekte güvenilir tek Docker ağı içindeki TLS'siz bağlantıdır; servisler
hostlar arası taşınacaksa mTLS/TLS ve network policy uygulanmalıdır.

## Başlatma

Geliştirme ortamında monitoring'i ayrı overlay olarak başlatın:

```powershell
docker compose --env-file .env `
  -f docker-compose.yml `
  -f docker-compose.observability.yml up -d --build
```

Ardından:

- Grafana: `http://localhost:3000`
- Prometheus: `http://localhost:9090`
- Alertmanager: `http://localhost:9093`

Grafana parolası `GRAFANA_ADMIN_PASSWORD` ile verilmelidir. `.env.example`
değeri yalnız örnektir; gerçek deployment'ta rastgele secret kullanılmalıdır.

Production'da Data Protection ve production port hardening overlay'iyle birlikte
çalıştırın:

```powershell
docker compose --env-file .env `
  -f docker-compose.yml `
  -f docker-compose.production.yml `
  -f docker-compose.observability.yml up -d
```

Bu komut için gerçek PFX/PKCS#12, SMTP ve Grafana secret'ları deployment secret
manager'dan sağlanmalıdır. PostgreSQL/Redis exporter kimlik bilgileri de aynı
secret manager veya Docker secret mekanizmasıyla environment yerine dosyadan
sağlanmalıdır. RabbitMQ eski volume migration'ı ayrıca
[production hardening runbook'ındaki](PHASE5_PRODUCTION_HARDENING.md) cutover
adımlarına göre yapılmalıdır.

## İlk alarm sözleşmesi

Başlangıç eşikleri ölçüm tabanı oluştuktan sonra ürün SLO'larıyla
kesinleştirilmelidir:

| Alarm | Başlangıç eşiği | Aksiyon |
| --- | --- | --- |
| Readiness başarısız | 2 dakika | Trafiği durdur, bağımlılıkları kontrol et |
| HTTP 5xx (servis başına) | 5 dakika boyunca > %1 | Son deploy'u ve exception loglarını incele |
| HTTP p95 (servis başına; AI ve canlı bağlantılar hariç) | 10 dakika boyunca > 2 sn | DB/Redis/Rabbit doygunluğu ve trace incele |
| RabbitMQ ready backlog | 10 dakika boyunca > 1.000 | Consumer lag ve dead-letter kontrolü |
| Email delivery `Failed` veya yaşlanan `Pending` | 5 dakika | SMTP/provider, worker lease ve kontrollü replay incele |
| Redis memory | 10 dakika boyunca > %80 | Key TTL/eviction ve kapasite kontrolü |
| Site açılmıyor | 3 dakika | Web container'ını, LiteSpeed'i ve DNS'i kontrol et |
| SSL sertifikası | 14 günden az kaldı | Otomatik yenilemeyi kontrol et |
| PostgreSQL / Redis bağlantısı | 2 dakika | Container'ı ve diski kontrol et |
| Boş disk | 10 dakika < %15 (uyarı), 2 dakika < %5 (kritik) | Eski imaj ve yedekleri temizle |
| Kullanılabilir RAM | 10 dakika < %10 | Bellek tüketen container'ı bul |
| CPU | 15 dakika > %90 | Yükü oluşturan container'ı bul |
| Veritabanı yedeği | Başarısızsa hemen, son başarılı yedek 26 saatten eskiyse | Yedek servisinin kaydını ve zamanlayıcıyı kontrol et |
| Telemetry target down | 2 dakika | Collector/exporter/servis health kontrolü |

Readiness yoklaması 14 servisin tamamını kapsar. Temel compose'daki altı servis
(gateway, identity, coaching, notification, speed-reading, site) her zaman alarm
üretir. Ek overlay'lerle gelen sekiz servis (ai, billing, content,
course-management, curriculum, learning, payment, site-management) son yedi günde
en az bir kez sağlıklı görüldüyse alarm üretir; böylece kurulmamış bir overlay
yanlış alarm vermez. Bunun sonucu: ilk kurulumda hiç ayağa kalkamayan ek servis
alarm üretmez, deploy sonrası elle kontrol edilmelidir.

### Production eki

`docker-compose.observability.production.yml` yalnız production'da kullanılır. Canlı
site adreslerini (`monitoring/prometheus/targets/sites.yml`) ve sunucunun disk, CPU ve
RAM ölçümünü ekler. Yeni bir site yayınlanınca adresini bu dosyaya yazın; Prometheus
dosyayı kendiliğinden yeniden okur. `node-exporter` sunucunun kök dizinine veya Docker
soketine erişmez.

Uygulama servislerine dokunmadan yalnız izlemeyi başlatmak için:

```bash
RELEASE_TAG=izleme docker compose --env-file .env -p eduivme-production \
  -f docker-compose.yml -f docker-compose.production.yml \
  -f docker-compose.observability.yml -f docker-compose.observability.production.yml \
  up -d --no-deps otel-collector blackbox-exporter postgres-exporter redis-exporter \
  node-exporter telegram-bot alertmanager prometheus
```

### Hata ve yavaşlık ölçümleri

Bu alarmlar servisler ölçüm gönderince çalışır. Sunucudaki `.env` dosyasında
`OTLP_ENDPOINT`, `BILLING_OTLP_ENDPOINT`, `PAYMENT_OTLP_ENDPOINT`,
`COURSE_MANAGEMENT_OTLP_ENDPOINT` ve `SITE_MANAGEMENT_OTLP_ENDPOINT` değerlerini
`http://otel-collector:4317` yapın. Tempo çalışmıyorsa `OTEL_TRACES_SAMPLER_ARG=0`
verin. Her servis ayarı bir sonraki yayınında alır.

## Telegram bildirimi

1. Telegram'da `@BotFather` ile `/newbot` komutunu kullanıp bot oluşturun.
2. Botu alarm grubuna ekleyin ve grupta bir mesaj yazın (ör. `/start`).
3. `https://api.telegram.org/bot<TOKEN>/getUpdates` yanıtındaki `chat.id`
   değerini alın. Grup kimlikleri `-` ile başlar.
4. Sunucudaki `.env` dosyasına `TELEGRAM_ALERT_BOT_TOKEN` ve
   `TELEGRAM_ALERT_CHAT_ID` değerlerini yazın. Token'ı Git'e eklemeyin.
5. Stack'i, sunucuda kullandığınız tüm `-f` dosyalarına
   `-f docker-compose.observability.yml` ekleyerek başlatın.
6. Alertmanager container'ında test alarmı gönderin:

```bash
docker exec <alertmanager-container> amtool alert add TelegramTest severity=critical \
  --annotation=summary="Test alarmı" --annotation=description="Telegram bağlantısı çalışıyor." \
  --alertmanager.url=http://127.0.0.1:9093
```

Mesaj yaklaşık 10 saniye içinde gelmelidir; yaklaşık beş dakika sonra da
"düzeldi" mesajı gelir. Kritik alarmlar 10 saniye, uyarılar 30 saniye bekletilip
gruplanır; süren alarm dört saatte bir tekrarlanır. İki değişken de boşsa alarmlar
yalnız Alertmanager ekranında kalır.

İzleme aynı sunucuda çalıştığı için sunucunun tamamen kapanmasını bildiremez.
Bunun için siteleri dışarıdan yoklayan ayrı bir araç gerekir.

## Telegram komutları

`/durum`, `/sunucu`, `/ssl`, `/yedek`, `/yedekal`, `/trafik`, `/kimlik`, `/yardim`. Bot (`monitoring/telegram-bot/bot.py`)
yanıtları Prometheus'tan, site trafiğini Google Analytics'ten (`analytics.py`) okur. Docker soketine, veritabanına ve yedek dosyalarına erişemez; dışarıya port açmaz.

- Yalnız `TELEGRAM_COMMAND_USER_IDS` listesindeki kişiler, alarm grubunda veya bota özelden yazarak komut verebilir.
  Liste boşsa yalnız `/kimlik` yanıtlanır.
- `/yedekal` onay ister, yarım saatte bir kullanılabilir ve yalnız mevcut gece yedeğini başlatır. Bot boş bir istek
  dosyası bırakır; `eduivme-telegram-backup.path` birimi bunu görüp yedek servisini çalıştırır.
- Yedek dosyası Telegram'a gönderilmez.
- `/trafik` son 7 günün, `/trafik 30` son 30 günün (en çok 90) trafiğini verir: site başına ziyaretçi, oturum, sayfa
  görüntüleme, en çok açılan 3 sayfa, en çok gelinen 3 kaynak ve önceki aynı süreye göre değişim. Aynı rapor her pazartesi
  09:00'da (Türkiye saati) son 7 gün için alarm grubuna kendiliğinden gelir; bot o gün kapalıysa açılınca gönderir, Google
  yanıt vermezse saatte bir yeniden dener. Gönderilen hafta `/var/lib/eduivme-telegram/traffic-weekly` dosyasında tutulur.
  Ziyaretçi, sayfa, kaynak, şehir ve ülke yalnız çerez bandında "Kabul et" diyenlerden gelir.
- Onay oranı (18.12.2026): sitelerde bandda yapılan **ilk** seçim `POST /api/consent-choice` ile gateway'deki kimliksiz
  sayaçlara eklenir (`services/api-gateway/Consent/ConsentChoices.cs`). Yalnız site, seçim, cihaz türü (User-Agent'tan),
  gelinen sitenin kısa adı ve sayfa adresinin ilk bölümü (site başına en çok 40 ad) sayılır; çerez, IP veya kimlik
  tutulmaz. Prometheus'ta `eduplatform_gateway_consent_choices_total`, `..._sources_total`, `..._pages_total`.
  `/trafik` site başına onay oranını, "tahmini toplam = GA ziyaretçisi ÷ kabul oranı" (en az 5 kabulle) ve reddedenlerin
  cihaz/kaynak dağılımını ekler. Prometheus 15 gün tuttuğu için onay sayıları en çok son 14 güne göredir.
  eduivme.com ve masterhizliokuma.com'da bu yol Caddy'de ayrıca açılır; diğer siteler zaten bütün `/api/*` yollarını
  gateway'e gönderir.

Google Analytics bağlantısı (bir kez):

1. Google Cloud'da bir proje açın, **Google Analytics Data API** ve **Google Analytics Admin API**'yi etkinleştirin.
2. Bir hizmet hesabı oluşturun ve JSON anahtarını indirin.
3. Raporlanacak her GA4 mülkünde **Yönetici → Mülk erişim yönetimi** bölümünden hizmet hesabının e-postasını
   **Görüntüleyen** rolüyle ekleyin. Rapor, hesabın görebildiği bütün mülkleri listeler; yeni site için yalnız bu adım yeter.
4. Anahtarı sunucuya koyun (içeriği hiçbir yere yapıştırmayın):
   `install -m 400 -o 65534 -g 65534 <indirilen>.json /var/lib/eduivme-telegram/ga-service-account.json`
   Bot dosyayı her yeni token alırken okur; yeniden başlatma gerekmez.

Kurulum (sunucuda, bir kez, izleme başlatılmadan önce):

```bash
install -d -m 755 /var/lib/eduivme-metrics
install -d -m 700 -o 65534 -g 65534 /var/lib/eduivme-telegram
cp infrastructure/systemd/eduivme-db-backup@.service infrastructure/systemd/eduivme-telegram-backup.* /etc/systemd/system/
systemctl daemon-reload
systemctl enable --now eduivme-telegram-backup.path
```

Botta `/kimlik` yazıp çıkan sayıyı `.env` içindeki `TELEGRAM_COMMAND_USER_IDS` değerine ekleyin ve `telegram-bot`
container'ını yeniden oluşturun.

## Deploy checklist

Ayrıntılı migration, backup/restore, secret rotation, canary ve rollback adımları
[staging operasyon runbook'unda](OPERATIONS_RUNBOOK.md) tutulur.

Her release'te:

- CI build, test, vulnerability ve Compose gate'leri yeşil olmalı.
- Migration planı ve rollback image SHA'sı hazır olmalı.
- Önce staging'de smoke ve readiness testleri çalıştırılmalı.
- Production canary/ilk replica sonrası 15 dakika 5xx ve p95 izlenmeli.
- Rabbit backlog, Redis memory ve DB connection pool normal olmalı.
- Eşik aşılırsa yeni rollout durdurulmalı veya önceki immutable image SHA'sına
  dönülmelidir.

## Servis başına sürüm etiketi (23.12.2026)

Production'da servisler farklı commit'lerden gelen imajlarla çalışır; tek bir `RELEASE_TAG` bu durumu
anlatamaz. Bu yüzden her imajın `.env`'de kendi etiket değişkeni vardır: imaj adı büyük harfe çevrilir,
tireler alt çizgi olur ve sonuna `_TAG` eklenir (`identity-service` → `IDENTITY_SERVICE_TAG`,
`site-management-web` → `SITE_MANAGEMENT_WEB_TAG`). Değişken boşsa `RELEASE_TAG` kullanılır.

- `.env`'deki değer, o imajın **canlıda çalışan** sürümüdür. Bir konteyner yeniden oluşturulursa
  (elle `up`, ayar değişikliği) aynı imajla geri gelir; eski ya da yayınlanmamış bir sürüme atlamaz.
- Bir servisi ve migrator'ünü aynı imaj çalıştırır, bu yüzden ikisi aynı etiketi paylaşır.
- Sunucu yeniden başladığında etiketler kullanılmaz: systemd yalnızca var olan konteynerleri başlatır
  (`stop` / `up --no-recreate`).

Bir servisi yayınlamak:

```bash
cd /opt/eduivme
infrastructure/scripts/pull-release-images.sh <commit> maxkampus staff-portal   # yalnız bu imajlar
# yedek: /root/backups/release-<commit>/ (.env ve çalışan imaj listesi)
sed -i 's/^MAXKAMPUS_TAG=.*/MAXKAMPUS_TAG=<commit>/' .env
docker compose --env-file .env -p eduivme-production <tüm overlay'ler> up -d --no-deps --no-build --pull never maxkampus
```

`pull-release-images.sh` çektiği her imajın değişkenini komut satırında `<commit>`'e eşitler; `.env`'de
kalan eski bir etiket çekilecek sürümü değiştirmez. Servis adı verilmezse yığının bütün imajlarını çeker.
Geri almak için `.env`'deki değişkeni önceki sürüme yazıp aynı `up -d --no-deps` komutunu çalıştırın.
`--remove-orphans` kullanmayın: başka overlay'lerden başlatılan servisleri siler.

## Otomatik imaj temizliği (23.12.2026)

Her yayın sunucuya yeni imajlar çeker; eskiler silinmezse disk dolar (23.12.2026'da 772 imaj, 43 GB).
13.11.2026'da kapatılan `docker image prune -af` gece işi geri alma imajlarını da siliyordu. Yerine
`infrastructure/scripts/prune-release-images.sh` her gece 00:31'de çalışır ve her eduivme imajı için şunları tutar:

- çalışan ya da durmuş her konteynerin kullandığı imajı;
- `.env`'deki `<SERVİS>_TAG` sürümünü (konteyner henüz ona geçmemiş olsa bile);
- çalışan sürüm ile `.env` sürümünün eskisinden sonra derlenmiş bütün sürümleri (çekilmiş ama yayınlanmamış);
- ondan önceki en yeni iki sürümü (geri alma için, `KEEP_PREVIOUS`).

Gerisini zorlamadan `docker rmi` ile siler; başka depoların imajlarına (postgres, redis ...) dokunmaz.
Silinen bir sürüm GHCR'da durur: `pull-release-images.sh <commit> <servis>` ile geri çekilir.

```bash
# kurulum (bir kez)
install -m 0644 /opt/eduivme/infrastructure/scripts/eduivme-image-prune.cron /etc/cron.d/eduivme-image-prune
# ne sileceğini görmek için
/opt/eduivme/infrastructure/scripts/prune-release-images.sh --dry-run
```

Kayıt: `/var/log/eduivme-image-prune.log`.
