# ADR-003: Kazanım ağacı için ayrı müfredat servisi (curriculum-service)

**Durum:** Kabul edildi, 7 Aralık 2026 (kullanıcı kararı: "ayrı müfredat servisi")

## Bağlam

Kazanım ağacı (sınav, ders, ünite, konu, kazanım) bugün Koçluk veritabanındadır. Yeni içerik servisi
(ADR-002) her soruyu, videoyu ve etkinliği bu ağaca bağlayacak; ileride learning-service eksik kazanım
raporunu bu ağaçtan üretecek. Ağaç artık tek bir ürünün değil, birden çok servisin ortak başvuru
verisidir.

### Koçluk'taki bugünkü durum (7 Aralık 2026, `main` ce40267)

Katalog tabloları:

| Tablo | İçerik |
| --- | --- |
| `study_catalog_exams` | sınav kodu ve adı |
| `study_catalog_exam_sessions` | sınavın tarihli oturumları ve başvuru dönemi |
| `curriculum_versions` | müfredat sürümleri |
| `study_catalog_lessons`, `study_catalog_units`, `study_catalog_topics` | ders, ünite, konu (üst konu / alt konu) |
| `official_curriculum_editions`, `official_curriculum_topics` | MEB/ÖSYM resmî program baskıları |
| `study_catalog_outcomes`, `study_catalog_outcome_sources` | kazanımlar ve kaynak kimlikleri |
| `study_catalog_topic_outcomes` | onaylı konu–kazanım bağlantıları |
| `study_catalog_yks_scopes` | konunun hangi YKS testinde çıktığı |
| `outcome_duration_estimates`, `study_catalog_topic_outcome_shares` | kazanım süre tahmini ve konuya bölünen süre payları |

Koçluk'un öğrenci verisi bu tablolara **veritabanı yabancı anahtarıyla** bağlıdır:

| Öğrenci tablosu | Bağlandığı katalog tablosu |
| --- | --- |
| `student_learning_contexts.CurriculumVersionId` | `curriculum_versions` |
| `student_learning_contexts.TargetExamSessionId` | `study_catalog_exam_sessions` |
| `student_course_preferences.LessonId` | `study_catalog_lessons` |
| `student_topic_states.TopicId` | `study_catalog_topics` |
| `study_plan_tasks.TopicId` | `study_catalog_topics` |
| `study_plan_task_outcomes.(EstimateId, OutcomeId)` | `outcome_duration_estimates` → `study_catalog_outcomes` |

Katalog dışında 16 Koçluk dosyası (çalışma planı sihirbazı, haftalık plan, konu arama, öğrenci
raporu, veri dışa aktarma, onboarding) katalog tablolarını aynı veritabanında birleştirerek okur.
Bağlantılar `Restrict` silme kuralıyla korunur; öğrencinin seçtiği bir konu ya da oturum silinemez.

## Karar

> **Güncel karar (7 Aralık 2026, 21:30):** aşağıdaki "yerinde okuma kopyası" yaklaşımı geçicidir; yerine sondaki "Karar değişikliği: tek kaynak, hiçbir serviste kopya yok" bölümü geçer.

1. Yeni `curriculum-service` kazanım ağacının **tek yazarı** olur. Sahip olduğu veriler: sınav tanımları
   ve kodları; müfredat sürümleri; ders, ünite, konu, kazanım ve alt kazanım (mikro kazanım); resmî
   program baskıları ve kaynak bağlantıları; konu–kazanım bağlantıları ve onayları; YKS kapsamı.
2. Koçluk'a özgü veriler Koçluk'ta kalır ve Koçluk'ta yazılmaya devam eder: konu süresi
   (`EstimatedMinutes`), verim ağırlığı (`YieldWeight`), kazanım süre tahminleri ve süre payları,
   sınav oturum tarihleri, hedef kataloğu, puan modelleri.
3. **Yerinde okuma kopyası.** Koçluk'taki katalog tabloları aynı ad ve aynı kimliklerle yerinde kalır;
   curriculum-service'in sahip olduğu sütunlar artık yalnız curriculum olaylarını işleyen tüketici
   tarafından yazılır. Böylece 6 yabancı anahtar ve 16 dosyadaki sorgular değişmeden çalışır; öğrenci
   planları bozulmaz. content-service aynı olaylarla kendi okuma kopyasını tutar.
4. **Silme yok, pasife alma var.** curriculum-service yayımlanmış bir düğümü silmez, pasife alır.
   Okuma kopyaları da yalnız pasife alır; `Restrict` kuralları hiç tetiklenmez.
