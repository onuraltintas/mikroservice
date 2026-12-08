# Müfredat kesme talimatı (ADR-003, adım 4d)

> **ADR-003 B4a (8 Aralık 2026) sonrası güncelleme.** Koçluk artık müfredatın kopyasını okumuyor (B3) ve Koçluk'taki
> gölge karşılaştırma, değişiklik akışı ve müfredat yönetim uçları kaldırıldı (B4a). Aşağıdaki 2–4. bölümler
> (gölge kip, akışın başlatılması, geri dönüş) yalnız B4a'dan **önceki** sürümlerde uygulanabilir; sıralama şöyledir:
>
> 1. İlk aktarım (bölüm 1) ve müfredat servisinin üretimde çalışması.
> 2. B4a'dan önceki sürümde gölge karşılaştırması `Match` (bölüm 2), sonra B3'ün (Koçluk okumaları müfredat servisinden)
>    ve panelin (A4b) yayına alınması.
> 3. B3 canlıda sorunsuz çalıştıktan sonra B4a yayına alınır. Bundan sonra müfredat yalnız müfredat servisinde değişir;
>    içerik paketleri yalnız müfredat veritabanına uygulanır (bölüm 5, Koçluk parçası yoktur) ve Koçluk'ta karşılaştırma
>    ya da akış ayarı (`CURRICULUM_SHADOW_ENABLED`, `CURRICULUM_SYNC_ENABLED`) yoktur.
> 4. B4c: Koçluk'un geçişi eski katalog tablolarını `coaching_curriculum_backup` şemasına taşır (silmez). Şemanın silinmesi
>    bölüm 7'deki elle yapılan adımdır.

Kazanım ağacının yönetimi Koçluk'tan müfredat servisine (curriculum-service) geçer. Koçluk'taki katalog tabloları
yerinde kalır ve bundan sonra müfredat servisinin değişiklik paketleriyle güncellenen salt okunur bir kopya olur.
Konu süresi, verim ağırlığı, sınav oturumları, süre tahminleri ve hedef okullar Koçluk'ta düzenlenmeye devam eder.

Bu talimat her adımda **ayrı onayla** uygulanır. Kayıt içerikleri (ad, metin, kimlik) yazdırılmaz; yalnız sayı ve durum
bildirilir. Beklenmeyen bir sonuçta durulur ve geri dönüş adımı uygulanır.

## Parçalar

