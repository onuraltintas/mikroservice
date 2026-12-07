# Hızlı Okuma kelime aralığı v1 (07.12.2026)

**Karar (kullanıcı, 07.12.2026):** Hızlı Okuma (`SpeedReading`, tek kelime vurgulamalı tempolu okuma) egzersizlerinin kelime
aralığının **alt sınırı**, aynı yaş ve seviyedeki Kelime Gruplama egzersizinin alt sınırına iner. Üst sınır değişmez.
Ayrıntı: proje notları `analiz-ayni-metinler-2026-12-07.md` ve `ops-ayni-metin-dogrulama-2026-12-07.md`.

## Neden
Canlıda (07.12.2026) 20 yaş/seviyenin 12'sinde 5'ten az, 9'unda yalnız 2 uygun metin vardı. Program 4 haftada 22–28 Hızlı
Okuma oturumu koyduğu için öğrenci aynı iki metni 11–14 kez okuyacaktı. Seçim kuralı doğru çalışıyor (en az açılan metin);
sorun havuzun küçüklüğü.

## Ne yapar
20 egzersizde yalnız `engineConfig.content.minWordCount` değişir (`bands.json`). Değerler `generate.mjs` ile canlı anlık
görüntüden (`live-snapshot/20261126`) ve `shared-pool/v1/bands.json`'dan üretilir.

| Yaş | Seviye | Eski aralık | Yeni aralık | Uygun metin (önce → sonra) | Tempo (k/dk) | En kısa metnin süresi (önce → sonra) |
|---|---|---|---|---|---|---|
| Çocuk | 1 | 200–300 | 100–300 | 2 → 27 | 100 | 2:00 → 1:00 |
| Çocuk | 2 | 260–390 | 130–390 | 5 → 29 | 130 | 2:00 → 1:00 |
| Çocuk | 3 | 320–480 | 250–480 | 15 → 31 | 160 | 2:00 → 1:34 |
| Çocuk | 4 | 400–600 | 150–600 | 2 → 49 | 200 | 2:00 → 0:45 |
| Çocuk | 5 | 460–690 | 210–690 | 7 → 56 | 230 | 2:00 → 0:55 |
| Genç | 1 | 375–525 | 160–525 | 7 → 34 | 150 | 2:30 → 1:04 |
| Genç | 2 | 450–630 | 210–630 | 2 → 42 | 180 | 2:30 → 1:10 |
| Genç | 3 | 525–735 | 300–735 | 2 → 42 | 210 | 2:30 → 1:26 |
| Genç | 4 | 600–840 | 410–840 | 3 → 42 | 240 | 2:30 → 1:42 |
| Genç | 5 | 675–945 | 510–945 | 6 → 42 | 270 | 2:30 → 1:53 |
| Genç yetişkin | 1 | 540–720 | 160–720 | 8 → 33 | 180 | 3:00 → 0:53 |
| Genç yetişkin | 2 | 630–840 | 240–840 | 13 → 43 | 210 | 3:00 → 1:09 |
| Genç yetişkin | 3 | 720–960 | 330–960 | 2 → 45 | 240 | 3:00 → 1:22 |
| Genç yetişkin | 4 | 810–1080 | 420–1080 | 2 → 42 | 270 | 3:00 → 1:33 |
| Genç yetişkin | 5 | 900–1200 | 430–1200 | 4 → 44 | 300 | 3:00 → 1:26 |
| Yetişkin | 1 | 600–800 | 150–800 | 2 → 42 | 200 | 3:00 → 0:45 |
| Yetişkin | 2 | 690–920 | 250–920 | 2 → 43 | 230 | 3:00 → 1:05 |
| Yetişkin | 3 | 780–1040 | 340–1040 | 2 → 40 | 260 | 3:00 → 1:18 |
| Yetişkin | 4 | 870–1160 | 540–1160 | 8 → 39 | 290 | 3:00 → 1:52 |
| Yetişkin | 5 | 960–1280 | 470–1280 | 13 → 40 | 320 | 3:00 → 1:28 |

- "Uygun metin": anlık görüntü + 27.11 havuz paketleri (shared-pool/v1, pool-questions v1–v2, pool-texts/v1) ile hesaplandı;
  "önce" sütunu 07.12 canlı sayımıyla birebir aynı.
- **Bedel:** aralığın alt ucundaki metinler 2–4 dakikalık hedef sürenin altında kalır (son sütun; öğrencinin ölçülmüş hızı
  tempoyu yükseltirse daha da kısa). Seçim "en az açılan" olduğu için kısa ve uzun metinler karışık gelir.
- Hızlı Okuma soru sormaz; metinlerin soru sayısı önemsizdir. Metinlerin kendisi değişmez.

## Uygulama (yalnız Hızlı Okuma veritabanı)
```sh
docker exec -i postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d speedreading_owned_db' < content-packs/speed-reading-bands/v1/apply.sql
```
- Tek işlem. 20 egzersizin hepsi beklenen eski ya da yeni aralıkta değilse hiçbir şey değiştirmeden durur
  (`… N of 20 Hızlı Okuma exercises hold the expected word range; nothing changed`).
- Beklenen çıktı: `speed-reading-bands/v1: 20 Hızlı Okuma range(s) lowered`. İkinci çalıştırma `0`.
- Kod değişikliği ya da servis yeniden başlatma gerekmez; yeni oturumlar hemen geniş havuzdan seçer.

## Geri alma
`rollback.sql`: yalnız bu paketin değiştirdiği (`updated_by = 'speed-reading-bands-v1'`) ve hâlâ yeni aralıkta duran
egzersizlerin alt sınırını eski değerine döndürür. Beklenen: `… rollback: 20 Hızlı Okuma range(s) restored`.

## Yerel deneme (07.12.2026, PostgreSQL 16, anlık görüntünün 427 egzersizi)
Uygula 20; tekrar 0; başka türden egzersiz değişmedi (0). Geri al 20 ve bütün ayarlar ilk hâliyle birebir aynı (md5). Yeniden
uygula 20. Bir egzersizin alt sınırı elle değiştirilince "19 of 20" diyerek hiçbir şey değiştirmeden durdu.
