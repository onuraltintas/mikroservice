# Arşiv: Koçluk hedef kataloğu canlı aktarımları (Ekim 2026)

**Çalıştırmayın.** Bu betikler 19–20 Ekim 2026'da yapılan tek seferlik LGS ve YKS hedef kataloğu aktarımlarına,
yayınlara ve düzeltmelere aittir. Koçluk'un `coaching.target_catalog` tablosuna ve Koçluk sürüm paketlerine yazarlar.

ADR-003 sonrası durum:
- Hedef ve yerleştirme modülü B2'den beri müfredat servisindedir: LGS okulları, üniversite programları ve puan modelleri.
- Koçluk bu verileri B3'ten beri ortak istemciyle okur.
- B4c-2 (`20261209100000_TargetCatalogToBackupSchema`) Koçluk'un tablolarını `coaching_curriculum_backup` şemasına taşıdı.
  Bu betikler artık ya hata verir ya da yedeği değiştirir.

Bugünkü yol:
- Hedef verisinin ilk aktarımı: `content-packs/target-import/v1`.
- Yıllık güncellemeler: müfredat servisinin hedef yönetimi (panelde "Müfredat" bölümü).

Kaynak dosyaları ayrıştıran Python betikleri (ÖSYM, YÖK Atlas, MEB) yerinde, `tools/target-catalog/` altında kaldı.
Yalnız `prepare_mebi_lgs_replacement.py` arşivde, çünkü `replace-mebi-lgs.sql` için SQL üretir.