| Parça | Nerede | Ne yapar |
| --- | --- | --- |
| İlk aktarım | `content-packs/curriculum-import/v1` | Koçluk kataloğunu aynı kimliklerle müfredat veritabanına yazar (README'deki adımlar). |
| Gölge kip | Koçluk, `Curriculum:Shadow:Enabled` | Koçluk kopyasını müfredat servisinin anlık görüntüsüyle satır satır karşılaştırır; hiçbir şey yazmaz. Sonuçlar `coaching.curriculum_shadow_runs`. |
| Değişiklik akışı | Koçluk, `Curriculum:Sync:Enabled` | Müfredat servisinin paketlerini 30 saniyede bir çekip kopyaya uygular. Konum `coaching.curriculum_sync_log`. |
| Sahiplik | Koçluk | Akış açık ve başlatılmışken Koçluk'un müfredat yazan uçları 409 döner; panel müfredat servisine yazar. |
| Paket kaydedici | Müfredat DB, `curriculum.record_change_set(...)` | SQL ile müfredat veritabanını değiştiren içerik paketleri değişikliklerini bununla paket olarak kaydeder. |

## 0. Ön koşullar

- [ ] #277, #278, #279, #280, #282 ve kesme PR'ı (iskeletler, ilk aktarım, gölge kip, değişiklik akışı, yönetim uçları, 409 ve panel) birleşti ve yayında.
- [ ] Müfredat servisi üretimde çalışıyor. **Bugün yalnız geliştirme overlay'inde (`docker-compose.curriculum.yml`)
      var**; üretim compose dosyasına, imaj iş akışına ve sunucu ortam değişkenlerine eklenmesi ayrı bir PR'dır ve
      sunucu bilgileriyle (veritabanı parolası, yedek, alan adı) birlikte onaylanır.
- [ ] Gateway'de `Curriculum__Enabled=true` (panel `/api/curriculum/**` adresine ulaşır).
- [ ] Koçluk ve müfredat servisinde aynı `INTERNAL_SERVICE_API_KEY`; Koçluk'ta `Services__CurriculumService` müfredat
      servisinin iç adresi.
- [ ] Her iki veritabanının yedeği alındı ve geri yükleme denendi (`docs/DB_BACKUP_RUNBOOK.md`).

## 1. İlk aktarım

`content-packs/curriculum-import/v1/README.md` adımları. Beklenen: her tablo için `N exported, N matching`; ikinci
çalıştırma `0 inserted, 0 updated; nothing changed`.

## 2. Gölge kip (en az birkaç gün)

1. Koçluk'ta `CURRICULUM_SHADOW_ENABLED=true`, yeniden başlatma. Saatte bir karşılaştırma yapılır.
2. Hemen bir karşılaştırma: `POST /api/coaching-admin/curriculum-shadow/runs`. Beklenen `outcome: "Match"`,
   `differenceCount: 0`, `curriculumSequence` = aktarımın paket numarası.
3. Gölge kip süresince yönetim Koçluk'ta devam eder; Koçluk'ta yapılan her düzenleme fark olarak görünür. Kesmeden
   önce ilk aktarım **yeniden çalıştırılır** (yalnız değişenleri yazar) ve karşılaştırma yeniden `Match` olmalıdır.
4. `Differences` görülürse: özetteki liste adı ve sayılar bildirilir; aktarım yeniden çalıştırılır. Sürekli fark
   varsa durulur.

## 3. Kesme

1. Yöneticilere duyuru: kesme süresince Müfredat Yönetimi'nde değişiklik yapılmaz.
2. İlk aktarım yeniden çalıştırılır (`... nothing changed` ya da yalnız son değişiklikler) ve hemen bir gölge
   karşılaştırması alınır: `Match`, paket numarası **N**.
3. Koçluk'ta `CURRICULUM_SYNC_ENABLED=true`, yeniden başlatma.
4. Başlatma: `POST /api/coaching-admin/curriculum-sync/start` `{ "sequence": N }`. Koşul: son bir saat içindeki en
   son gölge çalıştırması N'de farksız. Yanıtta `appliedSequence: N`.
5. Doğrulama:
   - Panelde Müfredat Yönetimi'nde bir test kaydının adı değiştirilir (gerekçeyle) ve geri alınır. Yanıt hızlı
     gelir; ekran güncel adı gösterir.
   - `GET /api/coaching-admin/curriculum-sync`: iki yeni `Applied` kaydı, `upserted: 1`.
   - Koçluk'un eski müfredat yazma ucu (örneğin `PUT /api/coaching-admin/curriculum-management/topics/{id}`) 409
     `Curriculum.MovedToCurriculumService` döner.
   - Konu süresi ve verim ağırlığı panelden düzenlenebilir (Koçluk'a yazılır).
   - `POST /api/coaching-admin/curriculum-shadow/runs`: `Match`.
6. Duyuru: Müfredat Yönetimi açıldı.

## 4. Geri dönüş

1. Koçluk'ta `CURRICULUM_SYNC_ENABLED=false`, yeniden başlatma. Koçluk'un müfredat uçları hemen yeniden açılır,
   panel Koçluk'a yazar.
2. Kesmeden sonra müfredat servisinde yapılan ve Koçluk'a uygulanmış değişiklikler Koçluk'ta kalır; geri alınmaz.
3. Yeniden kesmeden önce adım 1–3 baştan uygulanır: ilk aktarım Koçluk'taki son durumu müfredat servisine yazar
   (hiçbir şey silmez), gölge karşılaştırması `Match` olmalıdır. `curriculum_sync_log` yeni bir başlangıç için
   temizlenmez; başlangıç kaydı varken `start` ucu `Curriculum.SyncStarted` döner. Yeniden başlatma gerekirse
   bu kayıtlar sunucu ekibiyle birlikte, yedekten sonra silinir.
4. Koçluk veritabanının geri yüklenmesi yalnız veri bozulmasında ve ayrı onayla yapılır.

## 5. İçerik paketleri (kesmeden sonra)

Kazanım, konu ya da YKS kapsamı ekleyen yeni paketler (KM serisi) artık **müfredat veritabanına** uygulanır; Koçluk'a
yazılmaz. Paket, kendi işleminde satırlarını yazdıktan sonra dokunduğu anahtarları kaydeder:

```sql
BEGIN;
-- ... paketin INSERT / UPDATE komutları ...
SELECT curriculum.record_change_set(
  'KM4: TYT Matematik kazanımları',            -- özet (1–500 karakter; paket adı ve kısa gerekçe)
  NULL,                                        -- yayımlayan yönetici kimliği (yoksa NULL)
  '{"outcomes":[{"Id":"…"}],"topicOutcomes":[{"TopicId":"…","OutcomeId":"…"}]}'::jsonb,
  '{"yksScopes":[{"TopicId":"…","ScoreType":"TYT","TestCode":"TYT.MAT"}]}'::jsonb   -- silinen bağlantı satırları
);
COMMIT;
```

- Kurallar: düğümler silinmez (pasife alınır ya da arşivlenir); konu–kazanım bağlantısı silinmez, reddedilir.
  Silinebilenler yalnız kaynak kimliği, YKS kapsamı ve baskı–ders bağlantısıdır.
- Kayıtlı olmayan bir anahtar, var olan bir satırın silindi olarak bildirilmesi ya da bilinmeyen liste işlemi
  durdurur; `COMMIT` öncesi hata hiçbir şey bırakmaz.
- Konu süresi, verim ağırlığı ve süre tahminleri içeren paketler (ör. KM3 dakikaları) iki parçadır: müfredat
  parçası müfredat veritabanına, Koçluk parçası Koçluk veritabanına; Koçluk parçası, müfredat parçasının paketi
  Koçluk'a uygulandıktan sonra çalıştırılır (`curriculum-sync` durumunda `appliedSequence` ≥ paket numarası).

## 6. Sonra (ADR-003, adım 5)

Koçluk'un eski müfredat yazma kodu (yönetim servisleri, içe aktarıcılar) bir sürüm boyunca kapalı tutulur, sonra
kaldırılır. Koçluk'taki kopyanın tamamen kaldırılması ayrı ve isteğe bağlı bir karardır (karar kaydı, 07.12.2026).

## 7. B4c sonrası: yedek şemanın kaldırılması (elle, ayrı onayla)

Koçluk'un `20261209090000_CurriculumCopyToBackupSchema` geçişi 17 eski katalog tablosunu, `20261209100000_TargetCatalogToBackupSchema`
geçişi (B4c-2) de eski hedef kataloğunu ve puan modellerini (`target_catalog`, `score_models`, `score_model_versions`)
`coaching_curriculum_backup` şemasına taşır. Hedef aktarımı (`content-packs/target-import/v1`) ve müfredat aktarımı Koçluk'un
`coaching` şemasından okur; ikisi de bu sürümden **önce** çalıştırılmış olmalıdır. Şema şu koşullar sağlanmadan silinmez:

1. B4c sürümü en az bir tam hafta üretimde sorunsuz çalıştı (öğrenci planları, kazanım listesi, deneme sonuçları, hedef seçimi ve puan tahmini).
2. Müfredat servisinin üretim yedeği alındı ve geri yüklemesi denendi.
3. Koçluk veritabanının yedeği alındı.

Sayım (yalnız sayı yazdırılır):

```sql
SELECT table_name FROM information_schema.tables WHERE table_schema = 'coaching_curriculum_backup' ORDER BY 1;
```

20 tablo görünmelidir. Sonra, Koçluk veritabanında:

```sql
DROP SCHEMA coaching_curriculum_backup CASCADE;
```

Bundan sonra Koçluk geçişleri `20261208110000_StudentDataWithoutCatalogLinks` sürümünün altına geri alınamaz (tablolar yoktur);
geri dönüş veritabanı yedeğinden yapılır.

