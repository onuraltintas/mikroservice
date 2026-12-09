# ai_teach → EduPlatform taşıma haritası

**Karar (ADR-004, 9 Aralık 2026):** ai_teach EduPlatform'a erir; ayrı ürün olarak kalmaz ve arada bağlantı bırakılmaz.
ai_teach deposu dondurulmuştur (yeni geliştirme yok); taşıma sırasında yalnız kaynak olarak okunur. Kaynak sürüm:
`onuraltintas/ai_teach` commit `40cd52f` (9 Aralık 2026).

Kural: taşınan her parça EduPlatform kurallarına uyar (Clean Architecture, servis başına veritabanı, yalnız sürümlü HTTP
ve olay, outbox, ProblemDetails, idempotency, OpenTelemetry, `PlatformPermissions`, İngilizce kod adları, TDD). Saf kural
sınıfları testleriyle birlikte taşınır; giriş-çıkış katmanı yeniden yazılır.

## Backend

| ai_teach | Ne yapıyor | Hedef | Aşama | Not |
| --- | --- | --- | --- | --- |
| `LlmGecidi/ILlmIstemcisi`, `OpenAiUyumluIstemci` | OpenAI uyumlu istemci, akış, görsel mesaj, düşünmeyi kapatma | ai-service `Ai.Infrastructure/Providers` (`OpenAiCompatibleChatModel`) | A1 | Akış sonunda `usage` okunur |
| `LlmGecidi/IstemDuzeni` | Uzun kaynağı istemin başına alır (önek önbelleği) | ai-service istem kurucu | A2 | Claude'da `cache_control` ile |
| `Api/Llm/SaglayiciKurallari` | Adresten yerel/bulut ayrımı, görev açıklamaları | ai-service `Ai.Domain/ProviderRules` | A1 | "Kendi sunucumuz" türü eklenir |
| `Api/Llm/LlmGorevServisi`, `LlmYonetimController` | Görev → sağlayıcı ataması, şifreli anahtar | ai-service kullanım alanı kaydı + yönetim uçları | A1 | Enum yerine tablo |
| `Veri/Varliklar/Llm.cs` | Sağlayıcı ve görev ataması tabloları | ai-service `ai` şeması | A1 | |
| `Api/Icerik/Paket/*` (`PaketUretici`, `TaslakCozucu`, `PaketDenetcisi`, `SoruKusurlari`) | Konu paketi üretimi, anahtarsız çözüm, kusur denetimi | Üretim akışı ai-service işi; paket türü content-service | A2 | `TaslakCozucu` → `verify/blind-solve` |
| `Api/KaynakliSoru/*` (`YanitHakemi`, `HakemKurallari`, `AtifKurallari`) | Kaynaklı soru-cevap, cümle cümle hakem | ai-service `verify/grounding`; öğrenci akışı learning-service | A2 / A4 | |
| `Api/Olcum/*` | Etiketli setler, model karşılaştırma, Sokratik uyum | ai-service ölçüm | A2 | |
| `Api/Kalite/*` | Geri bildirim, hakem ve takip denemeleri | ai-service ölçüm + panel | A2 | |
| `Api/Arama/*`, `arama/` (Python) | İndeks eşitleme, turkish-e5-large + BM25 + Qdrant | ai-service arama işçisi | A3 | Doğruluk kaynağı content-service yayımları |
| `Api/Icerik/DonusumIstemcisi`, `donusum/` (Python) | Docling ile PDF/Office → Markdown, formül ve tablo denetimi | ai-service belge işçisi | A3 | `network_mode: host` yerine iç ağ |
| `Api/Atolye/Seslendirici`, `ses/` | Piper Türkçe seslendirme | ai-service ses yeteneği | A3 | |
| `Api/Atolye/*` (oyunlar, podcast, soru seti, etkinlikler, simülasyon üretimi) | Etkinlik üretimi | Üretim: ai-service; içerik türleri: content-service (F4 şablon oyunlarıyla birleşir) | A2 + content | |
| `Api/Senaryo`, `Api/KavramHaritasi`, `Api/AcikUclu` (rubrik), `Api/Beceri` | Dallanmalı senaryo, kavram haritası, rubrik, beceri görevi | content-service içerik türleri; değerlendirme learning-service | Learning | |
| `Ogrenme/Motor/*` (`OgrenmeMotoru`, `TekrarMotoru`, `TekrarPlanlayici`, `SonTestDegisimi`) | Aşama 0–6 durum makinesi, ipucu merdiveni, son test 4/5, 1-3-7-21 tekrar | learning-service | A4 / Learning | Saf; testleriyle taşınır |
| `Ogrenme/Paket/*` (`KonuPaketi`, `PaketDogrulayici`) | Konu paketi şeması ve doğrulayıcısı | content-service içerik türü (`lesson-flow/1` önerisi) | Learning | Bölme kararı Learning tasarımında |
| `Api/Ogrenci/*` (oturum, sohbet istemi, kart, deneme sınavı, açıklama değerlendirici) | Öğrenci çalışma akışı | learning-service; istemler ai-service defterine | A4 / Learning | |
| `Api/FotoCozum`, `Api/Materyal`, `Api/KaynaktanCalisma` | Fotoğraftan çözüm, öğrencinin kendi materyali | learning-service + ai-service (görsel D2 yalnız yerel) | A4 | |
| `Api/Performans`, `Api/Yonetim/OgrenciRaporu` | Öğrenci performansı ve raporu | learning-service | Learning | |
| `Api/Mufredat/*` (`tymm-2024.json`, `EtkinlikEslemesi`) | TYMM kazanım ve beceri eşlemesi | curriculum-service içe aktarma paketi | Learning | |
| `Api/Kimlik`, `Api/Yedek`, `Api/Sistem` | Kimlik, yedek, bakım, hata kaydı | Taşınmaz; EduPlatform'da karşılıkları var | — | |

