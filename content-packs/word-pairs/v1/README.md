# Kelime Çiftleri — v1

Karar 26.12.2026: yeni `WordPairs` egzersiz türü (motor `word_pairs`, kategori `attention-and-eye-movement`) ve dört yaş grubunda beşer, toplam 20 normal eğitim egzersizi. Mevcut hiçbir kayıt değişmez veya silinmez.

## Egzersiz

Her kartta iki kelime görünür. Çoğu kartta kelimeler aynıdır; bazılarında neredeyse aynı yazılan iki gerçek kelime vardır (yarın – yarım). Öğrenci yalnızca farklı olan kartlara dokunur.

- 3 tur, turda 12 kart, 4'ü farklı. Tur sonunda farklı çiftler harfleri vurgulanarak gösterilir; bu sırada süre durur.
- Yerleşimi, süreyi, doğrulamayı ve puanı sunucu tutar.
- Puan: bulunan çift yüzdesi − yanlış dokunuş başına 5 puan; ceza sınırı yoktur, puan 0'ın altına inmez.
- Okuma hızı ve anlama ölçmez, okuma hızını artırdığı iddia edilmez. Seviye tespitinde kullanılmaz.

## Ayarlar

Kelimeler `pairs.json` içindedir: iki havuz × 5 seviye × 24 çift. Liste 26.12.2026'da ürün sahibi tarafından onaylandı; bir çift değişecekse yeniden onay gerekir. Süreler (saniye) ürün başlangıç ayarıdır, doğrulanmış yaş normu değildir.

| Yaş grubu | Havuz | S1 | S2 | S3 | S4 | S5 |
|---|---|---|---|---|---|---|
| Çocuk 9–12 | `young` | 150 | 140 | 130 | 125 | 120 |
| Genç 13–16 | `young` | 125 | 115 | 110 | 105 | 100 |
| Genç yetişkin 17–21 | `adult` | 110 | 105 | 100 | 95 | 90 |
| Yetişkin 22+ | `adult` | 110 | 105 | 100 | 95 | 90 |

## Üretme ve doğrulama

Depo kökünden:

```sh
node content-packs/word-pairs/v1/generate.mjs
node --test content-packs/word-pairs/v1/pairs.test.mjs content-packs/word-pairs/v1/pack.test.mjs
WORD_PAIRS_TEST_DATABASE_URL=postgres://… node --test tests/E2E/word-pairs-catalog.postgres.test.mjs
```

PostgreSQL testi verilen sunucuda geçici bir veritabanı açıp siler.

## Yayın sırası

Canlıya uygulanmadı; ayrı yayın onayı gerekir.

1. `word_pairs` motorunu içeren API ve öğrenci uygulaması yayımlanır.
2. Hızlı Okuma veritabanı yedeği alınır; `psql -v ON_ERROR_STOP=1 -f apply.sql` çalıştırılır. Tek transaction'dır ve tekrar çalıştırılabilir. Kategori eksikse, aynı adla başka motorlu bir tür varsa veya kayıtlar paketten farklılaşmışsa hiçbir şey değiştirmeden durur.

Bu paket programları değiştirmez. Programlar kullanmadığı sürece egzersiz öğrencinin günlük çalışmasında görünmez; programlara ekleme ayrı bir iştir.
