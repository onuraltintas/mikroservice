# ADR-002: Öğrenme içeriği için ayrı içerik servisi (content-service)

**Durum:** Kabul edildi, 7 Aralık 2026

Ayrıntılı araştırma ve tasarım: "İçerik Servisi (content-service) — Araştırma ve Tasarım Planı"
(Claude Docs, proje belgesi `content-service-plan.md`).

## Bağlam

Platform ileride öğrenciye test ve deneme çözümü, beceri temelli ve açık uçlu soru, ders videosu,
podcast, PDF, ders sayfası, H5P, HTML/JavaScript etkinlik ve oyun sunacak. Bugün öğrenme içeriği
dağınık: Hızlı Okuma metinleri ve soruları speed-reading veritabanında, `content-packs` ile doğrudan
SQL olarak yükleniyor; Koçluk'ta soru bankası yok. Kalite kuralları, kopya tespiti, inceleme ve yedek
her yerde ayrı ayrı çözülüyor.

## Karar

1. Yeni `content-service` bütün öğrenme içeriğinin **yazıldığı, incelendiği, sürümlendiği ve
   yayımlandığı** tek kaynaktır. Öğrencinin içerikle karşılaşması (atama, çözüm, puanlama, ilerleme,
   xAPI) bu servisin işi değildir; ileride kurulacak `learning-service`'in işidir.
2. Ürün kuralları kendi servisinde kalır: Hızlı Okuma egzersiz tanımı, kelime aralığı, hız ve seviye
   speed-reading'de; tanıtım siteleri site-service'te; ödev ekleri coaching'de.
3. Yayımlanan sürüm değişmez. Testler ve denemeler içeriğe `contentId@version` ile bağlanır.
4. İç model QTI 3 etkileşim adlarıyla kurulur; QTI içe/dışa aktarma sonraki aşamadadır.
5. Her yayımlanan içerik en az bir kazanıma ya da konuya bağlanır. Kazanım ağacı `curriculum-service`'te
   tutulur (ADR-003); content-service onun olaylarıyla bir okuma kopyası tutar.
6. İkili dosyalar veritabanında değil nesne deposundadır (MinIO, S3 uyumlu; SHA-256 ile içerik adresli).
   Başlangıçta tek sunucuda ayrı bir diskte; CDN'e geçiş yalnız ayar değişikliğidir.
7. H5P ve HTML5 paketleri ayrı bir alan adından sandbox iframe ile oynatılır; cevap anahtarı istemciye
   gitmez.
8. İçerik kütüphanelerde tutulur. Kütüphane sahibi platform (eduivme) ya da kurumdur; ilk sürümde
   yalnız platform kütüphaneleri açıktır.

## Servis bilgileri

| | |
| --- | --- |
| Dizin | `services/content-service` (`Content.Domain`, `Content.Application`, `Content.Infrastructure`, `Content.API`) |
| Veritabanı | kendi veritabanı, şema `content` |
| Yerel port | 5012 (veritabanı 5438) |
| Gateway | `/api/content/**`, `Content:Enabled` anahtarıyla açılır (isteğe bağlı ürün) |
| Yayın | Bütün aşamalar bitene kadar yalnız geliştirme overlay'iyle (`docker-compose.content.yml`) çalışır |

## Aşamalar

| Aşama | Kapsam |
| --- | --- |
| F0 | Servis iskeleti, kütüphaneler, içerik türleri ve yaşam döngüsü kuralları, gateway ve CI; curriculum-service taşıma planı (ADR-003) |
| F1 | İçerik, sürüm, inceleme, kazanım bağlama, görseller (MinIO), soru ve bağlam türleri, Excel içe aktarma, önizleme |
| F2 | Test formu, deneme şablonları, havuzdan test kurma, PDF çıktısı |
| F3 | Video (HLS), podcast, PDF, ders sayfası; content-worker |
| F4 | H5P, HTML5 paketleri, sandbox alan adı, şablon oyunlar, gömülü H5P editörü |
| F5 | learning-service entegrasyonu, madde istatistiği, Hızlı Okuma metinlerinin taşınması, yapay zekâ taslakları, QTI |

## Sonuçlar

- F0'da servis kişisel veri tutmaz; hesap silme akışına katılım, yazar kimlikleri geldiğinde (F1)
  eklenir.
