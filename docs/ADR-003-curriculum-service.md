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

## Ek (7 Aralık 2026): diğer servisler sorar, kopya tutmaz

Karar: müfredat tek yerde, curriculum-service'te durur ve oradan yönetilir. Koçluk dışındaki servisler müfredatın
kopyasını tutmaz; yalnız düğüm kimliklerini saklar ve gerektiğinde curriculum-service'e sorar. Sektördeki yerleşik
ilke "her verinin tek kayıt sahibi" ve "kopyaya ancak gecikme ya da hacim zorunlu kılınca geçilir"dir; eğitim
standardı 1EdTech CASE'te de içerik, kazanımın kalıcı kimliğini saklar, çerçeveyi yayımlayan sunucu verir.

- **Uçlar (servis anahtarı, ağ geçidinden geçmez):**
  - `POST /internal/curriculum/v1/resolve` `{ids}` → her düğümün türü (ders, ünite, konu, kazanım), kodu, adı, yolu,
    aktifliği, sınıfı ve sınavı. En çok 500 kimlik.
  - `POST /internal/curriculum/v1/placements/check` `{lessonId, unitId, topicId, outcomeIds}` → yerin ağaca uyup
    uymadığı. Kurallar burada, tek yerde: ünite dersin, konu ünitenin ve dersin; her kazanımın konuya, üstündeki ya da
    altındaki bir konuya onaylı bağlantısı olmalı (konu yoksa dersin bir konusuna); alt kazanım üst kazanımının
    bağlantısına dayanabilir. Yanlış yer `blocking: true`; pasif ya da arşivlenmiş düğüm `blocking: false`.
- **İçerik servisi (ADR-002):** soruda yalnız kimlikler ve kazanım rolü durur. Kaydederken yer denetlenir; incelemeye
  gönderirken pasif düğüm de engeller. Listelerde ve editörde adlar ve yollar o an `resolve` ile alınır; birkaç
  dakikalık bellek önbelleği yalnız hız içindir. curriculum-service kapalıyken soru metni kaydedilir, yer değişikliği
  ve incelemeye gönderme bekler (503).
- **Koçluk:** okuma kopyası geçici bir istisnadır; öğrenci planları katalog tablolarına veritabanı bağlarıyla bağlı
  olduğu için şimdilik kalır (kullanıcı kararı, 07.12.2026). Kaldırılması ayrıca konuşulacak; yazma zaten yalnız
  curriculum-service'te (4c).
