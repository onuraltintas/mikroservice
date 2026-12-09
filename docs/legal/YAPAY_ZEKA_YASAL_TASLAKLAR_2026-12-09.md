# Yapay zekâ işlemleri — yasal metin taslakları (ai-service, ADR-005)

Hazırlama tarihi: 9 Aralık 2026. Durum: **inceleme taslağı, yayımlanmamıştır.** Hukuk görüşü değildir; işletmenin hukuk
ekibi inceleyip düzeltecektir. Yayın, hukuk onayından sonra önceki metinlerdeki gibi sürüm numaralı, md5 korumalı bir
yayın betiğiyle yapılır. Mevcut yayımlanmış metinler bu dosyayla değiştirilmemiştir.

Hukuk ekibinin yorum yazacağı kopya (Claude Docs): https://claude.ai/artifact/GaukE4CDLCorYxysk9yzvD

İlgili: Öğrenme modülü yasal taslakları (Claude Docs, 09.12.2026) — oradaki "KVKK tablosu" ve "kurum veri işleme eki"
ile bu dosyadaki yapay zekâ bölümleri tek metinde birleştirilmelidir.

Köşeli parantezli yerler yayın öncesi doldurulur.

## Sistemin gerçek davranışı (metinler bununla uyumlu olmalı)

- Yapay zekâ işlemlerinin hepsi tek bir iç servisten (ai-service) geçer. İki tür model kullanılır:
  - **İşletmenin kendi sunucusundaki modeller** (Türkiye'de, işletmeye ait GPU sunucusu). Üretim sunucusu (Litvanya)
    ile şifreli tünel üzerinden haberleşir.
  - **Bulut sağlayıcıları:** Anthropic (Claude), Google (Gemini), OpenAI (ChatGPT). Sunucuları yurt dışındadır.
- Veri sınıfları:
  - D0 — kişisel veri yok (soru, metin, müfredat üretimi). Her iki türe de gidebilir.
  - D1 — takma kimlikli öğrenme verisi (örneğin bir konudaki başarı oranı). Yerelde; buluta yalnız maskelenerek ve
    yönetici onayıyla.
  - D2 — öğrencinin kendi yazdığı metin (sohbet mesajı, açık uçlu cevap) ve gönderdiği görsel. Kurumun seçimine göre
    yerelde ya da maskelenerek bulutta. Görseller yalnız yerelde. Hukuki altyapı tamamlanana kadar D2 buluta gitmez.
  - D3 — özel nitelikli kişisel veri. Hiçbir modele gönderilmez.
- Maskeleme: ad, soyad, telefon, e-posta, T.C. kimlik numarası, okul adı gibi tanımlayıcılar buluta gitmeden takma
  etiketle değiştirilir, yanıt dönünce geri konur.
- Kim görür: platform yöneticisi konuşmaları tam; içerik editörleri maskeli (öğrenci adı ve kurum olmadan) görür.
  Öğretmen, veli ve kurum yöneticisi görmez. Her görüntüleme kaydedilir.
- Moderasyon: öğrenci mesajları işletmenin kendi sunucusundaki modelle zararlı içerik bakımından denetlenir; uyarı
  yöneticiye ve editöre gider.
- Saklama: ham konuşma en fazla 90 gün; moderasyon uyarısı alan konuşma en fazla 1 yıl; ölçüm setine alınan örnek
  anonimleştirilerek süresiz; token, maliyet ve sağlayıcı kaydı 2 yıl, kişi bilgisi olmadan. Hesap silindiğinde ham
  konuşmalar hemen silinir. Yönetici incelemesi gereken durumlarda süre, gerekçesi kaydedilerek haftalık olarak
  uzatılabilir; hesap silme ve silme talepleri uzatmaya tabi değildir.
- Bulut sağlayıcılarıyla kurumsal koşullar: girdilerin model eğitiminde kullanılmaması ve saklamanın en aza indirilmesi
  [her sağlayıcı için sözleşme ve ayar doğrulanacak].

## 1. KVKK aydınlatma metnine eklenecek bölüm (slug: `kvkk`, yeni başlık)

### Yapay zekâ destekli işlemler

ONAL, Eduİvme ve bağlı ürünlerde bazı işlemleri yapay zekâ modelleriyle yürütür: öğretim içeriği (soru, metin,
etkinlik) taslağı hazırlama, içeriklerin doğruluğunu denetleme ve — ilgili ürün açıldığında — öğrencinin çalışırken
sorduğu sorulara yanıt verme ile öğrencinin yazdığı açık uçlu cevaplara geri bildirim üretme.

**İşlenen veriler.** İçerik hazırlamada kişisel veri işlenmez. Öğrenci etkileşimlerinde öğrencinin yazdığı mesaj ve
cevaplar, çalıştığı konu ve ilgili öğrenme bilgileri işlenir. Öğrencinin adı, iletişim bilgileri ve kimlik numarası
modele gönderilmez; mesajda yer alan bu tür bilgiler gönderimden önce maskelenir. Sağlık, din ve diğer özel nitelikli
kişisel veriler yapay zekâ modellerine gönderilmez; öğrencinin bu tür bilgileri yazmaması istenir.

**Amaç ve hukuki sebep.** Eğitim hizmetinin sunulması ve kişiselleştirilmesi (sözleşmenin kurulması veya ifası,
m.5/2-c), hizmet kalitesinin ve güvenliğinin sağlanması ile zararlı içeriğin önlenmesi (meşru menfaat, m.5/2-f).
[HUKUK: reşit olmayan öğrenciler için işleme şartı ve veli onayı ihtiyacı değerlendirilecek.]

**Nerede işlenir, kime aktarılır.** Veriler öncelikle ONAL'ın Türkiye'deki kendi sunucusunda çalışan modellerle işlenir.
Kurumun tercihine ve hizmetin gereğine göre, maskelenmiş öğrenci metinleri yurt dışındaki yapay zekâ hizmet
sağlayıcılarına (Anthropic PBC, Google LLC, OpenAI [unvan]) veri işleyen sıfatıyla aktarılabilir. Bu aktarımlar
6698 sayılı Kanun'un 9. maddesine uygun güvencelere (Kurul'un yayımladığı standart sözleşme) dayanır ve standart
sözleşmeler imzadan itibaren beş iş günü içinde Kurum'a bildirilir. Güncel alt işleyen listesi [adres]'tedir.