5. **Olay biçimi: sıralı değişiklik paketi.** Ağaçtaki her yayım (bugünkü "önizle → onayla → yayımla"
   akışı) tek bir `CurriculumChangeSetPublishedV1` olayı üretir. Olay, artan bir sıra numarası ve
   ebeveynler önce gelecek biçimde sıralanmış düğüm listesi taşır. Tüketici paketi tek işlemde uygular,
   son uyguladığı sıra numarasını saklar, eskiyi atlar; arada boşluk görürse eksik paketleri
   `GET /internal/curriculum/v1/change-sets?after={n}` ile ister.

   **Değişiklik (07.12.2026, adım 4a):** İlk sürümde olay yok; okuma kopyası paketleri
   `GET /internal/curriculum/v1/change-sets?after={n}` ile 30 saniyede bir çeker. Müfredat nadiren değişir;
   sıra numarasıyla çekmek boşluk ve mesaj sırası sorunlarını kendiliğinden çözer ve curriculum-service'e
   MassTransit gerekmez. Paketlerin sıra numaraları sırayla görünür olsun diye curriculum-service her paketi
   `change_sets` kilidi altında, düzenlemeyle aynı işlemde yazar. Gecikme sorun olursa yalnız
   "yeni paket var" bildirimi taşıyan olay sonra eklenebilir. Paket biçimi `curriculum-change/v1`:
   `{"format","kind":"changes","upserts":{liste:[satır]},"deletes":{liste:[anahtar]}}`; satırlar anlık
   görüntüdekiyle aynı biçimdedir, silme yalnız bağlantı listelerinde (kaynak, konu–kazanım, YKS kapsamı,
   baskı–ders) vardır.
6. Yönetim panelindeki "Müfredat Yönetimi" ekranı (onay kuyruğu, kalite sekmesi, toplu işler, denetim
   kaydı) curriculum-service'e bağlanır. Koçluk'a özgü alanların ekranları Koçluk'ta kalır.

## Servis bilgileri

| | |
| --- | --- |
| Dizin | `services/curriculum-service` |
| Veritabanı | kendi veritabanı, şema `curriculum` |
| Yerel port | 5013 (veritabanı 5439) |
| Gateway | `/api/curriculum/**`, `Curriculum:Enabled` anahtarıyla |

## Geçiş sırası (F0, ayrı PR'lar)

1. **İskelet:** curriculum-service; modeller Koçluk'taki katalog varlıklarının curriculum'a ait
   alanlarıyla aynı kimlik ve kurallarla.
2. **İlk aktarım:** Koçluk kataloğunun salt okunur dışa aktarımı (aynı kimlikler) curriculum
   veritabanına içerik paketi olarak yüklenir. Servisler birbirinin veritabanına bağlanmaz; aktarım
   bir işletim adımıdır ve iki kez çalıştırılınca 0 değişiklik verir.
3. **Gölge kip:** Koçluk hiçbir şey yazmaz; curriculum-service'in tam anlık görüntüsünü
   (`GET /internal/curriculum/v1/snapshot`, aktarım biçimi + son paket sırası, servis anahtarıyla) kendi katalog
   tablolarıyla satır satır karşılaştırır, yalnız Koçluk'ta da olan sütunlarda farkları sayar ve sonucu
   `coaching.curriculum_shadow_runs` tablosuna yazar (90 gün tutulur). Varsayılan kapalıdır
   (`Curriculum:Shadow:Enabled`, aralık `Curriculum:Shadow:IntervalMinutes`, varsayılan 60); yönetici
   `POST /api/coaching-admin/curriculum-shadow/runs` ile elle de çalıştırabilir. Sorgular
   `tools/curriculum/curriculum_shadow_gen.py` ile aktarım paketinin tablo listesinden üretilir. Kesmeden önce
   fark sıfır olmalıdır. Bu adımda curriculum-service'e yalnız aktarım yazdığı için paket yayımlayan aktarıcı
   ve paketleri uygulayan tüketici kesme adımında gelir.
4. **Kesme:** dört parça. **4a değişiklik akışı:** curriculum-service düzenlemeleri
   `CurriculumChangeRecorder` ile paket olarak kaydeder; Koçluk `CurriculumSyncProcessor` ile paketleri sırayla
   tek işlemde uygular (yalnız curriculum'a ait sütunlar; konu süresi ve verim ağırlığı Koçluk'ta kalır), yerini
   `coaching.curriculum_sync_log` tablosunda tutar. Uygulama `Curriculum:Sync:Enabled` ile açılır ve yönetici
   `POST /api/coaching-admin/curriculum-sync/start` ile başlatır; başlangıç için son bir saat içindeki en son gölge
   çalıştırması o sıra numarasında farksız eşleşmiş olmalıdır. Uygulanamayan ilk pakette (ör. yeni bir aktarım)
   durur. **4b:** yönetim uçları curriculum-service'e taşınır (`/api/curriculum/v1/management/...`: children, get,
   ekle/düzenle, taşı, durum). Kurallar Koçluk'unkiler, yalnız müfredat alanları için; konu süresi, verim ağırlığı,
   sınav oturumları ve süre tahminleri Koçluk'ta düzenlenir. Kararlar (07.12.2026): düğüm silinmez, pasife alınır
   ya da arşivlenir; konu–kazanım bağlantısı da silinmez, reddedilir (Koçluk'un süre payları ona bağlı; silinseydi
   Koçluk kopyasında silinemez, akış dururdu); kaynak kimliği, YKS kapsamı ve baskı–ders bağlantısı silinebilir; ünite ve konu taşımada yönetici yerinde taşıma ile "kopyala, eskisini
   pasife al" arasında seçer, çünkü curriculum-service Koçluk'un öğrenci kayıtlarına bakmaz. Her düzenleme parmak izi
   denetimiyle tek işlemde yapılır ve gerekçesiyle bir değişiklik paketi olarak kaydedilir (paket özeti denetim izidir).
   Bağlantı inceleme kuyruğu, kaynak kimlikleri, YKS kapsamı ve toplu durum 4b'nin ikinci parçasıdır. **4c:** yönetim paneli yeni uçlara bağlanır ve
   aşağıdaki 409 kuralı devreye girer: uygulama kipi açık ve başlatılmışken (`Curriculum:Sync:Enabled` + başlangıç kaydı)
   Koçluk'un müfredat yazan uçları `[CurriculumOwnedWrite]` ile 409 `Curriculum.MovedToCurriculumService` döner. Açık kalanlar
   Koçluk'un verisi: konu süresi/verim (`PATCH curriculum-management/topics/bulk`), sınav oturumları
   (`PUT curriculum-management/exams/{id}/sessions`), süre tahminleri, hedef okullar. Ders programı sürümleri de
   curriculum-service'e geçti (`/management/versions`). Koçluk'un eski içe aktarıcıları (katalog dosyaları, kazanım paketi)
   uygulama kipinde 409 döner; yeni müfredat paketleri curriculum-service'e değişiklik paketi yazarak yüklenir.
   **4d:** üretimde kesme.
   "Müfredat Yönetimi" curriculum-service'e geçer; Koçluk'un curriculum'a ait alanları
   değiştiren yönetim uçları `409` ile "bu kayıt artık Müfredat servisinde düzenleniyor" der; tüketici
   uygulama kipine geçer. Kesme öncesi Koçluk veritabanı yedeklenir; geri dönüş, yönetim uçlarını
   yeniden açıp tüketiciyi gölge kipe almaktır.
