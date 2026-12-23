# Yapay zekâ servisi (ai-service) yayın talimatı

ADR-005. Kod hazırlığı tamam (imaj iş akışı, üretim overlay'i, çekme betiği). **Yayın kullanıcı onayıyla yapılır.** Sunucu,
`.env` dosyasına `AI_CONNECTION_STRING` yazıldığı yayında ai-service'i de alır; bu anahtar yoksa hiçbir şey değişmez.

GPU sunucusu bu yayının önkoşulu değildir: onsuz yalnız bulut sağlayıcılar (Claude, OpenAI, Gemini) çalışır; arama, belge
dönüştürme ve seslendirme kapalı kalır. GPU sunucusu sonradan eklenir (`docs/AI_GPU_SERVER_KURULUM.md`).

## 1. Sunucu hazırlığı

1. PostgreSQL'de ayrı veritabanı ve en az yetkili rol: `ai_db` veritabanı, yalnız `ai` şeması.
2. `.env` (komutları kullanıcı çalıştırır; değerler hiçbir yere yazdırılmaz):

   | Anahtar | Açıklama |
   |---|---|
   | `AI_CONNECTION_STRING` | `ai_db` veritabanı ve rolü |
   | `AI_KEY_ENCRYPTION_KEY` | 32+ rastgele karakter (`openssl rand -base64 48`). Sağlayıcı anahtarlarını şifreler. **Bir kez yazılır, değişmez**; değişirse panelden bütün sağlayıcı anahtarları yeniden girilir. Yedeğini güvenli bir yerde tutun. |
   | `AI_BOOTSTRAP_ANTHROPIC_API_KEY` | İsteğe bağlı. İlk açılışta Claude sağlayıcısını kaydeder; sonra `.env`'den silinebilir (anahtar veritabanında şifreli durur). |
   | `AI_MONTHLY_API_BUDGET` | İsteğe bağlı; ilk aylık bulut bütçesi (TL, varsayılan 10000). Sonra panelden değişir. |
   | `AI_SERVICE_URL` | `http://ai-service:8080`. İçerik servisi (ve sonra öğrenme servisi) ai-service'e bununla ulaşır; yoksa soru taslakları kapalıdır. |
   | `AI_WORKER_SEARCH_URL`, `AI_WORKER_CONVERT_URL`, `AI_WORKER_SPEECH_URL` | GPU sunucusu kurulunca (ör. `http://10.8.0.2:8011`); boşken o yetenek kapalıdır. |
   | `CONTENT_SEARCH_INDEX` | `true`: yayımlanmış ders sayfaları arama indeksine eşitlenir. Arama işçisi çalışmadan açmayın. |

   `INTERNAL_SERVICE_API_KEY`, `JWT_*` ve `RABBITMQ_*` zaten vardır.
3. `CONTENT_AI_API_KEY` artık kullanılmaz; `.env`'den silinir.

## 2. Yayın sırası

1. Yedek: yeni veritabanı boş olduğu için yalnız olağan yedek.
2. İmajları çek: `infrastructure/scripts/pull-release-images.sh <commit>` (çıktıda `OK …/ai-service` görünmeli; betik
   overlay listesine `-f docker-compose.ai.production.yml` ekler).
3. Aynı overlay listesiyle:
   ```bash
   AI_SERVICE_TAG=<commit> docker compose --env-file .env -p eduivme-production <overlay listesi> run --rm ai-migrations
   AI_SERVICE_TAG=<commit> docker compose --env-file .env -p eduivme-production <overlay listesi> up -d ai-service
   # Sonra .env'deki aynı *_TAG değişkenlerini <commit> yapın; yoksa yeniden oluşturulan konteyner eski imaja döner (docs/CI_CD_AND_PRODUCTION_MONITORING.md, "Servis başına sürüm etiketi").
   ```
   `ai-migrations` şemayı kurar (dört migration: `InitialAi`, `JobsEvalsSettings`, `PromptVariants`, `Conversations`) ve ilk kullanım
   alanlarını ekler (`content.question-draft`, `ai.verify.blind-solve`, `ai.verify.grounding`, `ai.moderation`, `learning.tutor`). İkinci çalıştırma hiçbir
   şeyi değiştirmez.
4. Gateway'i, içerik servisini, kimlik servisini ve bildirim servisini yeniden başlat (gateway ve kimlik servisi
   `Ai__Enabled` alır; içerik servisi `AI_SERVICE_URL` alır; bildirim servisi yeni `platform-staff-email` kuyruğunu
   dinlemeye başlar). Kimlik servisi bundan sonra hesap silmeden önce ai-service'in yanıtını bekler.