**Saklama.** Ham konuşma kayıtları en fazla 90 gün, zararlı içerik uyarısı alan konuşmalar en fazla 1 yıl saklanır;
inceleme gerektiren durumlarda süre, gerekçesi kayıt altına alınarak uzatılabilir. Kalite ölçümü için seçilen örnekler
kişiyle bağı kopacak biçimde anonimleştirilerek saklanır. Hesabınızı sildiğinizde konuşma kayıtları derhal silinir.

**Kimler erişir.** Konuşma kayıtlarına yalnız platform yöneticisi ve içerik editörleri (ad ve kurum bilgisi olmadan)
erişir; her erişim kayıt altına alınır. Öğretmen, veli ve kurum yöneticisi konuşma içeriğini görmez.

**Otomatik karar.** Yapay zekânın ürettiği geri bildirimler öğrenciye yardımcı olmak içindir; not, sınıf geçme veya
benzeri hukuki sonuç doğuran kararlar yalnız yapay zekâ çıktısına dayanılarak verilmez. [HUKUK: m.11/1-g itiraz hakkı
cümlesi.]

## 2. Gizlilik politikasına kısa ek (slug: `privacy`)

> Bazı özelliklerde yapay zekâ modelleri kullanılır. Öğrencinin adı ve iletişim bilgileri modellere gönderilmez; işlem
> öncelikle Türkiye'deki kendi sunucumuzda yapılır, kurumun tercihine göre maskelenmiş metinler yurt dışındaki yapay
> zekâ hizmet sağlayıcılarına aktarılabilir. Ayrıntılar KVKK aydınlatma metninin "Yapay zekâ destekli işlemler"
> bölümündedir.

## 3. Veli / öğrenci onay metni (yalnız hukuk ekibi gerekli görürse)