5. **Temizlik:** Koçluk'taki eski katalog yazma kodu (içe aktarıcılar, curriculum yönetim servisleri)
   bir sürüm boyunca kapalı tutulur, sonra kaldırılır.

## Sonuçlar

- Koçluk'un planlama kodu ve öğrenci verisi değişmez; risk kesme gününe ve tüketiciye toplanır.
- Katalog verisi iki yerde durur (curriculum ve okuma kopyaları). Tek yazar ve sıra numaralı paketler
  tutarlılığı sağlar; gölge kip ve sayım karşılaştırması kesmeden önce bunu kanıtlar.
- Yeni KM içerik paketleri (sınav, kazanım, kapsam) Koçluk'a değil curriculum-service'e yüklenir.

## Karar değişikliği (7 Aralık 2026, 21:30): tek kaynak, hiçbir serviste kopya yok

Bu bölüm yukarıdaki "yerinde okuma kopyası" kararının yerini alır. Kullanıcı kararı: müfredat servisi kendi başına
bir servistir; müfredat yalnız orada durur ve yalnız oradan yönetilir. Koçluk, İçerik ve ileride gelecek her servis
oradan okur; **hiçbir serviste müfredat kopyası olmaz**. Koçluk'taki öğrenciler test öğrencisidir; verileri gerekirse
silinebilir, bu yüzden geçiş gölge kip ve özellik bayrağı olmadan doğrudan yapılır.

Gerekçe (sektör uygulaması): her verinin tek kayıt sahibi olur, başka yerdeki kopyalar en fazla salt okunur önbellektir;
yerel kopyaya ancak gecikme ya da hacim zorunlu kılınca geçilir, çünkü sıra, tekrar, tazelik ve hata ayıklama sorunları
getirir; servisler arası tutarlı olması gereken referans veri için ayrı bir servis önerilir. 1EdTech CASE'te de içerik
ve ölçme sistemleri kazanımın kalıcı kimliğini saklar, çerçeveyi yayımlayan sunucu verir.

### Kurallar
1. **Sahiplik:** sınavlar, resmî programlar ve konuları, ders, ünite, konu, alt konu, kazanım, alt kazanım, kaynak
   kimlikleri, konu–kazanım bağlantıları, YKS kapsamı, baskı–ders bağlantıları, ders programı sürümleri yalnız
   curriculum-service'te. **Müfredatı anlatan çalışma verisi de** (kullanıcı kararı, 7 Aralık 2026, 21:40) orada:
   konu süresi (`EstimatedMinutes`) ve verim ağırlığı (`YieldWeight`), kazanım süre tahminleri, konu–kazanım süre
   payları, sınav oturumları (tarih, başvuru aralığı). **Hedef ve yerleştirme** (üniversite programları, LGS okulları,
   puan modelleri ve sürümleri, puan hesaplama ucu) da müfredat servisinde ayrı bir modül olarak durur (21:42).
2. **Tüketiciler kimlik saklar.** Bir servisin kendi iş verisi müfredat kimlikleriyle o serviste durur ve kopya sayılmaz:
   Koçluk'ta öğrenci bağlamı, öğrencinin seçtiği oturum ve hedef, planlar ve görevler; İçerik'te sorunun yeri. Tarihsel kayıtlar (görevde o gün planlanan kazanımın kodu ve adı) da
   kopya değil, yapılan işin kaydıdır.
3. **Veritabanı bağı yok.** Tüketicilerde müfredat tablolarına yabancı anahtar olmaz; geçerlilik müfredat servisinin
   yer denetimiyle sağlanır. Müfredatta silme yok (pasife alma, arşivleme, bağlantıyı reddetme), bu yüzden kopuk kimlik
   oluşmaz.