5. systemd dosya listesine `docker-compose.ai.production.yml` eklenir (diğer overlay'ler gibi).

## 3. Panelde ilk ayarlar (yönetici)

1. Yapay Zekâ › Sağlayıcılar ve modeller: Claude sağlayıcısı görünür (bootstrap anahtarı verildiyse); **Dene**.
2. Modelin fiyatlarını girin (TL / 1 milyon jeton; girdi, çıktı, önbellekten girdi). Fiyat 0 kalırsa bütçe hiç dolmaz.
3. Kullanım alanları: `content.question-draft` için modeli ve "Nerede çalışsın" seçimini doğrulayın.
4. Kullanım ve maliyet: aylık bütçe (başlangıç 10.000 TL).
5. İçerik rollerine (yazar, inceleyici, yayımcı) ek izin gerekmez; istemleri görürler.
6. Konuşmalar ve uyarılar › Ayarlar: uyarı e-postası alıcılarını (her satıra bir adres) ve işaretlenen iletide öğrenciye
   verilen yanıtı gözden geçirin. Öğrenci sohbeti açılana kadar bu sayfa boş kalır.

## 4. Doğrulama

- `docker compose … ps ai-service`: healthy.
- Panel › Yapay Zekâ sayfaları açılıyor; bir modelde **Dene** yanıt veriyor.
- İçerik Stüdyosu › Yeni soru › "Yapay zekâyla taslak yaz": tahmin satırı ve bir taslak geliyor.
- Kullanım ve maliyet sayfasında bu çağrı ve maliyeti görünüyor.
- Dışarıdan `https://<alan adı>/internal/ai/v1/...` 404 veriyor (iç API gateway'den geçmez).

## 5. Geri alma

- ai-service uzun süre kapalı kalacaksa kimlik servisi de overlay'siz yeniden başlatılmalıdır; yoksa hesap silme
  talepleri ai-service'in yanıtını bekler.
- ai-service'i durdurmak: `docker compose … stop ai-service`. İçerik servisinde soru taslakları "açık değil" olur; başka
  hiçbir işlev etkilenmez (hiçbir servis açılışta ai-service'e bağımlı değildir).
- Tamamen çıkarmak: `.env`'den `AI_CONNECTION_STRING` ve `AI_SERVICE_URL` kaldırılır, gateway ve içerik servisi yeniden
  başlatılır. Veritabanı durur; yeniden açıldığında kaldığı yerden devam eder.
- Önceki sürüme dönmek: `RELEASE_TAG` önceki commit. Migration'lar geri alınmaz; eski sürüm yeni sütunları yok sayar
  (yalnız ekleme yapılır).

## 6. Sonrası

- GPU sunucusu: `docs/AI_GPU_SERVER_KURULUM.md`; ardından panelde yerel sağlayıcı ve model, `.env`'de işçi adresleri.
- Öğrenci verisi (D2) hukuk paketi tamamlanmadan hiçbir bulut sağlayıcıya gitmez. Bunu açan kurulum anahtarı
  `Ai__PersonalDataToCloud` compose dosyalarında yoktur (varsayılan kapalı); açıldıktan sonra da kurumun ayarı ve
  kullanım alanının model listesi izin vermedikçe ve metin gizlenmedikçe hiçbir ileti buluta gitmez.