- F0'da yetki `SystemAdmin` rolüdür. İçerik yazarı ve inceleyici izinleri F1'de Identity'ye eklenir.
- Servis canlıya bütün aşamalar bittiğinde tek yayında çıkar; o zamana kadar üretim compose'unda yoktur
  ve gateway onu yönlendirmez.

## F1 ilerleme: içerik rolleri ve inceleme (9 Aralık 2026)

- Yetkiler (`PlatformPermissions.Content`): `Permissions.Content.Author` (oluşturma, taslak, sınıflandırma, incelemeye
  gönderme, yeni taslak), `Permissions.Content.Review` (onaylama, gerekçeyle geri gönderme), `Permissions.Content.Publish`
  (yayımlama, emekliye ayırma). Sistem yöneticisinde hepsi vardır; kütüphane açmak yalnız sistem yöneticisinindir. Panelde
  rol yönetiminden "İçerik yazarı / inceleyici / yayımcı" rolleri bu yetkilerle kurulur. `GET /api/content/v1/me` kişinin
  yetkilerini verir.
- Sürüm, son düzenleyeni, gönderen ve inceleyeni, tarihleri ve inceleme notunu saklar. Sürümü yazan, son düzenleyen ya
  da incelemeye gönderen kişi onu onaylayamaz (`Content.SelfReview`); tek kişilik ekip `Content:Review:AllowSelfApproval`
  ile buna izin verebilir. Geri gönderme gerekçe ister (5–2000 karakter).
- 11.12.2026: aynı izin panelden de verilir. Sistem yöneticisi İçerik Stüdyosu'nda "İnceleme kuralı" anahtarıyla dört göz
  kuralını açar ya da kapatır (`content.studio_settings`, `GET/PUT /api/content/v1/settings`). Sunucu ayarı açıksa panel
  onu kapatamaz. Onayı kimin verdiği her durumda kaydedilir.

## F1 ilerleme: dosyalar (9 Aralık 2026)

- `POST /api/content/v1/assets` (yazar): türü dosyanın ilk baytlarından belirlenir (PNG, JPEG, GIF, WebP, MP3, PDF; SVG
  reddedilir), sınırlar görsel 10 MB, ses 200 MB, PDF 50 MB. Bayt nesne deposunda SHA-256 adıyla durur
  (`ab/abcdef…`); aynı dosya bir kütüphanede bir kez saklanır. Varlık değişmez; düzeltilmiş görsel yeni varlıktır.
- `GET /assets`, `/assets/{id}`, `/assets/{id}/file` (stüdyo): dosya `immutable`, `nosniff` ve korumalı
  (sandbox CSP) döner.
- Depo: üretimde MinIO (`Content:Assets:Provider=S3`, AWS imza sürüm 4, yol biçimi; kova ilk kullanımda açılır),
  geliştirmede overlay'deki `content-minio`, testlerde klasör. MinIO istemcisi CI'da gerçek MinIO kapsayıcısıyla sınanır.
- İncelemeye gönderirken gövdenin işaret ettiği her `assetId` aynı kütüphanede yüklü olmalıdır (`Content.AssetMissing`).

## F1 ilerleme: Excel içe aktarma ve önizleme (9 Aralık 2026)

- `GET /imports/questions/template` örnek .xlsx verir. Sütunlar: Başlık, Tür (Çoktan seçmeli, Çoklu seçim, Doğru-Yanlış,
  Kısa yanıt), Soru, A–E, Doğru yanıt, Çözüm, Kazanım kodu, Zorluk, Bilişsel düzey, Amaç.
- Müfredattaki yer (ders, ünite, konu, sınıf, sınavlar) dosyanın tamamı için bir kez seçilir. Kazanım satırda koduyla
  yazılır ve dersin kazanımları arasında aranır (müfredat servisinin ders paketi).
- `POST /imports/questions/preview` her satırı editörle aynı gövde kurallarıyla denetler; `POST /imports/questions`
  önizlemenin parmak iziyle hepsini ya da hiçbirini taslak olarak açar (en çok 300 satır, 5 MB). Metin düz yazıdır;
  formül, görsel ve diğer yanıt türleri editörde eklenir.
- `GET /items/{id}/preview` sürümü öğrencinin göreceği hâliyle verir: her bölümün yanıt alanları (`correct`, `accepted`,
  `answer`, …) ve çözüm çıkarılır (ADR-002 kural 7). `withAnswers=true` yazara yanıtlarla gösterir.


## F2 notları (09.12.2026)