4. **Okuma sözleşmesi:**
   - Panel ve uygulamalar: ağ geçidinden `/api/curriculum/v1` (yetkili).
   - Servisler (servis anahtarı, ağ geçidinden geçmez): `/internal/curriculum/v1` altında `exams`, `lessons`,
     `lessons/{id}/bundle` (dersin ağacı, konu süresi ve verimi, onaylı konu–kazanım bağlantıları, kazanımlar, süre
     tahminleri ve payları, YKS kapsamı, baskı bağlantıları tek cevapta), `exam-sessions`, `resolve`,
     `placements/check`, `sequence`.
5. **Ortak istemci:** `shared/EduPlatform.Shared.Curriculum`. Bütün servisler müfredat servisini yalnız bununla çağırır:
   zaman aşımı, kısa yeniden deneme, devre kesici, bellek önbelleği ve müfredat servisi geçici olarak kapalıyken
   son bilinen değerle cevap (bayat önbellek). Önbellek kopya değildir: süreli, yalnız bellekte, sahibi her zaman
   müfredat servisi.
6. **Değişiklik bildirimi:** değişiklik paketleri (`change_sets`) kalır; tüketiciler bunu yalnız önbelleklerini
   tazelemek için okur ("şu kimlikler değişti"), veriyi saklamak için değil. RabbitMQ ile bildirim sonraki adımdır.
7. **Yönetim:** admin panelinde Koçluk'tan bağımsız "Müfredat" bölümü; yalnız müfredat servisine bağlı. Konu süresi ve
   verim, süre tahminleri, sınav oturumları ve "Hedefler ve puan modelleri" de bu bölümde düzenlenir; Koçluk'ta
   müfredatla ilgili düzenleme ekranı kalmaz.

### Geçiş planı
- **A (müfredat servisi):** A1 iç okuma uçları; A2 ortak istemci; A3 değişiklik bildirimiyle önbellek tazeleme;
  A4 panelde Müfredat bölümü (toplu içe aktarma, değişiklik geçmişi, kullanım bilgisi); A5 üretime alma.
- **B (Koçluk'u kopyadan kurtarma):** B1 çalışma verisi (konu süresi ve verim, süre tahminleri ve paylar, sınav
  oturumları) müfredat servisine taşınır, yönetimi ve iç okuması orada; B2 hedef ve yerleştirme modülü (programlar,
  LGS okulları, puan modelleri, `POST /internal/curriculum/v1/score`) müfredat servisine taşınır; B3 Koçluk'un bütün
  okumaları ortak istemciye geçer (bellekte birleştirme), Koçluk'ta müfredata giden yabancı anahtarlar kalkar;
  B4 Koçluk'taki müfredat ve hedef tabloları, eşitleme/gölge/uygulama kodu, 409 katmanı, eski içe aktarıcılar ve Koçluk
  içindeki müfredat yönetim uçları ve ekranları kaldırılır.
