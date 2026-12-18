\set ON_ERROR_STOP on
-- User decision of 18.12.2026: the shared cookie policy says that the first cookie-banner choice is added to an anonymous
-- tally on our own server (site, first path segment, device type, referring site; no cookie, IP or identifier kept).
-- Only that sentence is added to the Google Analytics paragraph; everything else stays word for word.
-- Run on the identity database:  psql -v ON_ERROR_STOP=1 -v publish_day='<gün Ay yıl>' -f publish-consent-tally-20261218.sql
-- Safe to run twice. A page that differs from its published text (edited on the server) stops the script; nothing changes.
\if :{?publish_day}
\else
\set publish_day 'GG Ay YYYY'
\endif
BEGIN;
CREATE TEMP TABLE legal_fix(slug text PRIMARY KEY, title text NOT NULL, content text NOT NULL, previous_md5 text NOT NULL) ON COMMIT DROP;
INSERT INTO legal_fix VALUES
('cookies','Çerez ve tarayıcı depolama politikası',replace($legal$__YAYIN_GÜNÜ__ — ONAL hizmetleri

İşletmeci ONAL YAZILIM OTOMASYON EĞİTİM DANIŞMANLIK SAN. TİC. LTD. ŞTİ.; iletişim info@onalotomasyon.com. Kapsam eduivme.com, maxkoc.com, masterhizliokuma.com, maxkampus.com ve maxogren.com (şu an maxogren.eduivme.com) hizmetleridir.

Oturum yenilemek için eduplatform_refresh çerezi, Kurs Yönetimi oturumunda eduplatform_course_management_refresh çerezi kullanılır. Kalıcı oturum seçimine göre süresi verilen oturum son kullanma zamanına bağlıdır; kalıcı olmayan oturumda tarayıcı oturumu esas alınabilir. Çıkışta temizleme kodu vardır. Çerez HttpOnly, üretimde Secure ve SameSite=Strict ayarlarıyla oluşturulur.

Tarayıcı localStorage alanında theme/sp-theme görünüm, lang dil, user-settings uygulama tercihleri; currentUser sınırlı kullanıcı görünüm bilgileri, rememberedEmail isteğe bağlı e-posta hatırlama; eduplatform_staff_active_product ve staff.coaching.institution personel portalında son seçilen ürün ve kurum; coaching.diplomaGrade ile başlayan kayıtlar puan tahmini için girilen diploma notu; coaching.celebration.dismissed kapatılan kutlama bildirimleri; maxogren.goal maxöğren kaydında seçilen hedef (ilk girişte hesaba kaydedilip silinir) tutulabilir. localStorage kayıtlarının kendiliğinden sabit sona erme süresi yoktur; çıkış, ayar değişikliği veya tarayıcı verisi temizleme davranışı kayıt türüne göre farklıdır. Erişim tokeninin currentUser alanında saklandığı iddia edilmez.

Google giriş ve reCAPTCHA ilgili işlemlerde üçüncü taraf teknolojileri kullanır; g_state ve Google alan adlarına ait çerezler oluşabilir. Bunların bir bölümü kullanıcının önceden açık Google oturumundan gelebilir; süreler sağlayıcıya ve oturuma göre değişir ve tümü bu platformun oluşturduğu çerezler değildir. Sitelerin herkese açık tanıtım, blog, fiyat, iletişim, yasal metin, giriş ve kayıt sayfalarında ziyaretler Google Analytics 4 ile ölçülebilir; öğrenci, veli, öğretmen ve kurum panelleri ile davet, şifre yenileme ve ödeme bağlantıları ölçülmez. Analiz çerezleri (_ga ile başlayanlar) yalnız çerez bandında "Kabul et" seçildiğinde kullanılır, "Reddet" seçildiğinde yüklenmez; tercih her sitede ayrı olarak tarayıcıda eduivme.cookie-consent.v1 kaydında tutulur ve onay geri alındığında bu çerezler silinir. Ölçüm her site için ayrı tutulur; açılan sayfanın adresi (sorgu kısmı olmadan) ve başlığı, gelinen site, kampanya etiketleri (utm), cihaz ve tarayıcı türü ile yaklaşık konum gönderilir. Google Analytics 4 IP adresini saklamaz; Google sinyalleri ve reklam kişiselleştirmesi kapalıdır, reklam çerezi kullanılmaz. Ölçüm verileri Google Analytics'te 14 ay saklanır; _ga çerezlerinin süresi Google tarafından belirlenir ve en çok 2 yıldır. eduivme.com ve maxkoc.com'da onay verildiğinde, gelinen bağlantıdaki kampanya etiketleri (utm) sekme kapanana kadar tarayıcının sessionStorage alanında eduivme.utm.v1 kaydında tutulur. Çerez bandında yapılan ilk seçim (kabul ya da ret), Google'a gönderilmeden kendi sunucumuzda kimliksiz bir sayaca eklenir: yalnız sitenin adı, sayfa adresinin ilk bölümü, cihaz türü (telefon, tablet, bilgisayar) ve gelinen sitenin adı sayılır. Bu sayım çerez kullanmaz; IP adresi, tarayıcı kimliği veya kişiyi tanıtan başka bir bilgi bu sayım için saklanmaz.

Bu belge bütün izleme faaliyetlerine genel onay değildir; zorunlu olmayan araçlar için tercih ayrıca sorulur. Çerez/depolamayı tarayıcı ayarlarından temizleyebilir veya sınırlayabilirsiniz; oturum ve bazı işlevler etkilenebilir. Google Analytics, Google ve Hostinger nedeniyle yurt dışına aktarım için ortak gizlilik ve KVKK açıklamaları geçerlidir.$legal$, '__YAYIN_GÜNÜ__', :'publish_day'),'5a46c915c617e8af0fdf62cbc7ac2b58');
DO $$
DECLARE problems text;
BEGIN
 IF EXISTS (SELECT 1 FROM legal_fix WHERE content !~ '^[0-9]{1,2} (Ocak|Şubat|Mart|Nisan|Mayıs|Haziran|Temmuz|Ağustos|Eylül|Ekim|Kasım|Aralık) 20[0-9]{2} — ') THEN
   RAISE EXCEPTION 'Set publish_day to the publish day (psql -v publish_day=''16 Kasım 2026''). Nothing changed.';
 END IF;
 IF (SELECT count(*) FROM identity."users" WHERE "Email"='admin@eduivme.com') <> 1 THEN
   RAISE EXCEPTION 'Expected existing admin actor not found';
 END IF;
 -- Below the date line, each page must be the text published on 18.12.2026 (scope update) or already the new one (a rerun).
 SELECT string_agg(c.slug, ', ' ORDER BY c.slug) INTO problems FROM legal_fix c
 WHERE NOT EXISTS (SELECT 1 FROM identity."PlatformLegalPages" p WHERE p."Slug"=c.slug AND p."ArchivedAt" IS NULL AND p."IsPublished"
     AND (md5(substr(p."Content", strpos(p."Content", E'\n')+1))=c.previous_md5
       OR substr(p."Content", strpos(p."Content", E'\n')+1)=substr(c.content, strpos(c.content, E'\n')+1)));
 IF problems IS NOT NULL THEN
   RAISE EXCEPTION 'These pages differ from the published texts (missing, archived, unpublished or edited on the server): %. Merge the edit by hand. Nothing changed.', problems;
 END IF;
