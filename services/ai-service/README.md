# ai-service (Yapay Zekâ)

ADR-005 (`docs/ADR-005-ai-service.md`). Platformdaki bütün model çağrıları bu servisten geçer: kendi GPU sunucumuzdaki
yerel modeller ve bulut API'leri (Claude, OpenAI, Gemini). Başka hiçbir serviste istem metni, sağlayıcı adresi ya da
anahtarı bulunmaz.

## Nasıl kullanılır (başka bir servisten)

1. Servisin `Program.cs` dosyasına `builder.Services.AddAiClient(builder.Configuration, "servis-adi")` ekleyin
   (`shared/EduPlatform.Shared.Ai`). Adres `Services:AiService`, anahtar `INTERNAL_SERVICE_API_KEY`.
2. İşinizi bir **kullanım alanı** olarak kaydedin: `Ai.Infrastructure/Seed/uses.json` dosyasına anahtarını
   (`servis.is-adi`), veri sınıfını (D0 kişisel veri yok, D1 takma adlı, D2 öğrencinin yazdığı metin) ve ilk istemini
   yazın. Kurulum yalnız eksik olanı ekler; panelde değiştirilen hiçbir şeyi ezmez.
3. Çağırın: `await ai.CompleteAsync("servis.is-adi", new AiRequest(degiskenler), ct)`. Yalnız değişkenleri
   gönderirsiniz; modeli, yolu (kendi sunucumuz / bulut / otomatik), bütçeyi ve kaydı ai-service yönetir.
4. Yanıtta güvendiğiniz JSON alanlarını `DeclareContractAsync` ile bildirin; panel bu alanları kaldıramaz.
5. `IAiClient.Enabled` yanlışsa (adres tanımlı değilse) özelliğinizi kapalı gösterin.

Reddedilen istekler `AiClientException.Code` ile gelir: `Ai.BudgetSpent`, `Ai.CloudNotAllowed`, `Ai.NoLocalModel`,
`Ai.NoModel`, `Ai.UseInactive`, `Ai.DataClassMismatch`, `Ai.D3`, `Ai.PromptVariables`, `Ai.OutputContract`.

## Yollar

- `/api/ai/v1/*`: yönetim paneli ("Yapay Zekâ" bölümü). Gateway'den, yalnız `Ai:Enabled` açıksa geçer. Sağlayıcı,
  model, yönlendirme ve kullanım yalnız sistem yöneticisine; istemler editörlere (içerik rolleri) de açıktır.
- `/internal/ai/v1/*`: servisler, `X-Internal-Service-Key` ve `X-Caller-Service` başlıklarıyla. Gateway'den geçmez.

## Yerelde çalıştırma

```
docker compose --env-file .env -f docker-compose.yml -f docker-compose.ai.yml up -d
```

`.env` içinde: `AI_DB_PASSWORD`, `AI_KEY_ENCRYPTION_KEY` (32+ karakter; sağlayıcı anahtarlarını şifreler, değişirse
anahtarlar yeniden girilir), isteğe bağlı `AI_BOOTSTRAP_ANTHROPIC_API_KEY` (ilk açılışta Claude'u kaydeder) ve
`AI_MONTHLY_API_BUDGET` (TL, varsayılan 10000). İçerik servisinin taslak üretmesi için `AI_SERVICE_URL=http://ai-service:8080`.
Yerel port 5015, veritabanı 5441, şema `ai`.

## Testler

`tests/Integration/Ai.IntegrationTests`: yönlendirme ve istem kuralları, adaptörlerin tel biçimi (gerçek sağlayıcı
çağrılmaz), PostgreSQL şeması ve gerçek host. Migration'lar elle yazılır; CI `has-pending-model-changes` ile denetler.

## İşler, tahmin ve doğrulayıcılar (A2)

- **İş:** `ai.SubmitJobAsync(useKey, request, idempotencyKey, ct, priority, correlationId)` hemen döner (202). Bitince
  RabbitMQ'da `AiJobCompletedV1` / `AiJobFailedV1` yayımlanır (yanıt olayda yoktur); sonuç `GetJobAsync(id)` ile okunur.
  Olay dinlemeyen servis `FinishedJobsAsync(after)` ile sorar. Bekleyen kişi için `Live`, toplu iş için `Batch`.
- **Tahmin:** `EstimateAsync` sıradaki iş sayısını, tahmini süreyi ve maliyeti verir (o işin son 50 çağrısından).
- **Doğrulayıcılar:** `BlindSolveAsync` (ikinci model soruları anahtarı görmeden çözer; uyuşmayanları listeler) ve
  `CheckGroundingAsync` (yanıtın cümlelerini kaynaklara göre denetler). İkisi de panelden yönetilen kullanım alanlarıdır
  (`ai.verify.*`); `producedOn` verilirse öbür dünyadaki (yerel ↔ bulut) model yeğlenir.
- **Panel:** bütçe ve sıra ayarları, iş kuyruğu, ölçüm örnekleri ve yayın kapısı (editör, bütün örnekleri geçen taslağı
  yayımlar; yönetici her zaman yayımlar, geri alır, istemi kilitler), kullanım alanını JSON olarak dışa/içe aktarma.

## Arama, belge dönüştürme, seslendirme ve moderasyon (A3)

`IAiTools` (aynı `AddAiClient` kaydıyla gelir): `EmbedAsync`, `SearchAsync`, `IndexDocumentAsync` / `IndexedDocumentsAsync` /
`RemoveDocumentAsync`, `ConvertDocumentAsync`, `SpeakAsync`, `ModerateAsync`. İşçiler GPU sunucusunda çalışır
(`workers/`, `infrastructure/gpu/docker-compose.gpu.yml`); adresleri yalnız ai-service bilir (`Ai:Workers:*`). Adresi
tanımlı olmayan yetenek `Ai.CapabilityOff` (503), GPU sunucusu kapalıysa `Ai.WorkerUnreachable` döner.

- **İndeks:** doğruluk kaynağı sahibi servistir. `IndexedDocumentsAsync` indekste ne olduğunu (belge, sürüm) söyler; sahibi
  kendi yayımlarıyla karşılaştırıp farkı gönderir. İndeks silinirse yeniden kurulur.
- **Moderasyon:** öğrencinin yazdığı metin (D2) yalnız kendi sunucumuzdaki modele gider; model yoksa kelime kuralları
  yanıt verir. Metin saklanmaz. A4'teki yasal paket tamamlanmadan çağrılmaz.
- Kurulum ve WireGuard: `docs/AI_GPU_SERVER_KURULUM.md`.

## Aşamalar

A1: çekirdek, dört sağlayıcı türü, kullanım alanları, sürümlü istemler, kullanım kaydı ve bütçe, panelin ilk sayfaları,
içerik servisinin geçişi. A2: iş kuyruğu ve olaylar, ölçüm setleri ve yayın kapısı, doğrulayıcılar, kota ve ayarlar.
A3: arama ve dönüştürme işçileri, GPU sunucusu ve WireGuard talimatı. A4: sohbet, moderasyon, saklama ve silme.
