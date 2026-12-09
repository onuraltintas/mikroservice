# Hızlı Okuma metinlerinin içerik servisine taşınması (ADR-002 F5)

Okuma metinleri ve anlama soruları içerik servisinde **hizli-okuma** kütüphanesine yayımlanmış olarak girer:
metin → ortak metin (Stimulus, `speedReading` alanında kategori, seviye, kelime sayısı, yaş grubu), soru → tek seçimli soru
(metne bağlı, çözümü açıklama). Hızlı Okuma kimlikleri köken kimliği (`OriginContentId`) olarak saklanır; aynı dosya ikinci kez
gönderilirse yalnız yeniler eklenir. Ürün kuralları (yaş grubu, seviye, hız, kelime aralığı) speed-reading'de kalır.

1. Yük dosyasını hazırla (paket klasörleri ya da speed-reading'in dışa aktardığı aynı biçimde `texts.json` + `questions.json`):

   ```bash
   node content-packs/content-transfer/reading-texts/build.mjs content-packs/pool-texts/v1 > /tmp/reading-texts.json
   ```

2. İçerik yöneticisi (SystemAdmin) oturumuyla gönder (2.000 metne kadar tek seferde; daha büyük dışa aktarmaları bölün):

   ```bash
   curl -sS -X POST "$API/api/content/v1/imports/reading-texts" -H "Authorization: Bearer $TOKEN" \
     -H "Content-Type: application/json" --data-binary @/tmp/reading-texts.json
   ```

   Yanıt: oluşturulan metin ve soru sayıları, zaten var olanlar ve sorunlu satırlar.

3. Sonraki adım (speed-reading tarafı): okuma ekranları metni içerik servisinin iç ucundan (`/internal/content/v1/items/{id}/versions/{n}`)
   okuyacak biçimde değiştirilir; o zamana kadar speed-reading kendi kopyasını kullanmaya devam eder.
