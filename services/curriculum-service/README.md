# curriculum-service (Müfredat servisi)

Kazanım ağacının tek yazarı: sınavlar, müfredat sürümleri, ders, ünite, konu, resmî program
baskıları, kazanım ve alt kazanım, konu–kazanım bağlantıları, YKS kapsamı. Karar ve geçiş sırası:
[ADR-003](../../docs/ADR-003-curriculum-service.md).

## Durum: F0, adım 1 (iskelet)

- Şema `curriculum`: Koçluk kataloğunun curriculum'a ait alanlarıyla aynı biçim ve **aynı kimlikler**.
  İlk migration Koçluk'un tohumladığı beş sınavı (LGS, TYT, AYT, YDT, TDP) aynı kimliklerle içerir.
- Yeni alan: `outcomes.ParentOutcomeId` (alt kazanım).
- Silme yok: bütün yabancı anahtarlar `Restrict`; yayımlanmış düğüm yalnız pasife alınır.
- `change_sets`: her yayımın sıra numaralı değişiklik paketi (ADR-003, karar 5).
- Uçlar (SystemAdmin): `GET /api/curriculum/v1/exams`, `/lessons?exam=&grade=`,
  `/lessons/{id}/tree`, `/topics/{id}/outcomes`.
- İç uç (paylaşılan servis anahtarı, gateway yönlendirmez):
  `GET /internal/curriculum/v1/change-sets?after={n}&limit={m}`.

Sıradaki adımlar: Koçluk kataloğunun ilk aktarımı (içerik paketi), `CurriculumChangeSetPublishedV1`
olayı ve Koçluk'ta gölge kip tüketicisi, kesme.

## Model dosyaları

`Curriculum.Infrastructure/CurriculumModel.cs`, ilk migration ve model snapshot'ı aynı model
tanımından üretildi. Sonraki değişiklikler normal EF migration'larıyla yapılır.

## Yerelde çalıştırma

```bash
docker compose --env-file .env -f docker-compose.yml -f docker-compose.curriculum.yml up -d
```

Overlay `CURRICULUM_DB_PASSWORD` ve `INTERNAL_SERVICE_API_KEY` ister. Yerel portlar: servis 5013,
veritabanı 5439.
