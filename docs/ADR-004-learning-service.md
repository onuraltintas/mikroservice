# ADR-004: maxöğren ve learning-service

**Durum:** Kabul edildi, 9 Aralık 2026 (kullanıcı kararları, aynı gün).
Plan: https://claude.ai/artifact/L1AwoN6u9bgxEjyLCKHJX4 · Yasal taslaklar: https://claude.ai/artifact/BFjBUiYFu2jVJ5GP9TBKdQ

## Bağlam

İçerik servisi (ADR-002) içeriği yazar, inceler, sürümler ve yayımlar; müfredat servisi (ADR-003) sınav → ders → ünite →
konu → kazanım ağacını tutar. Öğrencinin bu içerikle karşılaşması (çalışma, test çözme, puanlama, ilerleme, ödev) ADR-002'nin
1. kararıyla ayrı bir servise bırakılmıştı. MEBİ ve Doping Hafıza incelemesi (proje belgeleri `mebi-v2-inceleme-2026-12-09`,
`learning-service-oneri-2026-12-09`) aynı omurgayı gösterdi: konu sayfası → anlatım içerikleri → konu testi → ilerleme →
eksiğe yönlendirme; ödev, plan ve rapor bunun üstünde katmanlardır.

## Kararlar

1. **Ayrı ürün: maxöğren.** maxkoç ve Master Hızlı Okuma gibi ayrı bir üründür. Identity'de `PlatformProduct.Learning`;
   faturalamada kendi ürünü, hakları ve paketleri. Ekranlarda adı "maxöğren", kodda `Learning` / `learning`.
2. **Ayrı öğrenci uygulaması** (`clients/learning`, Angular). Öğretmen, kurs ve kurum ortak personel portalında; editör
   ve admin yönetim panelinde çalışır. Ayrı editör paneli yoktur; Editör rolüne içerik izinleri varsayılan verilir.
3. **learning-service** (.NET 10, kendi PostgreSQL veritabanı ve şeması `learning`) şunların sahibidir: konu paketi,
   erişim kaydı, çalışma kayıtları, test oturumları ve cevaplar, konu durumu, ödev ve teslim, not, favori, içerik puanı.
   İçeriği ve müfredatı kopyalamaz; içerik servisinin iç uçlarından (cevapsız sürüm, sunucuda puanlama) ve müfredatın ortak
   istemcisinden okur.
4. **Erişim tek kurala bağlıdır:** öğrencinin bir sınav ya da sınıf düzeyini kapsayan en az bir erişim hakkı olmalı. Hak
   dört yoldan gelir, öğrenci birleşimini görür: bireysel paket; bağımsız öğretmen, kurs (maxkampüs) ya da kurum (maxkoç,
   Hızlı Okuma) paketinden açılan koltuk. Haklar: `learning.okul-5` … `learning.okul-12`, `learning.lgs`, `learning.yks-tyt`,
   `learning.yks-ayt`, `learning.ydt`, `learning.kurum-icerigi`.
5. **Konu paketi** içeriğin konudaki rolünü taşır (anlatım, özet, sesli özet, etkinlik, oyun, alıştırma, konu testi, çıkmış
   sorular). İçerik servisi yalnız içerik türünü bilir; paketi editör (ileride kurum ve öğretmen) düzenler. İçeriği olmayan
   konu öğrenciye gösterilmez.
6. **Konu tamamlama:** konu testi (ya da etkileşimli değerlendirme) bitince konu tamamlanır; test yoksa "tamamlama için
   gerekli" işaretli içeriklerin hepsi bitince. Kazanım ustalığı (L5) bunun üstüne gelir.
7. **Ödev:** içerik ve test ödevi learning-service'tedir; maxkoç ve maxkampüs'teki kitap/dosya ödevleri yerinde kalır,
   öğrencinin "Ödevlerim" listesinde birlikte görünür. Ödev başladıktan sonra değişmez; cevap anahtarı sonuçta gösterilir.
   maxkampüs öğretmeni de ödev verir.
8. **Öğretmen, kurs ve kurum içeriği** incelemesiz yayımlanır ve yalnız kendi öğrencilerine görünür; platforma çıkması için
   editör incelemesi gerekir. Paket bitince 90 gün saklanır. "Bildir" düğmesi ve editör kuyruğu vardır.
9. **Satış:** fiyatlar piyasanın (Raunt, Vitamin, 2026) en az %25 altında, 1 yıllık, KDV dahil, denemesiz, otomatik
   yenilemesiz. Koltuk başına ayda bir aktarma. 13 yaş altı öğrenci de satın alabilir (ödeme veli kartıyla); hukukçu
   gerekirse değiştirir. Cayma: bugünkü 14 gün koşulsuz iade.
10. **Veli** mevcut veli bağlantısıyla (Identity, ürün bazında görünürlük) ve mevcut veli paneliyle izler.
11. **Renk ve marka:** çivit `#3F3AA8` (koyu `#A9A4FF`) ana renk, mercan `#F2665A` (koyu `#FF8A7A`) yalnız işaret ve grafik.
    Ayrıntı `.claude/skills/eduivme-design/SKILL.md` "maxöğren" bölümünde.
12. **Yayın:** geliştirme overlay'i ile başlar; içerik ve müfredat servisleri gibi tek yayın PR'ı ile üretime alınır.
    Çalışma planı, yapay zekâ önerileri, basılı ödev/QR, çevrimdışı, mobil uygulama ve LTI 1.3 sonraki aşamadır.

## Aşamalar

L0 hazırlık · L1 çalışma çekirdeği · L2 ödev · L3 satış ve erişim (ilk yayın) · L4 öğretmen ve kurum içeriği · L5 eksik
kazanım. Adım adım liste plan belgesindedir.

## Sonuçlar

- Öğrenciye dönük her yeni özellik learning-service'te açılır; içerik ve müfredat servislerine yalnız iç uç eklenir.
- Ürünler arası ödev birleşmesi şimdilik listede yapılır; tek ödev modeline geçiş ayrı karardır.
- Videolar medya diskinden gateway üzerinden verilir; öğrenci sayısı büyüyünce CDN gerekebilir (ADR-002'de de sonraya
  bırakılmış).