- **C (İçerik):** zaten kimlik saklıyor (#286); ortak istemciye geçer.
- Bu karardan önce yazılan adım 3 (gölge kip), 4a (değişiklik akışının uygulanması) ve 4c'nin 409 katmanı B3'te
  kaldırılır; yerlerine yukarıdaki kurallar geçer.

### Hedef ve yerleştirme modülü (B2, 7 Aralık 2026)
- **Veri:** `target_programs` (üniversite programları), `target_schools` (LGS okulları), `score_models` (yıllık puan
  modelleri), `score_model_versions` (yükleme, geri alma ve silme geçmişi). Kimlikler Koçluk'takiyle aynı; öğrencinin
  seçtiği hedef Koçluk'ta bu kimlikle kalır.
- **Kurallar:** sınav biçimleri (bölümler, soru sayıları, yanlış/doğru oranı), puan türleri, en düşük ham puan koşulları
  ve puan hesabı (`ScoreCalculator`) müfredat servisinin alanında. Koçluk'taki hesapla aynı sonuçları verir.
- **Okuma (servis anahtarı):** `exam-formats`, `score-types`, `targets/programs`, `targets/schools`,
  `targets/resolve`, `score-models`, `POST score` (oturumların bölüm netlerinden puan, aralık, sıralama ya da
  hesaplanmama nedeni). Ortak istemcide aynı adlarla.
- **İlk aktarım:** `content-packs/target-import/v1` (Koçluk'tan dışa aktarma, müfredat veritabanına tek işlemde
  aktarma; silmez, ikinci çalıştırma bir şey değiştirmez). Prova: `tests/E2E/target-import.postgres.test.mjs`.
- **Yönetim (panelde "Müfredat > Hedefler ve puan modelleri"):** program ekleme, düzenleme ve pasife alma; okul ekleme
  (il ve ilçe ortak konum dizininden doğrulanır), düzenleme ve pasife alma; yıllık puan modeli şablonu, önizleme,
  uygulama, geçmiş, geri alma ve silme. Her yazma 5–500 karakterlik gerekçe ve gösterilen parmak izini ister,
  `target_audit` tablosuna yazılır. Programlar ve okullar silinmez, pasife alınır: öğrencilerin Koçluk'taki hedefleri
  kimliklerini korur. Uçlar `/api/curriculum/v1/management/targets/...` ve `/management/score-models/...`.

### B3 planı: Koçluk'un okumaları müfredat servisine (8 Aralık 2026)
Koçluk'ta müfredat ve hedef verisine dokunan yaklaşık 60 üretim dosyası ve 58 test dosyası var. Davranış bozulmadan geçmek
için adımlar küçük tutulur; her biri ayrı PR ve CI ile doğrulanır (Koçluk projeleri bu ortamda derlenemiyor, doğrulama
CI'da).
1. **B3.0 (müfredat servisi):** Koçluk'un hedef arama mantığı (Türkçe harf katlamalı arama, YKS/LGS süzgeçleri, yüzler)
   ve testleri müfredat servisine taşınır: `targets/admissions`, `targets/admissions/facets`. Koçluk aynı sonucu bu
   uçtan alır.
2. **B3.1 (Koçluk altyapısı):** Koçluk ortak istemciyi kaydeder; testler için bellekte çalışan bir müfredat istemcisi
   (`InMemoryCurriculumClient`, müfredat servisinin kendi okuyucularını ve `ScoreCalculator`'ını kullanır). Okuma yolu değişmez.
3. **B3.2 (hedef ve puan):** puan tahmini, hedef seçimi, hedef arama, ilk giriş sihirbazındaki hedef adımı, deneme
   ilerlemesi ve veri dışa aktarma ortak istemciye geçer; Koçluk'taki hedef ve puan modeli yönetimi kaldırılır.
   - **B3.2a (yapıldı):** puan modelleri ve puan hesabı müfredat servisinden; Koçluk'un puan modeli yönetimi ve uçları
     kalktı, panel müfredat servisinin yönetim uçlarını kullanır.
   - **B3.2b (yapıldı):** okul ve program okumaları (hedef seçimi, Hedefim, sihirbazın okul ve hedef adımları, profil
     okulu, deneme ilerlemesi, puan tahmininin hedefi) `targets/resolve` ile; sihirbaz listeleri yeni `targets/lists/...`
     uçlarından (`TargetListReader`, Koçluk'taki kuralların aynısı); hedef arama `targets/admissions`'tan. Koçluk'un
     program yönetimi kalktı, panel programları müfredat servisinde düzenler (silme yok, pasife alma var). Hedefin
     Koçluk'taki eski kopyaya (`target_catalog`) yabancı anahtarı kalktı (`GoalTargetsWithoutCatalogLinks`); hedef
     kimliği kalır. Koçluk'un okul yönetimi ekranı ve içe aktarıcıları B4'e (ve panelde A4'e) kadar eski kopyayı
     düzenler; öğrenci tarafı bu kopyayı artık okumaz. Test istemcisi (`InMemoryCurriculumClient`) bellekte bir
     `CurriculumDbContext` üzerinde müfredat servisinin kendi okuyucularını çalıştırır.
4. **B3.3 (sınav oturumları ve biçimleri):** öğrenci bağlamındaki oturum seçimi ve deneme bölümleri istemciden okunur.
   - **B3.3 (yapıldı, oturumlar):** sınavlar ve oturumları (`exams`, `exam-sessions`) istemciden: hedef sınav tarihi
     (`CoachingExamSessions`), öğrenme kurulumundaki oturum seçimi ve açık yıllar, sihirbazın oturum adımı, haftalık planın
     sınav listesi ve bitişi, Bugün ekranı ve sınav arama listesi. Koçluk'un sınav tablosunu tohumlayan testler geçiş
     süresince onu bellekteki müfredat istemcisine her okumada kopyalar (`CurriculumMirror`); B4'te tablo kalkınca
     testler yalnız istemciyi tohumlar. Deneme bölümleri (`PracticeExamRules`) Koçluk'ta kod olarak duruyor; müfredat
     servisindeki `ExamFormats` ile aynı. Koçluk'un kopyası B4'te `exam-formats` okumasına geçerek kalkar (açık iş).
5. **B3.4 (çalışma planı):** konu, kazanım, süre tahmini ve paylar ders paketinden (`bundle`) okunur; haftalık plan,
   otomatik plan önizleme, elle plan, öğrenme kurulumu, alıştırma uyarlama, konu arama, öğrenci kaynakları ve raporlar.
   - **B3.4a (yapıldı, öğrenme kurulumu):** program sürümleri (`curriculum-versions`, yeni), dersler (`lessons`, artık
     kaynak kimliğiyle) ve ders paketleri; `CoachingStudyCatalog` Koçluk'taki kuralları taşır (amaçlara göre dersler, YKS
     puan türü kapsamı, YÖKDİL alanı, yaprak konular, ünite sırası). Öğrenme kurulumunun kaydı, kataloğu ve görünümü ile
     profil değişince program seçimi buradan. Ad sıralaması Türkçe alfabe (önce veritabanının harmanlaması belirliyordu).
     Testler Koçluk'un katalog kopyasını `CurriculumMirror` ile istemciye yansıtır.
   - **B3.4b (yapıldı):** konu arama, öğrenci denemeleri, kaynaklar, çalışma raporu, elle plan, deneme sonrası öneri ve
     kişisel veri dışa aktarma dersleri, konuları ve kazanım sırasını müfredat servisinden okur (konu adları `resolve` ile).
     Bu özelliklerin işi ve öğrenci verisi Koçluk'ta kalır. Dışa aktarma, müfredat servisi cevap vermezse konu adları
     olmadan çıkar.
   - **B3.4c (yapıldı):** haftalık plan, otomatik plan önizleme ve öğrencinin kazanım listesi kazanımları, programları, süre
     tahminlerini ve konu paylarını ders paketlerinden okur (`CoachingStudyCatalog.OutcomeRowsAsync`: yıl, ders programı,
     YKS kapsamı ve dışlanan kazanımlar, son yayımlanmış tahmin, pay kuralı). Paket artık bağlı kazanımların programlarını
     (`IsBound`) ve tahminlerinin bütün paylarını da verir; kazanımda kaynak türü ve ders saati var. Kaydedilmiş bağlantılar
     için yeni `outcomes/resolve`. Plan görünümü ve kişisel veri dışa aktarma müfredat servisi cevap vermezse bağlantıları
     anlık kopyalarıyla gösterir. Koçluk'un `YksCatalogEligibility` ve `CatalogUnitOrder` yardımcıları kalktı.
6. **B3.5:** Koçluk'ta müfredat tablolarına giden yabancı anahtarlar kalkar (kimlikler kalır).
   - **B3.5 (yapıldı):** öğrenme bağlamı (program, hedef oturum), ders tercihleri, konu durumları, plan görevleri ve görevlerin
     kazanım bağlantıları kimlikleri tutar; Koçluk'taki eski kopyaya yabancı anahtar yok (`StudentDataWithoutCatalogLinks`;
     adı ne olursa olsun bu tablolardan kopyaya giden her anahtar düşer, dizinler kalır). Deneme sonuçlarını kopyaya bağlayan
     tetikleyiciler (`guard_exam_catalog_references`, `guard_catalog_exam_history`) da kalktı; denemelerin ders ve konu
     denetimi müfredat servisiyle yapılır. Hedeflerin bağı B3.2b'de kalkmıştı.

**Sıra koşulu:** B3.2 ve sonrası üretime alınmadan önce müfredat servisi üretimde çalışıyor ve iki aktarma paketi
(`curriculum-import/v1`, `target-import/v1`) uygulanmış olmalı (A5). Aksi halde Koçluk okuyacak veri bulamaz.

### A4a: eksik yönetim uçları müfredat servisinde (8 Aralık 2026)

Panelin yalnız Koçluk üzerinden yapabildiği işler müfredat servisine taşındı; kurallar Koçluk'takilerle aynıdır:

- **Süre tahminleri:** `GET/POST /management/outcomes/{id}/estimates`, `PUT …/estimates/{estimateId}/publication`. Yeni tahmin incelenmiş
  (`ReviewedStudy`) ve yayında değil olarak açılır; konu payı verilmezse son yayımlanan payların yeni dakikalara göre ölçeklenmiş hali alınır.
  Paylar onaylı etkin konuları tam kapsar ve her bileşenin toplamını tutar (`OutcomeScopeBudget`). Yayın için onaylı bağlantı gerekir; aynı sınav,
  ders ve örtüşen yıllardaki başka bir program sürümünde aynı kodlu kazanım yayındaysa reddedilir. Tahmin silinmez, yayından kaldırılır.
- **Konu süresi ve ağırlığı toplu:** `POST /management/topics/study` (1–200 konu). Her satır açıldığı andaki değerleri taşır; bu arada değişen konu atlanır.
- **Kalite raporu:** `GET /management/quality` ve `GET /management/quality/export.csv` (süresi yok, kazanımı yok, YKS kapsamı yok, üst kaydı pasif,
  onay bekleyen bağlantı).

Her yazma tek değişiklik kümesidir (`durationEstimates`, `topicOutcomeShares`, `topics`). A4b'de panel bu uçlara geçer; Koçluk'taki karşılıkları B4a'da silinir.

### A4b: panel yalnız müfredat servisini kullanır (8 Aralık 2026)

Yönetim panelindeki "Müfredat Yönetimi", "Kazanım onayları", "Müfredat ve program sürümleri" ve "Hedef kataloğu > LGS okulları"
artık bütün okuma ve yazmalarını `api/curriculum/v1/management` uçlarına yapar. Koçluk modu (`CoachingCurriculumOwnerService`) ve
`curriculum-sync/apply` çağrıları kaldırıldı.

- Kayıtlar, bağlantılar ve süre sürümleri silinmez: kayıt pasife alınır, bağlantı reddedilir, süre yayından kaldırılır.
- Konunun süresi ve sınav ağırlığı konu kaydıyla birlikte kaydedilir. Satır içi toplu düzenleme, satırın gösterdiği değerleri de gönderir;
  bu arada değişen konu atlanır.
- Sınav oturumları, sınav kaydedildikten sonra ayrı uçla bütün olarak değiştirilir.
- Okullar müfredat servisinin hedef kataloğundandır; "kullanımı incele" ve kalıcı silme kaldırıldı (öğrenci hedefleri kimlikleri tutar).
- Koçluk'a yazan "Toplu katalog aktarımı" ve "Kazanım paketleri" ekranları kaldırıldı. Müfredat aktarımı müfredat servisinin aktarma
  paketleriyle yapılır.

### B4a: Koçluk'taki müfredat yönetimi kaldırıldı (8 Aralık 2026)

Koçluk'tan silinenler: müfredat/katalog/kazanım/program yönetim uçları ve servisleri (`Catalogs/` klasörünün tamamı), içe aktarıcılar
ve `tools/Coaching.Catalog` aracı, gölge karşılaştırma ve değişiklik akışı (işçiler, istemciler, `curriculum-shadow` ve
`curriculum-sync` uçları), 409 koruması (`CurriculumOwnedWrite`) ve okul yönetimi uçları. Gateway'deki katalog/kazanım aktarım rotaları
kaldırıldı. Öğrencinin kazanım listesi ve otomatik plan `StudyOutcomeReader` ile müfredat servisinden okur.

Kalanlar (B4b/B4c, aşağıda tamamlandı): Koçluk'un eski katalog tabloları ve varlıkları (testler hâlâ `CurriculumMirror` ile bu tablolardan test
istemcisini dolduruyor), `curriculum_shadow_runs` ve `curriculum_sync_log` tabloları. Deneme bölüm kuralları
(`PracticeExamRules`) kod içi sabit profillerdir, Koçluk tablosu okumaz; müfredat servisinin `exam-formats` okumasıyla aynı
kalması B4b'de bir sözleşme testiyle denetlenir.

Yönetimle ilgili Koçluk testleri silindi; aynı kurallar müfredat servisinin testlerindedir. Öğrenci tarafındaki kazanım planlama
testleri (`CoachingOutcomePlanningTests`) verilerini doğrudan geçiş tablolarına yazacak biçimde yeniden yazıldı.

### B4b–B4c: Koçluk'un katalog tabloları modelden çıktı (8 Aralık 2026)

B4b: Koçluk testleri müfredatı veritabanından değil, bellekteki test kataloğundan (`TestCatalog`) okur; kayıtlar
`CurriculumMirror.Project` ile test istemcisine aktarılır. Eski şemayı sınayan geçiş testleri tablolara yazmaya devam eder.

B4c: Koçluk'un modelinden müfredat varlıkları (ders, ünite, konu, sınav ve oturumları, kazanımlar, resmî program, süre tahminleri,
YKS kapsamları, müfredat sürümleri) ile `curriculum_shadow_runs` ve `curriculum_sync_log` çıkarıldı. Geçiş
`20261209090000_CurriculumCopyToBackupSchema` bu 17 tabloyu silmez; olduğu gibi `coaching_curriculum_backup` şemasına taşır
(`ALTER TABLE … SET SCHEMA`). Geri alma tabloları `coaching` şemasına geri taşır. Öğrenci verilerinin bu tablolara bağları ve
sınav sonucu tetikleyicileri bir önceki geçişte (`StudentDataWithoutCatalogLinks`) kaldırılmıştı. Yedek şemanın silinmesi otomatik
değildir: geçişten sonra müfredat servisinin üretimdeki verisi doğrulanınca elle yapılır (runbook bölüm 7).

### B4c-2: Koçluk'un hedef kataloğu ve puan modelleri modelden çıktı (8 Aralık 2026)

LGS okulları, üniversite programları ve puan modelleri B2'den beri müfredat servisinin hedef ve yerleştirme modülündedir. B3'ten
beri Koçluk onları ortak istemciyle okur. Koçluk'ta yalnız öğrencinin seçtiği hedefin kimliği kalır (`academic_goals`,
`student_primary_goals`, profil); bu kimliklerin yabancı anahtarları `GoalTargetsWithoutCatalogLinks` geçişinde kaldırılmıştı.
Koçluk modelinden `TargetCatalogEntry`, `TargetSchool`, `TargetUniversityProgram`, `CoachingScoreModel` ve
`CoachingScoreModelVersion` çıkarıldı. Puan kuralları (`ScoreModelRules`, `MinRawScoreRules`) kod içi kurallar olarak kaldı.
`20261209100000_TargetCatalogToBackupSchema` geçişi `target_catalog`, `score_models` ve `score_model_versions` tablolarını
B4c'deki gibi silmeden `coaching_curriculum_backup` şemasına taşır. Okul ve program varlık testleri müfredat servisinin
varlıklarına çevrildi.

