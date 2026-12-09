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
Sırasıyla: `InitialAi`, `JobsEvalsSettings`, `PromptVariants`, `Conversations`.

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

## Konuşmalar, saklama ve akış (A4)

`IAiChat` (aynı `AddAiClient` kaydıyla gelir): `StartAsync(useKey, öğrencinin hesap kimliği, kurum kimliği)` bir konuşma
açar; `SayAsync` ya da `SayStreamingAsync` (yanıt yazıldıkça parça parça) iletiyi gönderir. Kullanım alanı D2 olmalıdır
(ilk örnek: `learning.tutor`). Geçmişi ve iletiyi ai-service doldurur (`{history}`, `{message}`); çağıran yalnız kendi
değişkenlerini (konu gibi) ve yalnız kendisinin bildiği kişisel sözcükleri (`maskTerms`: ad, soyad, okul) verir.

- **Nerede çalışır:** öğrencinin metni olduğu gibi yalnız kendi sunucumuzdaki modele gider. Bulut model ancak üç ayar da
  açıksa ve yalnız gizlenmiş metinle kullanılır: kurulum anahtarı `Ai__PersonalDataToCloud` (hukuk paketi tamamlanana
  kadar kapalı; compose dosyalarında yoktur), kurumun ayarı (kurumsuz öğrencide platform ayarı) ve kullanım alanının
  model listesi. Kapalıyken bulut istenirse `Ai.CloudNotAllowed` (403) döner.
- **Moderasyon:** her ileti denetlenir. Kendine zarar, şiddet ve istismar başlıklarında model çağrılmaz; öğrenciye
  panelden yazılan güvenli yanıt verilir (`Blocked = true`), konuşma işaretlenir ve bir uyarı açılır. Uyarı panelde
  görünür ve ayarlardaki adreslere e-postayla bildirilir; e-postada öğrencinin yazdığı yer almaz.
- **Kim ne görür:** yönetici konuşmayı olduğu gibi, editör (içerik rolleri) takma adla ve gizlenmiş metinle görür. Her
  açış erişim kaydına yazılır (kim, ne zaman, hangi konuşma).
- **Saklama:** konuşma son iletiden 90 gün, işaretlenen konuşma 365 gün sonra silinir; kullanım kaydı 2 yıl tutulur.
  Haftada bir "bu hafta silinecekler" özeti uyarı olarak düşer. Erteleme bir haftadır, gerekçe ister ve kayda geçer.
  Silmeyi yalnız yönetici durdurur. Hesap silme zinciri (`Ai` katılımcısı) bu ayarlara bakmadan hemen siler.
- **Ölçüm örneği:** bir öğrenci iletisi "ölçüm örneği olarak sakla" ile kullanım alanının ölçüm setine eklenir; yalnız
  gizlenmiş metin ve gizlenmiş geçmiş yazılır, hesap ve kurum yazılmaz. İnceleme gerektiren ileti örnek yapılamaz.
- **Akış:** `POST /internal/ai/v1/conversations/{id}/messages/stream` ve `/uses/{useKey}/stream` sunucu olayları
  döner: `delta` `{text}` parçaları, sonra `done` (akışsız uçla aynı gövde). İlk parçadan önceki ret olağan hata
  yanıtıdır; sonrasında `error` `{code, detail}` olayı gelir. Yanıt yarıda kesilirse başka modele geçilmez
  (`Ai.StreamBroken`); JSON çıktılı işler parça göndermez, yanıt denetlenip bütün olarak gelir.
- **Kurum ayarı:** yalnız yönetici değiştirir (gerekçeyle). Servisler `GET /internal/ai/v1/institutions/{id}/setting`
  ile okur. Kurum yöneticisinin personel portalında görmesi, öğrenme modülünün portal ekranlarıyla birlikte yapılacak
  (oturum belirtecinde kurum kimliği yok; `GET /api/ai/v1/my-institution` yalnız o bilgi belirteçte varsa yanıt verir).

## Aşamalar

A1: çekirdek, dört sağlayıcı türü, kullanım alanları, sürümlü istemler, kullanım kaydı ve bütçe, panelin ilk sayfaları,
içerik servisinin geçişi. A2: iş kuyruğu ve olaylar, ölçüm setleri ve yayın kapısı, doğrulayıcılar, kota ve ayarlar.
A3: arama ve dönüştürme işçileri, GPU sunucusu ve WireGuard talimatı. A4: sohbet, moderasyon, saklama ve silme.
