# ADR-005: Yapay zekâ altyapı servisi (ai-service)

**Durum:** Kabul edildi, 9 Aralık 2026 (kullanıcı kararları, aynı gün)

> Numara notu: bu karar ilk olarak ADR-004 adıyla yazıldı; aynı gün maxöğren kararı (`ADR-004-learning-service.md`) aynı numarayla
> önce birleşti. Karışmasın diye bu belge ADR-005 oldu. Proje notlarında ve o günkü yazışmalarda "ADR-004 (ai-service)" bu belgedir.

Ayrıntılı inceleme ve araştırma: "AI Altyapı Servisi (ai-service): ai_teach İncelemesi ve Mimari Öneri"
(Claude Docs) ve proje notu `ai-service-analiz-2026-12-09.md`. Taşıma haritası: `docs/AI_SERVICE_MIGRATION_MAP.md`.
Hukuk taslakları: `docs/legal/YAPAY_ZEKA_YASAL_TASLAKLAR_2026-12-09.md`.

## Bağlam

- content-service (ADR-002 F5) soru taslaklarını doğrudan Anthropic API'sine gidip üretiyor; anahtarı kendisi tutuyor
  (`AnthropicQuestionDrafter`, `Content:Ai:ApiKey`). Başka servisler (speed-reading metin onarımı, coaching önerileri,
  ileride learning-service) aynı işi ayrı ayrı yaparsa anahtar, maliyet, kişisel veri politikası ve kalite denetimi
  dağılır.
- Ayrı bir depoda geliştirilen `ai_teach` (yapay zekâ destekli bireysel öğretim) OpenAI uyumlu bir dil modeli geçidi,
  görev bazlı model ataması, yerel/bulut ayrımı, anahtarsız çözümle cevap anahtarı denetimi, kaynak hakemi, etiketli
  ölçüm setleri, Türkçe arama (turkish-e5-large + BM25 + Qdrant) ve Docling ile belge dönüşümü içeriyor. ai_teach tek
  uygulamalı bir monolit; servisler arası kullanım için çağıran kimliği, maliyet kaydı, dayanıklılık, yapılandırılmış
  çıktı ve sürümlü istemler eksik.
- Model erişimi iki dünyadan olacak: bulut API'leri (Claude, Gemini, OpenAI) ve kullanıcının kendi GPU sunucusu
  (ASUS Ascent GX10: NVIDIA GB10, ARM, 128 GB birleşik bellek). GPU sunucusu üretim sunucusundan ayrı bir yerde.

## Karar

1. **Yeni `ai-service`, platformdaki bütün yapay zekâ üretiminin tek kapısıdır.** Hiçbir servis bir model sağlayıcısına
   doğrudan gitmez; sağlayıcı anahtarları yalnız ai-service'tedir. content-service'teki doğrudan Claude çağrısı
   kaldırılır.
2. **Kendimiz yazıyoruz (.NET); hazır bir LLM ağ geçidi (LiteLLM vb.) kullanılmaz.** Sebep: kurallar platforma özgü
   (veri sınıfı, kurum kotası, doğrulayıcılar, istem yayım kapısı), tek çalışma ortamı ve sağlayıcıya özgü özelliklere
   (Claude istem önbelleği) tam erişim.
3. **Dört adaptör, tek arayüz.** Yerel (vLLM / Ollama, OpenAI uyumlu), OpenAI, Gemini (OpenAI uyumlu uç; kısıtlar yetenek
   tablosunda), Claude (doğrudan Anthropic Messages API'si; OpenAI uyumlu katmanı test amaçlıdır ve istem önbelleği
   sunmaz). Hepsi `IChatModel` arayüzünün arkasındadır; arayüz Microsoft.Extensions.AI `IChatClient` ile aynı anlamı
   taşır, ileride doğrudan ona geçilebilir.
4. **Model başına yetenek tablosu.** JSON şeması (tam / kısıtlı / yok), düşünmeyi kapatma, istem önbelleği, görsel girdi,
   akış sonunda token kaydı, giriş/çıkış fiyatı (TL / 1M token), izin verilen veri sınıfları. Yönlendirici bir işi
   ancak gereken yetenekleri taşıyan modele gönderir.
5. **Veri sınıfları ve politika.**

   | Sınıf | Ne | Kural |
   | --- | --- | --- |
   | D0 | Kişisel veri yok (müfredat, soru, okuma metni) | Yerel ya da API, serbest |
   | D1 | Takma kimlikli öğrenme verisi | Yerel; API yalnız maskeleme + yönetici onayıyla |
   | D2 | Öğrencinin serbest metni / görseli | Yerel ya da API; API yalnız kurum ayarı açıksa ve maskelenerek; görsel D2 şimdilik yalnız yerel |
   | D3 | Özel nitelikli veri | Hiçbir modele gönderilmez |

   Veri sınıfını çağıran beyan eder; ai-service kullanım alanı kaydıyla karşılaştırır, uyuşmazlıkta 403 döner. Yedek
   model zinciri yalnız aynı sınıfa izin verilen sağlayıcılar arasında çalışır. D2'nin API'ye gitmesi hukuk paketi
   (standart sözleşmeler ve aydınlatma metinleri) tamamlanana kadar kapalıdır.
