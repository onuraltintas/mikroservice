# Müfredat servisinin üretime alınması ve Koçluk'un geçişi (ADR-003 A5, 09.12.2026)

> **Durum (10.12.2026):** Kesme 3856fd2 ile yapıldı (Koçluk 10 sn kapalı, 18 tablonun sayıları eşit). Kullanıcı kararıyla
> (10.12.2026) bir hafta beklenmeden yedek şema kaldırılıyor (bölüm 7; talimat `claude/ops-mufredat-yedek-sema-kaldirma-2026-12-10.md`).
> Prova betiği (`infrastructure/scripts/curriculum-rehearsal.sh`, `infrastructure/rehearsal/curriculum/`) ve hedef aktarım
> paketi (`content-packs/target-import/v1`) kaldırıldı; aşağıdaki bölümler tarihî kayıttır. Geri dönüş artık yalnız
> veritabanı yedeğinden yapılır. `content-packs/curriculum-import/v1` biçimi ve üreteci müfredat servisinin anlık görüntü
> sorgusunu ve değişiklik kaydı testlerini de beslediği için yerinde kalır.

Bu talimat ADR-003'ün bütün parçalarını (müfredat servisi, Koçluk'un müfredatı ortak istemciden okuması, Koçluk'taki eski
tabloların yedek şemaya taşınması, panelin Müfredat bölümü, içerik servisinin ortak istemcisi) **tek yayında** üretime alır.
Gölge kip ve değişiklik akışı kodu B4a'da kaldırıldı; aşağıdaki 2–4. bölümler yalnız tarihî kayıttır.

Her adım **ayrı onayla** uygulanır. Kayıt içerikleri (ad, metin, kimlik) yazdırılmaz; yalnız sayı ve durum bildirilir.
Beklenmeyen bir sonuçta durulur ve "Geri dönüş" uygulanır.

## Prova (yayından önce, bir kez)

Yayından önce bütün yol son Koçluk yedeğinin bir kopyasında denenir. Betik canlı veritabanına ve konteynerlere bağlanmaz;
kendi geçici PostgreSQL konteynerini kendi ağında açar ve sonunda siler.

```bash
cd /opt/eduivme   # depo kopyası; betik yolu buna göredir
infrastructure/scripts/pull-release-images.sh <commit>
infrastructure/scripts/curriculum-rehearsal.sh <commit>            # son günlük yedek
infrastructure/scripts/curriculum-rehearsal.sh <commit> /var/backups/eduivme-db/postgres/daily/<tarih>/
```

Betiğin yaptığı (sırayla, her adım bir öncekine bağlı):

1. `coaching_db.dump` dosyasını `SHA256SUMS` ile denetler ve geçici veritabanına geri yükler.
2. Taşınacak 20 tablonun satır sayılarını ve öğrenci verisinin bu tablolara bağlandığı yerleri kaydeder (`infrastructure/rehearsal/curriculum/capture.sql`).
3. Müfredat veritabanını ve rolünü açar, müfredat geçişlerini çalıştırır.
4. `curriculum-import/v1` ve `target-import/v1` paketlerini **ikişer kez** çalıştırır; ikinci çalıştırma hiçbir şey değiştirmemelidir.
5. Her tablonun müfredattaki satır sayısını Koçluk'takiyle karşılaştırır.
6. Yayının Koçluk geçişlerini çalıştırır ve denetler (`check.sql`):
   - 20 tablo bütün satırlarıyla `coaching_curriculum_backup` şemasında;
   - Koçluk'ta yedek şemaya bağlanan anahtar ya da işlev kalmamış;
   - öğrenci verisindeki her konu, ders, kazanım süresi, sınav oturumu ve hedef kimliği müfredat veritabanında bulunuyor
     (deneme sonuçlarındaki JSON kimlikleri de).
7. Geri dönüşü dener: `--migrate-to 20261208100000_GoalTargetsWithoutCatalogLinks`, tabloların aynı sayılarla geri
   geldiğini denetler (`rollback-check.sql`), sonra yeniden ileri alır ve 6. adımın denetimini tekrarlar.

Rapor `/root/reports/<tarih>-curriculum-rehearsal/report.txt` dosyasına yazılır; yalnız sayı ve durum içerir. Son satır
`RESULT: PASSED` olmalıdır. `RESULT: FAILED` ise yayın yapılmaz; raporu gönderin. Geçici dosyalar (dışa aktarılan
katalog dahil) betik bitince silinir. İnceleme için `KEEP=1` konteyneri bırakır ve nasıl silineceğini yazar.

## 0. Yayın sırası

**Neden sıra önemli:** yeni Koçluk müfredatı yalnız müfredat servisinden okur ve geçişleri eski katalog tablolarını
`coaching_curriculum_backup` şemasına taşır. Aktarım paketleri ise Koçluk'un `coaching` şemasından okur. Bu yüzden müfredat
servisi ve aktarımlar **Koçluk'tan önce**, eski Koçluk çalışırken yapılır.

