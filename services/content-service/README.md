# content-service (İçerik servisi)

Bütün öğrenme içeriğinin yazıldığı, incelendiği, sürümlendiği ve yayımlandığı servis. Karar ve
aşamalar: [ADR-002](../../docs/ADR-002-content-service.md). Kazanım ağacı ayrı servistedir:
[ADR-003](../../docs/ADR-003-curriculum-service.md).

## Durum: F0 (iskelet)

- Kütüphaneler: `GET/POST /api/content/v1/libraries`, `GET /api/content/v1/libraries/{id}`.
  İlk migration `eduivme` platform kütüphanesini oluşturur.
- Yetenekler: `GET /api/content/v1/capabilities` (içerik türleri ve durumları, Türkçe adlarıyla).
- Domain kuralları: kütüphane kodu ve sahipliği, içerik yaşam döngüsü
  (Taslak → İncelemede → Onaylandı → Yayımlandı → Emekli).
- Yetki: `SystemAdmin`. Yazar ve inceleyici izinleri F1'de.
- Sağlık: `/health/live`, `/health/ready` (veritabanı).

## Müfredat

Müfredat yalnız müfredat servisindedir; içerik servisi soru ve içeriklerin yerini kimlikle saklar. Ad, yol ve yer denetimini
ortak istemciden (`shared/EduPlatform.Shared.Curriculum`) ister. İstemci zaman aşımını, kısa yeniden denemeyi, devre kesiciyi
ve bellek önbelleğini üstlenir. Müfredat servisine kısa süre ulaşılamazsa son bilinen adlar gösterilir; yer denetimi o sırada
yapılamaz ve "biraz sonra yeniden deneyin" cevabı döner. Ayar: `Services:CurriculumService` ve `INTERNAL_SERVICE_API_KEY`.

## Yerelde çalıştırma

Servis bütün aşamalar bitene kadar üretimde çalışmaz; yalnız geliştirme overlay'iyle açılır:

```bash
docker compose --env-file .env -f docker-compose.yml -f docker-compose.content.yml up -d
```

Overlay `CONTENT_DB_PASSWORD` ister; gateway'de `Content__Enabled=true` olur ve `/api/content/**`
yönlendirilir. Yerel portlar: servis 5012, veritabanı 5438.

## Testler

```bash
dotnet test tests/Integration/Content.IntegrationTests/Content.IntegrationTests.csproj
```

Domain kuralları, gerçek host ve PostgreSQL (Testcontainers) birlikte test edilir.