### B4 temizliği (8 Aralık 2026)

- Sözleşme testi `PracticeExamFormatsContractTests`: Koçluk'un deneme bölüm kuralları (`PracticeExamRules`, kod içinde) ile
  müfredat servisinin `exam-formats` çıktısı karşılaştırılır. Kod, ad, yanlış böleni, bölümler ve soru sayıları bire bir aynı
  olmalıdır. Net hesabı ve dil sınavı ayrımı da iki tarafta aynı olmalıdır.
- Kaldırılan Koçluk müfredat uçlarını taklit eden ve hiçbir Playwright projesinin çalıştırmadığı
  `tests/E2E/specs/coaching-curriculum.spec.mjs` silindi.
- `coaching-admin-catalog.spec.mjs` dosyasından kaldırılan katalog aktarımı testleri çıkarıldı. Öğrenci planı erişim
  denetimleri dosyada kaldı.
- Koçluk tablolarına yazan Ekim 2026 hedef aktarım betikleri `tools/archive/target-catalog-2026-10/` altına taşındı.
  Kaynak ayrıştıran Python betikleri `tools/target-catalog/` altında yerinde kaldı.

### C: içerik servisi ortak istemciyi kullanır (8 Aralık 2026)

İçerik servisinin kendi HTTP istemcisi (`CurriculumDirectoryClient`) kaldırıldı. `ICurriculumDirectory` artık ortak istemcinin
(`ICurriculumClient.ResolveAsync`, `CheckPlacementAsync`) ince bir uyarlayıcısı. Zaman aşımı, yeniden deneme, devre kesici,
önbellek ve önbelleği tazeleme bütün servislerde aynı. Yer denetimi önbellekten cevaplanmaz. İstemcinin "ulaşılamıyor" hatası
içerik servisinin kendi "biraz sonra yeniden deneyin" cevabına çevrilir.

