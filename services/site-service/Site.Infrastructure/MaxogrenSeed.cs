namespace Site.Infrastructure;

/// <summary>
/// maxogren.eduivme.com's first content (11.12.2026 design): the anonymous home page of the student app. Written once,
/// when the site has no entries; after that the admin edits it in "Web siteleri › maxöğren sitesi".
/// </summary>
public static class MaxogrenSeed
{
    public static IEnumerable<SiteEntry> Entries()
    {
        yield return new SiteEntry
        {
            Kind = SiteKinds.Site, Slug = "site", Title = "maxöğren", Subtitle = "bir eduivme markası",
            Body = "Konu anlatımı, etkinlik ve testlerle adım adım çalışma; öğretmeninin ödevleri ve eksik kazanımların tek yerde.",
            SeoTitle = "maxöğren: konu anlatımı, etkinlik ve testlerle çalış",
            SeoDescription = "LGS, YKS ve okul dersleri için konu anlatımı, etkileşimli etkinlik, alıştırma ve konu testleri. Öğretmeninin ödevleri ve eksik kazanımların tek ekranda."
        };
        yield return new SiteEntry
        {
            Kind = SiteKinds.Hero, Slug = "hero", Title = "Her konu, adım adım.", Subtitle = "Ortaokul, lise ve sınav hazırlığı",
            Body = "Anlatımı izle, etkinlikle dene, alıştırmayla pekiştir, konu testiyle ölç. Neyi eksik bıraktığını maxöğren sana söyler.",
            LinkLabel = "Hesabını aç", LinkUrl = "/kayit",
            SecondaryLinkLabel = "Giriş yap", SecondaryLinkUrl = "/giris"
        };

        yield return Section("features", "Çalışmanın her adımı bir arada", "Ayrı kitaplara, tablolara ve uygulamalara gerek kalmadan.", 10);
        yield return Section("steps", "Bir konu nasıl çalışılır", "Her konu aynı dört adımla ilerler; nerede kaldığını sen unutsan da maxöğren unutmaz.", 20);
        yield return Section("audiences", "Kimler için", string.Empty, 30);
        yield return Section("faq", "Sık sorulanlar", string.Empty, 40);
        yield return new SiteEntry
        {
            Kind = SiteKinds.Section, Slug = "cta", Title = "İlk konun seni bekliyor", SortOrder = 50,
            Body = "Hesabını birkaç dakikada aç. maxkoç ya da Master Hızlı Okuma hesabın varsa aynı e-postayla katıl.",
            LinkLabel = "Hesabını aç", LinkUrl = "/kayit"
        };

        yield return Feature("Konu anlatımı", "Kısa videolar ve ders sayfaları. Kaldığın saniyeden devam eder, istediğin yere not düşersin.", "book", 10);
        yield return Feature("Etkileşimli etkinlikler", "Sürükle, eşleştir, dene: konuyu okumakla kalmayıp elinle kurarsın.", "bolt", 20);
        yield return Feature("Alıştırma ve konu testi", "Çözümler hemen görünür; konu testinin sonucu hangi kazanımda eksik olduğunu gösterir.", "check", 30);
        yield return Feature("Öğretmeninin ödevleri", "Sınıf koduyla katıl; ödevler, son günleri ve ilerlemen tek listede.", "assignment", 40);
        yield return Feature("Eksik kazanımlar", "Yanlışların kazanım kazanım toplanır; ana sayfan önce onları önerir.", "target", 50);
        yield return Feature("Raporlar", "Çalışma süren, bitirdiğin konular ve test ortalaman; velin de senin izin verdiğin kadarını görür.", "chart", 60);

        yield return Step("Anlatım", "Konunun videosunu ya da ders sayfasını çalış.", 10);
        yield return Step("Etkinlik", "Öğrendiğini etkileşimli bir etkinlikte dene.", 20);
        yield return Step("Alıştırma", "Soruları çöz, çözümlerden hemen öğren.", 30);
        yield return Step("Konu testi", "Konuyu ölç; eksik kazanımların listene eklensin.", 40);

        yield return Audience("Öğrenci", "Ödevlerin, yarım kalan konuların ve eksiklerin tek ekranda; sıradaki adımı maxöğren söyler.", "Hesabını aç", "/kayit", "school", 10);
        yield return Audience("Veli", "Çocuğunun çalışmasını, onun izin verdiği kadarıyla veli panelinden izle.", "Veli girişi", "https://veli.maxkoc.com", "users", 20);
        yield return Audience("Öğretmen", "Sınıf açın, kodu paylaşın, ödev verin; kim neyi bitirdi, hangi kazanımda eksik görün.", "Öğretmen girişi", "https://ogretmen.eduivme.com", "person", 30);

        yield return Faq("maxöğren nedir?",
            "maxöğren, konu anlatımı, etkinlik, alıştırma ve konu testlerini bir arada sunan bir çalışma platformudur. eduivme'nin maxkoç, Master Hızlı Okuma ve maxkampüs ile kardeş ürünüdür.", 10);
        yield return Faq("maxkoç ya da Master Hızlı Okuma hesabım var; yeniden kayıt olmam gerekir mi?",
            "Hayır. Kayıt sayfasında aynı e-postayı ve o hesabın şifresini yazman yeterli; maxöğren hesabına eklenir.", 20);
        yield return Faq("Öğretmenimin sınıfına nasıl katılırım?",
            "Öğretmeninin verdiği sınıf kodunu Ödevlerim sayfasına yaz. Sınıfa katılınca ödevler listende görünür.", 30);
        yield return Faq("Velim neyi görür?",
            "Velin yalnız senin izin verdiğin bilgileri görür. Profilim ve Velim sayfalarından bu izni istediğin zaman değiştirebilirsin.", 40);
        yield return Faq("Kişisel verilerim nasıl korunuyor?",
            "Kişisel verilerin hangi amaçla ve nasıl işlendiği KVKK aydınlatma metninde ve gizlilik politikasında anlatılır.", 50);

        yield return Menu("header", "Özellikler", "/#ozellikler", 10);
        yield return Menu("header", "Nasıl çalışılır", "/#adimlar", 20);
        yield return Menu("header", "Sık sorulanlar", "/#sss", 30);
        yield return Menu("footer", "KVKK aydınlatma metni", "/yasal/kvkk", 10);
        yield return Menu("footer", "Gizlilik politikası", "/yasal/privacy", 20);
        yield return Menu("footer", "Kullanım koşulları", "/yasal/learning-terms", 30);
        yield return Menu("footer", "eduivme.com", "https://eduivme.com", 40);
    }

    private static SiteEntry Section(string slug, string title, string lead, int order) =>
        new() { Kind = SiteKinds.Section, Slug = slug, Title = title, Body = lead, SortOrder = order };

    private static SiteEntry Feature(string title, string text, string icon, int order) =>
        new() { Kind = SiteKinds.Feature, Title = title, Body = text, Icon = icon, SortOrder = order };

    private static SiteEntry Step(string title, string text, int order) =>
        new() { Kind = SiteKinds.Step, Title = title, Body = text, SortOrder = order };

    private static SiteEntry Audience(string title, string text, string label, string url, string icon, int order) =>
        new() { Kind = SiteKinds.Audience, Title = title, Body = text, LinkLabel = label, LinkUrl = url, Icon = icon, SortOrder = order };

    private static SiteEntry Faq(string question, string answer, int order) =>
        new() { Kind = SiteKinds.Faq, Title = question, Body = answer, SortOrder = order };

    private static SiteEntry Menu(string place, string label, string url, int order) =>
        new() { Kind = SiteKinds.Menu, Category = place, Title = label, LinkUrl = url, SortOrder = order };
}