6. **Kullanım alanı (use).** Her iş bir anahtarla kayıtlıdır (örn. `content.question-draft`): sahibi servis, veri
   sınıfı, varsayılan yön (Yerel / API / Otomatik), model sırası, token sınırı, çıktı sözleşmesi. Otomatik yön: GPU
   kuyruğu kısaysa yerel, değilse bütçe izin veriyorsa API.
7. **GPU önceliği.** Canlı öğrenci istekleri önde; toplu içerik işleri GPU boşken çalışır. Kuyruk uzarsa "Otomatik"
   işler API'ye kayar; "Yerel" işler bekler. İş başlamadan süre ve TL tahmini verilir.
8. **Her şey yönetim panelinden yönetilir.** İstem metinleri ve model varyantları, değişkenler, çıktı şeması, model
   ayarları, yönlendirme, ölçüm setleri, bütçe/kota, saklama, sağlayıcılar ve anahtarlar ai-service veritabanındadır.
   Kodda istem metni bulunmaz.
   - İstem yayımı: editör (içerik rolleri) yazar ve ölçümü çalıştırır; ölçüm geçerse kendisi yayımlar, geçmezse
     yayımlama kapalıdır. Sistem yöneticisi her zaman yayımlar, geri alır, kilitler.
   - Çıktı sözleşmesi korunur: çağıran servisin beklediği zorunlu alanları silen değişiklik kaydedilmez.
   - Her sürüm saklanır; JSON dışa/içe aktarma vardır. Üretilen her içerik sağlayıcı, model, istem sürümü ve
     parametreleri taşır.
9. **Doğrulayıcılar** (anahtarsız çözüm, kaynak hakemi) varsayılan olarak üreticiden farklı dünyada çalışır
   (bulutta üretileni yerel, yerelde üretileni bulut denetler; D0 için).
10. **Konuşmalar ve saklama.** Sistem yöneticisi konuşmaları tam, editör maskeli (takma kimlik, kurum yok) görür; her
    görüntüleme erişim kaydına girer. Moderasyon GPU'daki yerel modelle yapılır (GPU yoksa kural tabanlı yedek);
    uyarı yöneticiye ve editöre panelde anında ve e-postayla gider. Saklama: ham konuşma 90 gün, moderasyon uyarılı
    konuşma 1 yıl, ölçüm setine alınan örnek süresiz ama anonim, token/maliyet kaydı 2 yıl ve kişisiz. Silmeden bir
    hafta önce haftalık toplu özet; konuşmalar haftalık ertelenebilir; silme ayarı yöneticidedir. Hesap silme ve KVKK
    silme talebi erteleme ve kapatma ayarına tabi değildir. Her erteleme ve ayar değişikliği zorunlu gerekçeyle
    kaydedilir.
11. **Kurum ayarı** (D2 için yerel / API): yalnız sistem yöneticisi değiştirir; kurum yöneticisi personel portalında
    yalnız görür.
12. **Bütçe.** Başlangıç aylık API bütçesi 10.000 TL (panelden değişir). Aşılınca "Otomatik" işler yerele döner;
    yalnız "API" işler yönetici onayı bekler.
13. **ai_teach EduPlatform'a erir.** Başka bağlantı kalmaz; ai_teach dondurulmuştur. Parçalar ai-service,
    content-service, learning-service ve curriculum-service'e taşınır (`docs/AI_SERVICE_MIGRATION_MAP.md`).

## Servis bilgileri

| | |
| --- | --- |
| Dizin | `services/ai-service` (`Ai.Domain`, `Ai.Application`, `Ai.Infrastructure`, `Ai.API`) |
| Veritabanı | kendi veritabanı, şema `ai` |
| Yerel port | 5015 (veritabanı 5441) |
| Gateway | `/api/ai/**` (yönetim), `Ai:Enabled` anahtarıyla açılır |
| İç uçlar | `/internal/ai/v1/**`, iç servis anahtarıyla; gateway'den geçmez |
| Kimlik | yönetim uçları `SystemAdmin` ya da `Permissions.Ai.*`; iç uçlar `X-Internal-Service-Key` + `X-Caller-Service` |
| Yayın | A0–A3 bitene kadar yalnız geliştirme overlay'iyle (`docker-compose.ai.yml`); canlıya kullanıcı onayıyla |

## API (iç uçlar)