### A5: müfredat servisi üretimde (9 Aralık 2026)

- `docker-compose.curriculum.production.yml`: `curriculum-migrations`, `curriculum-service` (paylaşılan PostgreSQL'de ayrı
  veritabanı ve rol, `CURRICULUM_CONNECTION_STRING`; dışarı port açılmaz, sağlık denetimi `/health/ready`), Koçluk'a
  `Services__CurriculumService` ve `Curriculum__Client__RefreshCache=true` (Koçluk müfredat servisi sağlıklı olmadan
  başlamaz), gateway'de `Curriculum__Enabled`.
- `pull-release-images.sh` overlay'i ve imajı her zaman ekler; `CURRICULUM_CONNECTION_STRING` yoksa durur. İmaj iş akışı
  `curriculum-service` imajını üretir.
- Koçluk'ta `--migrate-to <geçiş>`: yayın yeni imajla adı verilen geçişe geri alınabilir (geri dönüş talimatı).
- Yayın sırası ve geri dönüş: `docs/CURRICULUM_CUTOVER_RUNBOOK.md` bölüm 0.
- Müfredat servisine ulaşılamazsa ve önbellek boşsa servisler 503 ve `Curriculum.Unavailable` döner
  (`CurriculumExceptionHandler`); ortak istemci gerçek servise karşı `CurriculumClientWireTests` ile sınanır.

