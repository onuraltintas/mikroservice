# curriculum-import/v1: Koçluk kataloğunun ilk aktarımı (ADR-003, adım 2)

Koçluk veritabanındaki kazanım ağacının curriculum-service'e ait kısmını, **aynı kimliklerle**,
müfredat veritabanına aktarır. Koçluk'a hiçbir şey yazmaz; müfredat veritabanında hiçbir şey silmez.

| Dosya | Ne yapar |
| --- | --- |
| `export.sql` | Koçluk veritabanında, salt okunur ve tek anlık görüntüyle çalışır. Kataloğu tek satırlık JSON olarak yazar. |
| `import.sql` | Müfredat veritabanında, tek işlemde çalışır. JSON'u standart girişten okur, kayıtları ekler ya da farklı olanları günceller, sonunda her satırın birebir aynı olduğunu denetler. |
| `pack.test.mjs` | Paketin yapısını denetler (CI). |

Gerçek PostgreSQL üzerinde prova: `tests/E2E/curriculum-import.postgres.test.mjs`
(`CURRICULUM_IMPORT_TEST_DATABASE_URL` ile). SQL dosyaları elle değil
`tools/curriculum/curriculum_import_gen.py` ile üretilir.

## Aktarılanlar ve aktarılmayanlar

- **Aktarılır:** sınavlar, müfredat sürümleri, ders, ünite, konu, resmî program baskıları ve konuları,
  kazanımlar ve kaynak kimlikleri, konu–kazanım bağlantıları (onay durumu ve inceleyeniyle), YKS kapsamı,
  program–ders bağları.
- **Çalışma verisi de aktarılır** (ADR-003 B1, 07.12.2026: müfredatı anlatan çalışma verisi müfredat servisinindir):
  konu süresi (`EstimatedMinutes`) ve verim ağırlığı (`YieldWeight`), kazanım süre tahminleri ve konu–kazanım süre payları,
  sınav oturumları ve tarihleri. Hedef kataloğu ve puan modelleri ayrı pakettedir: `content-packs/target-import/v1`.
- **Koçluk'ta kalır:** yalnız öğrenci verisi (plan, görev, öğrenci bağlamı, seçilen hedefin kimliği).
- **Sıra:** bu paket ve `target-import/v1`, Koçluk'un B4c ve B4c-2 geçişlerinden **önce** çalışır (o geçişler kaynak
  tabloları `coaching_curriculum_backup` şemasına taşır).

## Sonuç ve hata

- Her tablo için bir satır yazar: `topics: 1701 exported, 1701 inserted, 0 updated, 1701 matching`.
- Bir şey değiştiyse son satır `curriculum-import/v1: N inserted, M updated; change set K` olur ve
  `change_sets` tablosuna `kind = baseline` olan bir paket eklenir.
- Aynı dosyayla ikinci çalıştırma `0 inserted, 0 updated; nothing changed` der ve paket eklemez.
- Bir kayıt çakışırsa (aynı kaynak kimliği başka bir kimlikle) ya da aktarımdan sonra bir satır birebir
  tutmazsa işlem durur ve **hiçbir şey kalmaz**. Hata satırındaki tablo adını ve sayıları bildirin.

## Çalıştırma (sunucu)

Kurallar: kayıt içeriği (ad, metin, kimlik) yazdırılmaz; yalnız sayı ve durum bildirilir. Koçluk
veritabanına yazılmaz. Beklenmeyen bir sonuçta durulur.

1. **Parmak izleri** (`sha256sum`, ilk 12 hane): `export.sql` ve `import.sql` yayın talimatındaki
   değerlerle aynı olmalı.
2. **Dışa aktarım** (Koçluk, salt okunur):
   ```bash
   docker exec -i -e PGOPTIONS='-c default_transaction_read_only=on' postgres \
     sh -c 'psql -X -qAt -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d coaching_db' \
     < content-packs/curriculum-import/v1/export.sql > /root/curriculum-import/curriculum-catalog.json
   ```
   Dosyanın boyutunu, satır sayısını (1 olmalı) ve sha256 değerini bildirin.
3. **Yedek:** müfredat veritabanının tam yedeği (`pg_dump -Fc`), boyutu ve sha256 değeri.
4. **Aktarım** (müfredat veritabanı):
   ```bash
   docker cp content-packs/curriculum-import/v1/import.sql curriculum-db:/tmp/curriculum-import.sql
   docker exec -i curriculum-db sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB" -f /tmp/curriculum-import.sql' \
     < /root/curriculum-import/curriculum-catalog.json
   ```
5. **İkinci çalıştırma:** 4. adımı aynı dosyayla tekrarlayın. Beklenen: her tabloda `0 inserted, 0 updated`
   ve `nothing changed`.
6. **Sayım:** her tablonun `exported` sayısı Koçluk'taki satır sayısıyla aynı olmalı
   (`SELECT count(*) FROM coaching.<tablo>`, salt okunur).

Geri alma gerekmez: aktarım Koçluk'a dokunmaz. Müfredat veritabanını eski haline döndürmek için 3. adımdaki
yedek geri yüklenir (yalnız kullanıcı onayıyla).
