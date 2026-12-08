# Hedef kataloğu kaynak hazırlığı

Bu klasördeki Python betikleri resmî kaynakları okuyup gözden geçirilebilir JSON paketlerine çevirir:
- ÖSYM yerleştirme tabloları
- YÖK Atlas
- MEB LGS sayfaları ve PDF'leri

Betiklerin testleri `test_*.py` dosyalarındadır. Kaynak ve çıktı dosyaları `data/target-catalog/` altında durur.

Hedef kataloğu (okullar, programlar, puan modelleri) müfredat servisine aittir (ADR-003 B2). Hazırlanan veri müfredat
servisinin hedef yönetimiyle ya da `content-packs/target-import/v1` paketiyle yüklenir. Koçluk'a doğrudan yazan
Ekim 2026 aktarım betikleri `tools/archive/target-catalog-2026-10/` altında arşivlendi ve çalıştırılmamalıdır.