- **Test gövdesi `assessment/1`** (`AssessmentForm`): tür (test, deneme), isteğe bağlı şablon, yönerge, süre, ayarlar (yanlış cezası,
  soru/şık karıştırma, sonuç gösterimi) ve bölümler; her bölümde soru başvuruları `contentId@versionNo`. Aynı soru bir testte iki kez
  olamaz; en çok 20 bölüm, 300 soru. Test incelemeye ancak her başvuru yayımlanmış ve emekli olmamış bir soru sürümüyse gider.
- **Şablonlar** (`/templates`): sınav, süre, yanlış cezası, bölüm başına ders ve soru sayısı. Ayar sayılır, sürümlenmez; yalnız içerik
  yöneticisi (SystemAdmin) yazar. Panelde LGS sözel/sayısal, TYT ve AYT için hazır dağılımlar var; dersler müfredattan seçilir.
- **Havuzdan test kurma** (`POST /assemblies/pick`): dersin (isteğe bağlı konu, kazanım, sınıf, zorluk dağılımı) yayımlanmış sorularından
  rastgele; aynı tohumla aynı seçim; testteki sorular tekrar seçilmez; eksik ve ortak metne bağlı sorular bildirilir.
- **PDF çıktısı**: `GET /items/{id}/booklet?withAnswers=` bir testi bütün sorularıyla (cevapsız ya da cevaplı) verir; panel A4 kitapçığı
  (kapak, bölümler, iki sütun, isteğe bağlı cevap anahtarı) tarayıcının yazdırma penceresiyle PDF'e çevirir. Formüller ekrandaki KaTeX
  çizimiyle basılır. Sunucu tarafında PDF üretimi gerekirse sonra eklenir.

## F3 notları (09.12.2026)

- **Yükleme türleri:** MP4 video (4 GB), M4A ses (200 MB), WebVTT altyazı (2 MB); tür dosyanın ilk baytlarından anlaşılır. Gateway'de
  `/api/content/v1/assets` için 4 GB kuralı var; `/api/content` yolları gateway zaman aşımından muaf (büyük yüklemeler).
- **content-worker:** içerik imajının `--worker` ile başlatılan hâli (Dockerfile `worker` aşaması, ffmpeg). Yüklenen her video için
  `media_jobs` satırı açılır; işçi işi satır kilidiyle (SKIP LOCKED) ve 3 saatlik kirayla alır, 360p/720p/1080p (kaynağı aşmadan)
  H.264 + AAC, 6 sn'lik HLS parçaları ve ana oynatma listesi üretip `hls/{asset}/` altına yazar. Üç başarısız denemeden sonra iş durur;
  yazar düzenleyiciden yeniden başlatabilir. Video ancak HLS'i hazırsa incelemeye gider (`Video.NotReady`).
- **Gövdeler:** `video/1` (dosya, kapak, altyazılar, bölümler, açıklama, döküm), `audio/1`, `document/1` (PDF), `lesson/1`
  (amaç; metin ve yayımlanmış içerik blokları, ders sayfası içinde ders sayfası yok).
- **Panel:** video düzenleyicisi hls.js ile oynatır (her istek oturum belirteciyle), işçinin durumunu 5 sn'de bir sorar; ses ve PDF
  önizlemesi; ders sayfası düzenleyicisi.
- Sonraya kalan: CDN, imzalı adresler ve öğrenci oynatıcısı (learning-service, F5), sunucu dışı asıl yedeği.

## F4 notları (09.12.2026)

- **Paketler:** ZIP (200 MB) yüklenince denetlenip `pkg/{asset}/` altına açılır: güvenli yollar, izinli dosya türleri (HTML, JS,
  CSS, görsel, ses, video, yazı tipi, WASM…), en çok 5000 dosya ve açılmış hâli 1 GB; bir giriş bile reddedilirse paket hiç
  yazılmaz. Kökte `h5p.json` (mainLibrary + content/content.json) varsa H5P, yoksa `index.html` ile HTML5 etkinliği.
- **Sandbox:** paketler yalnız ayrı alan adından (`Content:Sandbox:Host`, ör. sandbox.eduivme.com) `/api/content/sandbox/{token}/…`
  ile sunulur. Belirteç tek paket için HMAC imzalı ve süreli (varsayılan 2 saat). Yanıtlar `Content-Security-Policy: sandbox
  allow-scripts …; frame-ancestors <panel>` ile gelir; iframe `allow-same-origin` almaz, platform oturumuna erişemez.