> [Öğrencinin adı]'nın Eduİvme'de yapay zekâ destekli çalışma arkadaşını kullanmasına izin veriyorum. Öğrencinin
> yazdığı mesajların, adı ve iletişim bilgileri çıkarılarak, ONAL'ın kendi sunucusunda ve gerekirse yurt dışındaki yapay
> zekâ hizmet sağlayıcılarında işleneceğini; kayıtların en fazla 90 gün saklanacağını; bu izni dilediğim zaman hesap
> ayarlarından geri alabileceğimi biliyorum.
>
> [ ] Yurt dışındaki hizmet sağlayıcılarına aktarıma da izin veriyorum. (İşaretlenmezse yalnız Türkiye'deki sunucu kullanılır.)

Teknik not: onay alınırsa kayıt (metin sürümü, tarih, onaylayan veli) Identity'de saklanır ve ai-service D2 isteğinde
"API" yolunu yalnız onay varsa açar.

## 4. Kurum sözleşmesine ek: yapay zekâ ve veri işleme eki

1. **Kapsam.** Bu ek, kurumun öğrencilerinin Eduİvme'deki yapay zekâ destekli özellikleri kullanmasına ilişkin veri
   işleme koşullarını düzenler.
2. **Roller.** [HUKUK: kurumun öğrencileri bakımından ONAL'ın veri işleyen mi, ayrı veri sorumlusu mu olduğu.]
3. **Kurum ayarı.** Kurumun öğrencilerine ait metinlerin yalnız ONAL'ın Türkiye'deki sunucusunda mı, yoksa maskelenerek
   yurt dışındaki yapay zekâ hizmet sağlayıcılarında da mı işleneceği kurumun yazılı tercihine göre belirlenir.
   Varsayılan: yalnız Türkiye'deki sunucu. Ayarı ONAL uygular; kurum yöneticisi güncel ayarı personel portalında görür.
4. **Alt işleyenler.** Güncel liste [adres]'tedir. Yeni bir alt işleyen eklenmeden en az [30] gün önce kuruma
   bildirilir; kurum itiraz ederse ayar "yalnız Türkiye'deki sunucu" olarak kalır.
5. **Erişim.** Konuşma içeriğine kurum personeli erişmez; ONAL'da yalnız yetkili yönetici ve içerik editörleri (ad ve
   kurum bilgisi olmadan) erişir; erişimler kaydedilir.
6. **Saklama ve silme.** Genel KVKK metnindeki süreler uygulanır. Sözleşme sona erdiğinde kurumun öğrencilerine ait
   konuşma kayıtları [30] gün içinde silinir.
7. **Güvenlik.** Şifreli iletim, maskeleme, erişim kaydı, yetki ayrımı, zararlı içerik denetimi.
8. **İhlal bildirimi.** ONAL, öğrenci verilerini etkileyen bir ihlali öğrendiğinde kuruma [72 saat] içinde bildirir.

## 5. Alt işleyen listesi sayfası (yeni slug: `subprocessors`)

| Hizmet sağlayıcı | Hizmet | İşleme yeri | Ne gönderilir | Güvence |
| --- | --- | --- | --- | --- |
| ONAL GPU sunucusu (kendi) | Yapay zekâ modelleri, moderasyon | Türkiye | Öğrenci metinleri (maskesiz), içerik | — |
| Anthropic PBC | Claude yapay zekâ modelleri | [ABD / bölge] | İçerik taslakları; kurum ayarı açıksa maskelenmiş öğrenci metinleri | Standart sözleşme (bildirim tarihi: [ ]) |
| Google LLC | Gemini yapay zekâ modelleri | [ ] | Aynı | Standart sözleşme ([ ]) |
| OpenAI [unvan] | ChatGPT (OpenAI) yapay zekâ modelleri | [ ] | Aynı | Standart sözleşme ([ ]) |
| [Hostinger] | Üretim sunucusu | Litvanya | Platform verileri | [işletmenin mevcut güvencesi] |

Son güncelleme: [tarih]. Değişiklikler bu sayfada ve kurumlara bildirimle duyurulur.

## 6. Standart Sözleşme 2 (veri sorumlusundan veri işleyene) — ek bilgileri

Kurul'un yayımladığı standart sözleşme metnine ekleme, çıkarma veya değişiklik yapılmaz; yalnız seçimlik maddeler ve
ekler doldurulur. Her sağlayıcı için ayrı sözleşme; imzadan sonra beş iş günü içinde Kurum'a bildirim (Standart
Sözleşme Bildirim Modülü veya KEP).

