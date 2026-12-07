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

## Adım 2: ilk aktarım

[`content-packs/curriculum-import/v1`](../../content-packs/curriculum-import/v1/README.md): Koçluk
kataloğunu aynı kimliklerle aktarır, ikinci çalıştırmada 0 değişiklik verir, `kind = baseline` olan bir
değişiklik paketi kaydeder.

Sıradaki adımlar: `CurriculumChangeSetPublishedV1` olayı ve Koçluk'ta gölge kip tüketicisi, kesme.

## Model dosyaları

`Curriculum.Infrastructure/CurriculumModel.cs`, ilk migration ve model snapshot'ı
`tools/curriculum/curriculum_model_gen.py` içindeki model tanımından bir kez üretildi. Sonraki
değişiklikler normal EF migration'larıyla yapılır; aktarım provasının SQL şeması aynı betiğin
`--ddl-only` kipiyle yenilenir.

## Yerelde çalıştırma

```bash
docker compose --env-file .env -f docker-compose.yml -f docker-compose.curriculum.yml up -d
```

Overlay `CURRICULUM_DB_PASSWORD` ve `INTERNAL_SERVICE_API_KEY` ister. Yerel portlar: servis 5013,
veritabanı 5439.