- **H5P oynatıcı:** h5p-standalone (MIT) panelin `/vendor/h5p/` adresinden; sandbox her H5P paketi için oynatıcı sayfasını üretir.
- **Şablon oyunlar (`game/1`):** hafıza eşleştirme, bilgi kartları, kelime avı; paket ve sandbox gerekmez, platform oynatır.
- **Gömülü H5P editörü:** H5P'nin kendi editörü sunucu tarafında H5P kütüphane yönetimi ister (Node.js `@lumieducation/h5p-server`).
  Ayrı bir hizmet olarak sonraki adımda; o zamana kadar karar gereği Lumi ile üretilip yüklenir.

## F5 notları (09.12.2026)

- **learning-service ile sözleşme** (servis anahtarıyla, gateway dışından): `GET /internal/content/v1/items/{id}/versions/{n}` yalnız
  yayımlanmış ve emekli olmamış sürümü, cevap alanları olmadan verir; `POST /internal/content/v1/score` yanıtı sunucuda puanlar
  (anahtar istemciye hiç gitmez). Otomatik puanlanan türler: seçmeli, D/Y ve tablosu, kısa yanıt (Türkçe harf ayarıyla), sayısal
  (mutlak/yüzde tolerans), boşluklar, eşleştirme, sınıflandırma, sıralama, metinde/görselde işaretleme, görsel etiketleme, sayı doğrusu,
  grafik, kimya formülü (tür ve katsayı eşitliği). Açık uçlu, ses, dosya, çizimler ve tam eşleşmeyen eşdeğer ifade/molekül yanıtları
  "elle puanlanacak" döner.
- **Madde istatistiği** (`item_statistics`): sürüm başına yanıt sayısı, güçlük indeksi p, tam doğru, ortalama süre, şık dağılımı.
  Ayırt edicilik (nokta çift serili) öğrencinin toplam puanını gerektirdiği için learning-service kurulunca eklenecek.
- **QTI 3.0:** `GET /items/{id}/qti` bir soruyu IMS içerik paketi (imsmanifest.xml, item.xml, görseller) olarak verir; tek/çoklu
  seçim, D/Y, kısa yanıt, sayısal, sıralama ve eşleştirme dışa aktarılır. `POST /imports/qti` QTI 3.0 item ya da paketindeki seçmeli
  ve yazılı yanıtlı soruları seçilen yere taslak olarak alır; alınamayanlar nedeniyle listelenir. XML DTD ve dış varlıklar kapalı okunur.
- **Yapay zekâ taslakları:** `POST /ai/question-drafts` (yazar) Claude'a (Anthropic Messages API, `Content:Ai:ApiKey`, varsayılan
  **Güncelleme (ADR-005, 09.12.2026):** taslaklar artık ai-service üzerinden üretilir (`content.question-draft` kullanım alanı, ortak
  `IAiClient`); içerik servisinde sağlayıcı anahtarı, model adı ya da istem metni yoktur. `Content:Ai:*` ayarları kaldırıldı;
  `Services:AiService` tanımlı değilse taslaklar kapalıdır.
  model `claude-sonnet-5-5`) müfredat yerini ve kazanım adlarını verip JSON taslak ister; yanıt question/1'e çevrilip denetlenir,
  **kaydedilmez**. Yazar seçtiği taslağı "YZ taslağı:" başlığıyla normal taslak olarak oluşturur; inceleme aynen işler. Anahtar yoksa
  özellik kapalıdır (503 `Ai.NotConfigured`).
- **LTI 1.3:** kapsam dışında bırakıldı; öğrenci tarafı learning-service'te olacağı için araç sağlayıcılığı orada kurulmalı.
- **Hızlı Okuma metinleri:** `POST /imports/reading-texts` (içerik yöneticisi) metinleri ortak metin, anlama sorularını metne bağlı
  tek seçimli soru olarak **hizli-okuma** kütüphanesine yayımlanmış hâlde alır (`ContentItem.ImportPublished`: canlıda incelenmiş
  içerik, sürüm notunda kaynağı; müfredat yeri gerekmez). Köken kimlikleriyle tekrarlanabilir. Yük dosyası
  `content-packs/content-transfer/reading-texts/build.mjs` ile hazırlanır. speed-reading'in okuma ekranlarını içerik servisinden
  okuyacak biçimde değiştirmek ayrı bir geçiş adımıdır.
