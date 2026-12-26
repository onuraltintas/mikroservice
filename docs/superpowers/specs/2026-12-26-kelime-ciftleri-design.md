# Kelime Çiftleri egzersizi — tasarım

Tarih: 26.12.2026. Ürün: Master Hızlı Okuma. Durum: tasarım sohbette onaylandı (gerçek kelime çiftleri seçildi).

## Amaç

Öğrenci kartlardaki kelime çiftlerine bakar ve iki kelimesi **farklı** olan kartlara dokunur. Çiftlerin çoğu aynıdır;
farklı olanlar neredeyse aynı yazılmış iki gerçek kelimedir (yarın – yarım). Hızlı okurken kelimeyi tahmin etmek yerine
gerçekten görmeyi çalıştırır.

## Hedefler

- Kategori: dikkat ve göz hareketi. Teknik ad `word_pairs`, tür adı `WordPairs`, görünen ad **Kelime Çiftleri**.
- 4 yaş grubu × 5 seviye = 20 egzersiz.
- Yerleşimi, süreyi, doğrulamayı ve puanı sunucu tutar.

## Kapsam dışı

- Günlük programlara ekleme. Egzersiz canlıda denendikten sonra ayrı iştir.
- Uydurma veya hatalı yazılmış kelime (kitpa). Yazım hatası bulma, Hata Analizi'nin işidir.
- Okuma hızını artırdığı iddiası ve okuma hızı ölçümü. Bunu gösteren kaynak bulunmadı.
- Hedef Avı ve Hata Analizi'nin puan kuralları.

## Öğrencinin gördüğü

```
Farklı olan çiftlere dokun     Tur 1/3    Bulunan 2/4    38 sn

┌───────────────┐  ┌───────────────┐
│ kadar   kadar │  │ resim   resmi │ ✓
└───────────────┘  └───────────────┘
```

1. **Hazırlık ekranı:** kural ve biri aynı, biri farklı iki örnek kart.
2. **Tur:** 12 kart, 4'ü farklı. Toplam 3 tur. Telefonda 2, geniş ekranda 4 sütun. Farklı çiftler dağınık yerleşir: hiçbir zaman
   peş peşe gelmez, en çok bir kez alt alta gelir (kullanıcı geri bildirimi, 26.12.2026).
3. **Dokunma:** kart hemen doğru veya yanlış olur; renge ek olarak simge de gösterilir. Kart ikinci kez seçilemez.
   Ekran sunucu yanıtını beklemez.
4. **Tur sonu:** 4 farklı çift bulununca veya "Turu bitir" ile. Farklı çiftler listelenir, ayrılan harfler vurgulanır,
   kaçırılanlar işaretlenir. Süre bu ekranda durur. "Sonraki tur" ile devam edilir.
5. **Bitiş:** üçüncü turun sonunda veya süre dolunca. Sonuç ekranı bulunan, kaçırılan ve yanlış dokunuş sayısını ve
   açılan turlarda kaçırılan çiftleri gösterir.

## Kurallar

- **Puan:** bulunan / 12 × 100 − yanlış × 5; en az 0, ceza sınırı yok. Doğruluk: bulunan / (12 + yanlış).
  Geçme eşiği 70'tir.
- **Her karta dokunmak:** 4 farklı çift bulununca tur bittiği için kalan kartlara dokunulamaz. Bu yüzden sonuç her
  zaman tam 0 olmaz; ortalama 19 yanlışla 5 puan civarında kalır, geçmek için en fazla 6 yanlış gerekir.
- **Süre:** tek toplam süre. Duraklatmada ve tur sonu ekranında durur. Süre dolunca bulunanlar puanlanır.
- **Gecikme payı:** süre dolmadan yapılıp en çok 2 saniye geç ulaşan dokunuş sayılır.
- **Bağlantı hatası:** gönderilemeyen dokunuş kaybolmaz; "Tekrar dene" aynı dokunuşu bir kez saydırır.
- **Bağlantı gecikmesi süreden sayılmaz:** her dokunuş ekrandaki süreyi de taşır; sunucu dokunuş ile ulaşması arasındaki farkı oturum başına en çok 10 dakika düşer. Bağlantı yokken de duraklatılabilir.
- **Yerleşim:** farklı çiftlerin yeri ve iki kelimenin sırası rastgeledir. Aynı kelimeli kartlar, o oyunda farklı çift
  olarak kullanılmayan çiftlerin kelimelerinden yapılır; böylece kelimenin kendisi ipucu vermez. Bir oyunda kelime
  tekrarlanmaz.

## Zorluk

| Seviye | Fark | Örnek |
|---|---|---|
| 1 | İlk harf değişir | kasa – masa |
| 2 | Ortada veya sonda tek harf değişir | yarın – yarım |
| 3 | Tek harf, Türkçe benzeriyle değişir: ı/i, o/ö, u/ü, c/ç, s/ş, g/ğ | acı – açı |
| 4 | Yan yana iki harf yer değiştirir | resim – resmi |
| 5 | En az 7 harfli kelimelerde tek harf farkı veya yer değiştirme | anlatım – anlatıp |

İki kelime havuzu vardır: **Çocuk + Genç** ve **Genç yetişkin + Yetişkin**. İkinci havuzda daha uzun veya daha az sık
kelimeler kullanılır. Süreler (saniye) ürün başlangıç ayarıdır, bilimsel norm değildir:

| Yaş grubu | S1 | S2 | S3 | S4 | S5 |
|---|---|---|---|---|---|
| Çocuk 9–12 | 150 | 140 | 130 | 125 | 120 |
| Genç 13–16 | 125 | 115 | 110 | 105 | 100 |
| Genç yetişkin 17–21 ve Yetişkin 22+ | 110 | 105 | 100 | 95 | 90 |

## İçerik

2 havuz × 5 seviye × 24 çift = 240 çift. Bütün kelimeler anlamlı, güncel Türkçe olmalı; çekimli biçimler (resmi, yarım)
kabul edilir. Argo, kaba ve yaşa uygun olmayan kelime kullanılmaz. Liste, yayından önce **ürün sahibinin onayından geçer**.

## Değerlendirilen yollar

| Yol | Artısı | Eksisi |
|---|---|---|
| **Kısa turlu kart tablosu (seçildi)** | Karşılaştırma ve tarama birlikte çalışır; tur sonunda öğretir | Tur ve süre yönetimi ister |
| Tek büyük tablo | En basiti | Telefonda uzun kaydırma; geri bildirim en sona kalır |
| Tek kart, "Aynı / Farklı" düğmeleri | Çok sade | Tarama çalışmaz; rastgele basan yarısını bilir |

Kelime kaynağı için **gerçek kelimeler** seçildi: çocuğa yanlış yazım göstermez ve öğrenciyi iki kelimeyi karşılaştırmaya
zorlar. Yazım hatasında bozuk kelime tek başına fark edilebilir.

## Kısıtlar

- Arayüz metinleri Türkçe, kod yorumları kısa ve İngilizce.
- Dokunma alanı en az 44 px; kartlar klavyeyle seçilebilir; durum yalnız renkle anlatılmaz.
- Kelimeler olduğu gibi küçük harfle gösterilir; büyük harfe çevirme (`text-transform`) kullanılmaz (ı/i ayrımı).
- `content-packs/` altında yalnız yeni `word-pairs/` klasörü açılır.
- Canlıya alma, ayrıca onay gerektirir.