| Alan | Anthropic | Google | OpenAI |
| --- | --- | --- | --- |
| Veri aktaran (veri sorumlusu) | ONAL YAZILIM OTOMASYON EĞİTİM DANIŞMANLIK SAN. TİC. LTD. ŞTİ. | aynı | aynı |
| Veri alıcı (veri işleyen) | Anthropic PBC [adres] | Google LLC [adres] / [Google Cloud EMEA] | OpenAI [unvan, adres] |
| İlgili kişi grupları | Öğrenciler (reşit olmayanlar dahil) | aynı | aynı |
| Veri kategorileri | Maskelenmiş serbest metin (mesaj, açık uçlu cevap); çalışılan konu; takma kimlik | aynı | aynı |
| Özel nitelikli veri | Yok (gönderilmez; giriş denetimiyle engellenir) | aynı | aynı |
| Amaç | Öğrenciye eğitim amaçlı yanıt ve geri bildirim üretilmesi | aynı | aynı |
| Aktarımın hukuki sebebi | m.5/2-c, m.5/2-f [HUKUK] | aynı | aynı |
| Sıklık | Sürekli (kurum ayarı açıkken) | aynı | aynı |
| Saklama (alıcıda) | [sağlayıcının kurumsal koşulu: saklamama / en fazla N gün] | [ ] | [ ] |
| Sonraki aktarım | [sağlayıcının alt işleyenleri] | [ ] | [ ] |
| Teknik ve idari tedbirler | TLS, maskeleme, erişim kaydı, eğitimde kullanmama koşulu, yetki ayrımı | aynı | aynı |
| VERBİS | [kayıt bilgisi] | | |

## 7. Hukuk ekibine sorular

1. Reşit olmayan öğrencilerin serbest metinlerinin yapay zekâ ile işlenmesinde işleme şartı (m.5/2-c ve m.5/2-f)
   yeterli mi, yoksa veli açık rızası (3. bölüm) gerekir mi? 13 yaş altı için ayrıca?
2. Maskelenmiş metin hâlâ kişisel veri sayılır mı? Sayılırsa yurt dışı aktarım için standart sözleşme yeterli mi?
3. Sağlayıcılarla (Anthropic, Google, OpenAI) hangi sözleşme ilişkisi kurulmalı: Kurul standart sözleşmesi 2, sağlayıcının
   kendi veri işleme eki (DPA) ya da ikisi birden? Sağlayıcı Kurul metnini imzalamazsa yol nedir?
4. Kurum öğrencileri bakımından ONAL'ın rolü: veri işleyen mi, ayrı veri sorumlusu mu?
5. Saklama süresinin "gerekçesi kaydedilerek" haftalık uzatılması ve yöneticinin silmeyi kapatabilmesi, aydınlatma
   metnindeki "en fazla 90 gün" ifadesiyle nasıl uyumlu yazılmalı?
6. İçerik editörlerinin maskeli konuşmaları görmesi için ayrıca bilgilendirme ya da gizlilik taahhüdü gerekir mi?
7. Yapay zekânın ürettiği geri bildirim için m.11/1-g (otomatik analizle aleyhe sonuç) bakımından ek cümle gerekir mi?
8. Litvanya'daki üretim sunucusundan Türkiye'deki GPU sunucusuna giden öğrenci verisi için ayrı bir değerlendirme
   gerekir mi (veri zaten yurt dışında barındırılıyor)?
9. Alt işleyen değişikliğinde kurumlara bildirim süresi (önerilen 30 gün) uygun mu?
10. Moderasyon uyarısında (örneğin kendine zarar verme riski) yöneticinin veliyi veya yetkiliyi bilgilendirmesi gerekir
    mi; gerekirse metne ne yazılmalı?