## Frontend (Angular)

| ai_teach | Hedef |
| --- | --- |
| `yonetim/modeller.*`, `llm.servis.ts` | admin-panel → Yapay Zekâ → Sağlayıcılar, Modeller, Kullanım alanları |
| `yonetim/kalite.*`, `olcum.ts` | admin-panel → Yapay Zekâ → Ölçüm |
| `yonetim/sistem.*` (model durumu kısmı) | admin-panel → Yapay Zekâ → Kuyruk ve işler |
| `yonetim/icerik.*`, `paketler.ts`, `paket-inceleme.ts`, `havuz.ts`, `belge-inceleme.ts`, `atolye*.ts` | admin-panel → İçerik Stüdyosu ("Yapay zekâ ile üret" penceresi ve içerik türü editörleri) |
| `yonetim/kazanimlar.ts` | admin-panel → Müfredat |
| `ogrenci/*` | Yeni öğrenme uygulaması (Learning) |
| `ortak/*` (formüllü metin, kavram haritası, rubrik, simülasyon) | Paylaşılan bileşenler; İçerik Stüdyosu önizlemesi ve öğrenme uygulaması |

## Veri

- ai_teach'te üretilmiş ve onaylanmış konu paketleri, sorular ve kartlar content-service'e içe aktarma betiğiyle
  (`tools/ai-teach-import/`) taşınır; kaynak bilgisi "ai_teach içe aktarma" olarak yazılır.
- İstemler ai-service istem defterine bir kez aktarılır (A2); sürüm 1 olarak yayımlanır.
- Etiketli ölçüm setleri (`olcum-setleri/`) ai-service ölçüm setlerine aktarılır.
- Öğrenci verisi (deneme hesapları) taşınmaz.

## Ad sözlüğü (Türkçe → İngilizce)

| ai_teach | EduPlatform |
| --- | --- |
| Sağlayıcı | Provider |
| Görev / görev ataması | Use (kullanım alanı) / route |
| Yerel / Bulut | Local / Cloud (sağlayıcı türü: `SelfHosted`, `Cloud`) |
| İstem | Prompt |
| İstem düzeni | Prompt layout |
| Hakem | Grounding judge |
| Anahtarsız çözüm / Taslak çözücü | Blind solve |
| Ölçüm seti | Evaluation set |
| Kaynak parça | Source chunk |
| Konu paketi | Lesson flow (content type) |
| Durak | Stop |
| İpucu merdiveni | Hint ladder |
| Son test | Mastery check |
| Tekrar takvimi | Review schedule |
| Atölye | Workshop (generated activities) |
| Seslendirme | Text to speech |
| Belge dönüşümü | Document conversion |