END $$;

INSERT INTO identity."PlatformLegalPageRevisions" ("Id","PageId","Slug","Title","Content","IsPublished","IsArchived","Version","CreatedBy","CreatedAt")
SELECT gen_random_uuid(), p."Id",p."Slug",p."Title",p."Content",p."IsPublished",false,p."Version",coalesce(p."UpdatedBy",p."CreatedBy"),coalesce(p."UpdatedAt",p."CreatedAt")
FROM identity."PlatformLegalPages" p JOIN legal_fix c ON c.slug=p."Slug"
WHERE md5(substr(p."Content", strpos(p."Content", E'\n')+1))=c.previous_md5;

UPDATE identity."PlatformLegalPages" p SET "Title"=c.title, "Content"=c.content, "Version"=p."Version"+1,
 "UpdatedBy"=(SELECT "Id" FROM identity."users" WHERE "Email"='admin@eduivme.com'), "UpdatedAt"=now()
FROM legal_fix c
WHERE c.slug=p."Slug" AND md5(substr(p."Content", strpos(p."Content", E'\n')+1))=c.previous_md5;

SELECT "Slug","Version","IsPublished","Title",left("Content",30) AS first_line,length("Content") AS chars FROM identity."PlatformLegalPages"
WHERE "Slug" IN (SELECT slug FROM legal_fix) ORDER BY "Slug";
COMMIT;