| Uç | Ne yapar |
| --- | --- |
| `POST /internal/ai/v1/uses/{useKey}/complete` | Eşzamanlı yanıt; JSON şeması varsa doğrulanmış çıktı; yanıtta sağlayıcı, model, istem sürümü, token, TL ve izleme kimliği |
| `POST /internal/ai/v1/uses/{useKey}/stream` | SSE akış (A4): `delta` parçaları, sonra `done` |
| `POST /internal/ai/v1/conversations`, `/conversations/{id}/messages`, `/messages/stream` | Öğrenci konuşması: moderasyon, maskeleme, saklama (A4) |
| `GET /internal/ai/v1/institutions/{id}/setting` | Kurumun öğrenci metni ayarı (A4) |
| `POST /internal/ai/v1/jobs` | 202 + iş kimliği; sonuç `ai.job.completed.v1` / `ai.job.failed.v1` olayı (A2) |
| `POST /internal/ai/v1/verify/blind-solve` | Soruları anahtarsız çözdürür, uyuşmazlık listesi döner (A2) |
| `POST /internal/ai/v1/verify/grounding` | Yanıt cümlelerini kaynaklara göre denetler (A2) |
| `POST /internal/ai/v1/embeddings`, `/search` | Türkçe gömme ve kaynak araması (A3) |

İstek gövdesi: `variables` (istem değişkenleri), isteğe bağlı `route` (Yerel / API / Otomatik / belirli sağlayıcı),
`dataClass`, `institutionId`, `subject` (takma kimlik). Zorunlu başlıklar: iç servis anahtarı, `X-Caller-Service`,
yazma uçlarında `Idempotency-Key`. Hatalar `application/problem+json`: veri sınıfı uyuşmazlığı 403, kota aşımı 429,
model hatası 502, uygun model yok 503.

## Yönetim (panel: `admin.eduivme.com` → Yapay Zekâ, `/yapay-zeka`)

Sağlayıcılar, Modeller, Kullanım alanları, İstemler, Kuyruk ve işler, Kullanım ve maliyet, Bütçe ve kotalar, Kurum
ayarları, Konuşmalar, Ölçüm, Erişim kaydı. Yetkiler (`PlatformPermissions.Ai`):

| Yetki | Kim |
| --- | --- |
| `Permissions.Ai.Manage` (sağlayıcı, anahtar, model, yönlendirme, bütçe, saklama, kurum ayarı) | yalnız sistem yöneticisi |
| `Permissions.Ai.Prompts` (istem yazma, ölçüm, ölçümden geçince yayımlama) | içerik rolleri ve yönetici |
| `Permissions.Ai.Usage` (kullanım ve maliyet raporu) | yönetici |
| Konuşmalar ve uyarılar (maskeli konuşmalar, moderasyon uyarıları, erteleme) | içerik rolleri ve yönetici; tam görünüm, silmeyi durdurma, kurum ayarı ve erişim kaydı yalnız yönetici |

## Aşamalar

| Aşama | Kapsam |
| --- | --- |
| A0 | Bu ADR, hukuk taslakları, ai_teach taşıma haritası |
| A1 | Servis iskeleti; sağlayıcı ve model kaydı, yetenek tablosu; dört adaptör; kullanım alanı yönlendirmesi ve veri sınıfı politikası; kullanım ve maliyet defteri; gateway, CI, compose; content-service soru taslaklarının ai-service'e geçişi |
| A2 | İş API'si ve olaylar, GPU öncelik kuyruğu, istem defteri ve yayım kapısı, ölçüm setleri, doğrulayıcılar, bütçe ve kota, panel sayfaları |
| A3 | Arama ve belge dönüşümü işçileri, embedding/arama API'si, seslendirme, GX10 (vLLM, ARM) ve WireGuard kurulum talimatı, yerel moderasyon |
| A4 | Konuşmalar, maskeleme, moderasyon uyarıları, saklama ve silme, kurum ayarı, akışlı sohbet; learning-service ile birlikte |

**Durum (09.12.2026):** A0–A3 ve A4'ün ai-service tarafı main'de (konuşmalar, maskeleme, moderasyon uyarıları ve
e-postası, saklama ve silme, erteleme, erişim kaydı, kurum ayarı, hesap silme zincirine katılım, akış). A4'ten kalan:
konuşmayı başlatan öğrenci ekranı ve kurum yöneticisinin ayarı personel portalında görmesi, öğrenme modülüyle birlikte.
`Ai__PersonalDataToCloud` hukuk paketi tamamlanana kadar kapalıdır. Yayın hazırlığı tamam (`docker-compose.ai.production.yml`, imaj iş akışı,
`docs/AI_RELEASE_RUNBOOK.md`); canlıya alınması kullanıcı onayını, GPU sunucusu kullanıcının kurulumunu
(`docs/AI_GPU_SERVER_KURULUM.md`) bekler.

## Sonuçlar

- Kişisel veri A4'e kadar ai-service'e gelmez (D0 ve takma kimlikli D1). A4 ile hesap silme zincirine katılır:
  ai-service'in açık olduğu kurulumda Identity, silmeden önce `Ai` katılımcısının yanıtını bekler (`Ai__Enabled`).
- Maliyet ve kullanım her istek için kayıtlıdır; OpenTelemetry GenAI adları (`gen_ai.*`) kullanılır.
- Bir sağlayıcı ya da GPU sunucusu kapalıyken iş, ayarına göre başka bir izinli modele geçer ya da 503 döner; öğrenci
  akışları dil modeli olmadan çalışan yola düşer.
- Yeni bir sağlayıcı eklemek yalnız yeni bir adaptör ve panelden kayıt ister; çağıran servisler değişmez.
