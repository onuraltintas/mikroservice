# Programlar v7 — haftada bir gün Kelime Çiftleri

Karar 26.12.2026: 20 programın 6, 13, 18 ve 25. günlerinde ısınma egzersizi Hedef Avı yerine Kelime Çiftleri olur
([tasarım](../../../docs/superpowers/specs/2026-12-26-programlarda-kelime-ciftleri-design.md)).

- 28 günün ısınmaları: 12 göz, 6 Hedef Avı, 6 Schulte, 4 Kelime Çiftleri. Diğer bütün görevler v6 ile aynıdır.
- Toplam değişmez: 20 program, 560 gün, 3570 görev. Program açıklamaları da değişmez.
- **Açık programlar:** bitmiş, başlanmış ve geçmiş günler olduğu gibi kalır. Programında daha önce çalışmış öğrencinin
  bulunduğu gün, o gün henüz başlamamış olsa da korunur. Kalan dört günde yalnız ilk egzersiz değişir;
  o günkü Hedef Avı'nın seviyesi korunur. Beklenmeyen bir ısınma bulunursa hazırlık durur.

## Dosyalar

- `rules.mjs`: `WORD_PAIRS_DAYS`, `revisePattern`, `reviseAssignedSchedule`. Başka dosya kullanmaz; yayın klasörüne düz kopyalanır.
- `generate.mjs`: `programs.json` dosyasını v6'dan üretir.
- `snapshot.sql`, `prepare-release.mjs <snapshot.json> <özel-klasör>`: korumalı uygulama, geri alma ve envanter betikleri.
  Anlık görüntü öğrenci verisi içerir; depoya eklenmez.
- `verify.sql`, `verify-release.mjs <önce.json> <sonra.json>`, `inventory.sql`: yayın sonrası kontroller.
- `rehearse.sh` (`RELEASE_DIR`, `CHECK_DATABASE`) ve `deploy.sh` (`RELEASE_DIR`): v6 ile aynı yöntem.

## Kontroller

```sh
node --test content-packs/programs/v7/pack.test.mjs
node --test content-packs/programs/v7/deploy.test.mjs
PROGRAMS_V7_TEST_DATABASE_URL=postgres://… node --test tests/E2E/program-word-pairs-v7.postgres.test.mjs
```

## Yayın

Ayrı onay ister. Ön koşul: `word-pairs/v1` canlıda ve egzersiz canlıda denenmiş olmalı.

1. Canlıdan yeni anlık görüntü al, `prepare-release.mjs` çalıştır. Görüntü yayın klasörüne de yazılır.
2. `rehearse.sh`: canlının geçici kopyasında uygular, denetler, geri alır ve dosyaların özetini `rehearsed.sha256` olarak yazar.
   Dosyalar sonradan değişirse `deploy.sh` sunucuya dokunmadan durur.
3. `deploy.sh`: yalnız Hızlı Okuma sunucusunu durdurur, yedek alır, uygular, denetler ve yeniden başlatır. Denetim kalırsa kendisi geri alır.
   Bağlantı kopsa da işlem sonuna kadar sürer. Sunucu yeniden açıldıktan sonra sağlık denetimi kalır ve o arada bir öğrenci
   çalışmışsa geri alma reddedilir ve **sunucu durmuş kalır**: `live-rollback.log` dosyasına bak, nedeni bul, sonra
   `docker start` ile aç. Bütün veritabanını yedekten geri yükleme.

`rollback.sql` yalnız yayından sonra yeni öğrenci çalışması yoksa çalışır; varsa hiçbir şeyi değiştirmeden durur. O durumda
v6 düzenine dönüş yeni bir paketle yapılır.
