# İçerik Stüdyosu (content-service) yayın talimatı

ADR-002'ye göre içerik servisi F1–F5 bitince **tek yayında** canlıya çıkar. Bu talimat o yayının adımlarıdır. Kod tarafı
(2. adım) 09.12.2026'da tamamlandı: sunucu, `.env`'e içerik anahtarlarını yazdığı yayında içerik servisini de alır.
Anahtarlar yoksa hiçbir şey değişmez.

## 1. Sunucu hazırlığı
1. PostgreSQL'de ayrı veritabanı ve en az yetkili rol: `content` veritabanı, yalnız `content` şeması. `.env`'e
   `CONTENT_CONNECTION_STRING`.
2. Medya diski (250 GB) bağlanır, `.env`'e `CONTENT_MEDIA_PATH` (MinIO verisi) ve `CONTENT_MINIO_PASSWORD`.
   Sunucu dışı yedek: MinIO kovası (`content-assets`) günlük olarak yedek hedefe eşitlenir; video asılları doğrulandıktan sonra yedeğe.
3. Sandbox alan adı (ör. `sandbox.eduivme.com`) DNS'te sunucuya, LiteSpeed/vekil sunucuda gateway'e yönlenir; yalnız
   `/api/content/sandbox/` ve `/api/content/media/` yolları sunulur (gateway bu iki yolu oturumsuz geçirir; anahtar adresteki
   imzalı jetondur), panel ve API oturum çerezleri bu alan adına gönderilmez (ayrı alan adı olduğu için gitmez).
   `.env`: `CONTENT_SANDBOX_HOST`, `CONTENT_SANDBOX_KEY` (32+ karakter, başka hiçbir yerde kullanılmayan).
   Karar (10.12.2026): `sandbox.eduivme.com`. LiteSpeed'de eduivme.com sanal sunucusunun takma adlarına eklenir ve
   eduivme.com sertifikası bu adla genişletilir (`--expand`); Caddy'de `sandbox.eduivme.com:80` bloğu yalnız bu iki yolu
   gateway'e geçirir, gerisi 404. Gateway bu iki yolda ziyaretçinin `Host` başlığını korur (`RequestHeaderOriginalHost`);
   içerik servisi yalnız `CONTENT_SANDBOX_HOST` adına yanıt verir. Caddyfile bağlama (bind-mount) ile okunduğu için
   değişiklikten sonra `production-edge` yeniden oluşturulur.
4. Yapay zekâ taslakları ai-service yayına alınana kadar kapalıdır (ADR-005, `docs/AI_RELEASE_RUNBOOK.md`); açmak için `.env`'e
   `AI_SERVICE_URL=http://ai-service:8080`. `CONTENT_AI_API_KEY` artık kullanılmaz, `.env` dosyasından silinebilir.

## 2. Yayın PR'ı (kod) — tamam (09.12.2026)
- `.github/workflows/production-images.yml`: `content-service` ve `target: worker` ile `content-worker` imajları her
  main birleştirmesinde yapılır.
- `infrastructure/scripts/pull-release-images.sh`: `.env`'de `CONTENT_CONNECTION_STRING` varsa `CONTENT_MEDIA_PATH`,
  `CONTENT_MINIO_PASSWORD`, `CONTENT_SANDBOX_HOST`, `CONTENT_SANDBOX_KEY` de istenir; `content-service content-worker`
  imajları denetlenerek, `content-minio` imajı denetimsiz çekilir ve `-f docker-compose.content.production.yml` eklenir.
- CI üretim overlay'ini bu listeyle derleyip denetler; sözleşme testi yayın kuralını korur.
- Önceden: gerçek ffmpeg ve tarayıcı denemeleri (Ketcher, etkinlik önizlemesi) CI'da çalışır.

## 3. Yayın sırası
1. Yedek (veritabanı).
2. İmajları çek (`pull-release-images.sh <commit>`; çıktıda `OK …/content-service`, `OK …/content-worker` ve
   `OK content-minio` görünmeli). Sonra aynı overlay listesiyle:
   ```bash
   RELEASE_TAG=<commit> docker compose --env-file .env -p eduivme-production <overlay listesi> up -d content-minio
   CONTENT_SERVICE_TAG=<commit> docker compose --env-file .env -p eduivme-production <overlay listesi> run --rm content-migrations
   CONTENT_SERVICE_TAG=<commit> CONTENT_WORKER_TAG=<commit> docker compose --env-file .env -p eduivme-production <overlay listesi> up -d content-service content-worker
   # Sonra .env'deki aynı *_TAG değişkenlerini <commit> yapın; yoksa yeniden oluşturulan konteyner eski imaja döner (docs/CI_CD_AND_PRODUCTION_MONITORING.md, "Servis başına sürüm etiketi").
   ```
   `content-assets` kovasını servis ilk dosya yüklemesinde kendisi oluşturur; medya diskinin sahipliği `docker logs content-minio` ile denetlenir.
3. Gateway'i `Content__Enabled` ile yeniden başlat; panelde İçerik Stüdyosu görünür.
4. İçerik yöneticisi şablonları (LGS, TYT, AYT) ve kütüphaneleri hazırlar; yazar/inceleyici/yayımcı izinleri Identity'den verilir.
5. Hızlı Okuma aktarımı: `content-packs/content-transfer/reading-texts/README.md`.
6. Doğrulama: bir görsel, bir video (işçi HLS üretir), bir H5P paketi (sandbox alan adından açılır), bir test kitapçığı.