### A4 tamamlandı: toplu aktarım, değişiklik geçmişi, kullanım bilgisi (9 Aralık 2026)

- **Toplu aktarım** (`/management/imports/preview`, `/apply`, `/template`; panelde "Toplu müfredat aktarımı"):
  `curriculum-tree/v1` JSON'u ders, ünite, konu ve alt konuları (konu süresi ve verimiyle) (kaynak, kaynak kimliği) ile
  eşler. Önce önizlenir; önizlemenin parmak izi ve gerekçeyle, ağaç düzenlemeleriyle aynı kilitte tek işlem ve tek
  değişiklik paketi olarak uygulanır. Yeni kayıtlar pasif gelir; aktarım kayıt taşımaz, pasife almaz, silmez. Kazanımlar
  resmî programlarıyla (içerik paketleri, kazanım düzenleyicisi) gelir.
- **Değişiklik geçmişi** (`/management/change-sets`, `/change-sets/{sıra}`; panelde "Müfredat değişiklik geçmişi"):
  her düzenleme, aktarım ve paket; liste ve metinle süzülür, satırlarıyla açılır (en çok 500).
- **Kullanım bilgisi**: Koçluk `POST /api/coaching-admin/curriculum-usage` (SystemAdmin) bir kaydı kullanan öğrenci ve
  görev sayısını verir (öğrenci adı yok). Müfredat Yönetimi seçili ders, konu ve kazanımda "Kullanım durumu" yanında
  gösterir.

### Koçluk envanteri (7 Aralık 2026)
- Koçluk'taki müfredat tabloları: `study_catalog_exams`, `study_catalog_lessons`, `study_catalog_units`,
  `study_catalog_topics`, `official_curriculum_editions`, `official_curriculum_topics`, `study_catalog_outcomes`,
  `study_catalog_outcome_sources`, `study_catalog_topic_outcomes`, `study_catalog_yks_scopes`,
  `official_curriculum_lesson_bindings`, `curriculum_versions`.
- Müfredat servisine taşınan çalışma verisi (B1): konu `EstimatedMinutes`, `YieldWeight`,
  `study_catalog_exam_sessions`, `outcome_duration_estimates`, `study_catalog_topic_outcome_shares`. Müfredat
  servisinde aynı kimliklerle `topics` sütunları, `exam_sessions`, `outcome_duration_estimates`,
  `topic_outcome_shares`; içe aktarma paketi ve değişiklik paketleri bunları da taşır.
- Koçluk'ta kalan, müfredata yabancı anahtarla bağlı iş verisi (B3'te bağ kalkar, kimlik kalır): `study_plan_tasks`
  (konu), `study_plan_task_outcomes` (kazanım), öğrenci bağlamı (`curriculum_version`, ders, konu, sınav oturumu),
  öğrenci konu durumu (konu).
- Müfredatı okuyan Koçluk kodu (B2): `StudyPlanning` altında 15 dosya (en yoğunları haftalık kazanım planı, öğrenme
  kurulumu, alıştırma uyarlama, sınav oturumları, konu arama, otomatik plan önizleme, elle plan), `OutcomeScopeBudget`,
  `YksCatalogEligibility`, veri dışa aktarma.
- Kaldırılacak Koçluk kodu (B3): `Catalogs` altında yönetim, içe aktarma, yayın, silme, gölge, uygulama SQL'i ve
  sahiplik; `CurriculumShadowRun`, `CurriculumSyncEntry`; ilgili uçlar ve panel bileşenleri.