1. **Yedek.** Koçluk veritabanının yedeği alınır ve geri yüklemesi denenir (`docs/DB_BACKUP_RUNBOOK.md`).
2. **Veritabanı ve rol.** Paylaşılan PostgreSQL'de ayrı veritabanı ve en az yetkili rol:
   ```sql
   CREATE ROLE curriculum LOGIN PASSWORD '<parola>';
   CREATE DATABASE curriculum OWNER curriculum;
   ```
   `.env`: `CURRICULUM_CONNECTION_STRING=Host=postgres;Port=5432;Database=curriculum;Username=curriculum;Password=<parola>`.
   `INTERNAL_SERVICE_API_KEY`, `JWT_*` zaten tanımlıdır (diğer servislerle aynı değerler).
3. **İmajlar.** `infrastructure/scripts/pull-release-images.sh <etiket>`. Betik `CURRICULUM_CONNECTION_STRING` yoksa durur;
   `curriculum-service` imajını ve `docker-compose.curriculum.production.yml` overlay'ini her zaman ekler.
4. **Yalnız müfredat servisi** (eski Koçluk çalışmaya devam eder):
   ```sh
   CURRICULUM_SERVICE_TAG=<etiket> docker compose --env-file .env -p eduivme-production <overlay'ler> up -d curriculum-migrations curriculum-service
   # Sonra .env'deki aynı *_TAG değişkenlerini <etiket> yapın; yoksa yeniden oluşturulan konteyner eski imaja döner (docs/CI_CD_AND_PRODUCTION_MONITORING.md, "Servis başına sürüm etiketi").
   ```
   `curriculum-migrations` başarıyla biter; `curriculum-service` sağlıklı (`/health/ready` 200) olur. Şema `curriculum`,
   sınavlar ve sınav biçimleri tohum olarak gelir.
5. **Aktarımlar** (Koçluk'tan salt okunur dışa aktarım, müfredat veritabanına tek işlemde içe aktarım):
   - `content-packs/curriculum-import/v1/README.md` adımları. Beklenen: her tablo `N exported, N matching`; ikinci
     çalıştırma `nothing changed`.
   - `content-packs/target-import/v1/README.md` adımları (okullar, programlar, puan modelleri).
6. **Geri kalan yayın.** Her zamanki yayın komutu (bütün servisler). `coaching-migrations` şunları uygular:
   öğrenci verisinin müfredat bağlarının kaldırılması, eski katalog, hedef ve puan modeli tablolarının (20 tablo)
   `coaching_curriculum_backup` şemasına taşınması. Koçluk `curriculum-service` sağlıklı olmadan başlamaz.
7. **Doğrulama** (yalnız sayı ve durum):
   - Gateway: `GET /api/curriculum/v1/management/children?kind=exams` (SystemAdmin) 200.
   - Bir öğrenci hesabıyla: öğrenme kurulumu dersleri, haftalık plan, kazanım listesi, hedef arama, puan tahmini açılır.
   - Koçluk günlüklerinde `Curriculum.Unavailable` (503) yok.
   - `SELECT count(*) FROM information_schema.tables WHERE table_schema = 'coaching_curriculum_backup'` → 20.
8. **Gözlem.** En az bir hafta; sonra bölüm 7 (yedek şemanın kaldırılması).

### Geri dönüş

- 6. adımdan **önce**: müfredat servisi durdurulur; Koçluk hiç değişmemiştir.
- 6. adımdan **sonra**: önce **yeni** Koçluk imajıyla geçişler önceki yayının son geçişine geri alınır
  (`docker compose … run --rm coaching-migrations --migrate-to 20261208100000_GoalTargetsWithoutCatalogLinks` gibi;
  hedef, önceki yayındaki son geçiştir. Tablolar yedek şemadan geri taşınır; bunu Down geçişleri yapar), sonra önceki yayın etiketine dönülür. Veri kaybı yoktur. Emin olunamazsa 1. adımdaki yedekten dönülür.

### Bilinen davranış

- Müfredat servisi kısa süre kapalı kalırsa Koçluk son bilinen cevapları (24 saate kadar) kullanır. Hiç cevap yoksa
  öğrenciye 503 ve "Müfredat servisine şu an ulaşılamıyor. Biraz sonra yeniden deneyin." döner.
- Paneldeki müfredat düzenlemeleri Koçluk'a birkaç saniye içinde yansır (`Curriculum__Client__RefreshCache=true`).

## Tarihî: kesme planının ilk hâli (07.12.2026)

## Parçalar

| Parça | Nerede | Ne yapar |
| --- | --- | --- |
| İlk aktarım | `content-packs/curriculum-import/v1` | Koçluk kataloğunu aynı kimliklerle müfredat veritabanına yazar (README'deki adımlar). |
| Gölge kip | Koçluk, `Curriculum:Shadow:Enabled` | Koçluk kopyasını müfredat servisinin anlık görüntüsüyle satır satır karşılaştırır; hiçbir şey yazmaz. Sonuçlar `coaching.curriculum_shadow_runs`. |
| Değişiklik akışı | Koçluk, `Curriculum:Sync:Enabled` | Müfredat servisinin paketlerini 30 saniyede bir çekip kopyaya uygular. Konum `coaching.curriculum_sync_log`. |
| Sahiplik | Koçluk | Akış açık ve başlatılmışken Koçluk'un müfredat yazan uçları 409 döner; panel müfredat servisine yazar. |
| Paket kaydedici | Müfredat DB, `curriculum.record_change_set(...)` | SQL ile müfredat veritabanını değiştiren içerik paketleri değişikliklerini bununla paket olarak kaydeder. |

### Ön koşullar (tarihî)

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

