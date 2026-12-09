from io import BytesIO

from PIL import Image

from app.guclendirme import (
    GORSEL_YERI,
    ModelBaglantisi,
    SayfaOnbellegi,
    ikinci_okuma_gerekli,
    karekod_mu,
    konumdan_yerlestir,
    sayfa_puani,
    gorsel_model_nedeni,
    hizli_sayfa,
    sayfa_ozetleri,
    benzer_harfleri_duzelt,
    formulleri_karsilastir,
    formulu_sadelestir,
    gorselleri_sec,
    kaynagi_hazirla,
    kelimeleri_duzelt,
    metin_farklari,
    sayfa_istemi,
    sayfa_kapsamasi,
    sayim_farklari,
    sayi_farklari,
    sekilleri_yerlestir,
    simge_farklari,
    simge_uyarisi,
    yaygin_kelimeler,
)

KAYNAK = (
    "Açısal momentum ise bir nokta etrafında dönen cisimler için kullanılan bir momentum türüdür.\n"
    "Rolle, çağdaşları olan Newton ve Leibnitz'in geliştirdikleri diferan-\nsiyel hesap kuramının karşıtlarındandır.\n"
    "θ kuvvet vektörünün yatay eksenle yaptığı açı, d kuvvetin dönme noktasına olan dik uzaklığıdır."
)


def test_kucuk_yazim_sapmasi_kaynaga_gore_duzeltilir_ve_kayda_gecer():
    model = "Açısal momentum ise bir nokta etrafında dönen cisimler için kullanılan bir momentüm türüdür."

    duzeltilmis, duzeltmeler, _ = kelimeleri_duzelt(model, KAYNAK)

    assert "bir momentum türüdür" in duzeltilmis
    assert duzeltmeler == [{"once": "momentüm", "sonra": "momentum"}]


def test_ozel_ad_ve_ek_farki_duzeltilir_buyuk_harf_korunur():
    model = "Rolle, çağdaşları olan Newton ve Leibniz'in geliştirdikleri diferansiyel hesap. Yatay eksene yaptığı açı."

    duzeltilmis, duzeltmeler, _ = kelimeleri_duzelt(model, KAYNAK)

    assert "Leibnitz'in geliştirdikleri" in duzeltilmis
    assert "yatay eksenle yaptığı" in duzeltilmis.lower()
    assert {d["sonra"] for d in duzeltmeler} == {"Leibnitz'in", "eksenle"}


def test_formulun_icine_ve_baglami_uymayan_kelimeye_dokunulmaz():
    # "momentüm" formülün içinde; "türüdir" kaynaktaki "türüdür"e benziyor ama komşuları farklı.
    model = "Burada $momentüm = m \\cdot v$ yazılır. Bambaşka türüdir cümlesi."

    duzeltilmis, duzeltmeler, _ = kelimeleri_duzelt(model, KAYNAK)

    assert duzeltilmis == model
    assert duzeltmeler == []


def test_satir_sonu_tiresi_birlestirilir():
    assert "diferansiyel hesap" in kaynagi_hazirla(KAYNAK)
    _, duzeltmeler, _ = kelimeleri_duzelt("geliştirdikleri diferansiyel hesap kuramının", KAYNAK)
    assert duzeltmeler == []


def test_atlanan_ve_eklenen_cumleler_isaretlenir():
    model = ("Açısal momentum ise bir nokta etrafında dönen cisimler için kullanılan bir momentum türüdür. "
             "Gezegenlerin yörüngeleri hakkında kaynakta bulunmayan uydurma uzun cümle eklenmiştir burada.")

    turler = [u["tur"] for u in metin_farklari(model, KAYNAK)]

    assert turler.count("eksik_metin") == 2
    assert turler.count("eklenen_metin") == 1


def test_ayni_metinde_fark_isaretlenmez_ve_kapsama_tamdir():
    uzun = " ".join([KAYNAK.replace("-\n", "").replace("\n", " ")] * 2)

    assert metin_farklari(uzun, uzun) == []
    assert sayfa_kapsamasi(uzun, uzun) == 1.0
    assert sayfa_kapsamasi("yalnızca başlık", uzun) < 0.2
    assert sayfa_kapsamasi("herhangi", "kısa kaynak") is None


def test_kaynakta_olmayan_sayi_isaretlenir_bicim_farki_isaretlenmez():
    kaynak = "Basınç 2 000 Pa, alan 0,5 m² ve sabit 1·10 14 olarak verilir. Yıl 1923."

    assert sayi_farklari("Basınç 2000 Pa, alan 0.5 ve $1 \\cdot 1 0 ^ { - 1 4 }$, yıl 1923.", kaynak) == []
    assert sayi_farklari("Basınç 2500 Pa ve yıl 1932.", kaynak)[0]["alinti"] == "1932, 2500"


def test_formul_yazim_farklari_ayni_sayilir():
    a = "\\frac { d } { d x } \\left ( f \\cdot g \\right ) ( x ) = f ^ { \\prime } ( x ) \\text { olur.}"
    b = "\\dfrac{d}{dx}(f \\cdot g)(x) = f'(x)"

    assert formulu_sadelestir(a, metinsiz=True) == formulu_sadelestir(b, metinsiz=True)
    assert formulu_sadelestir("x^{2} + H_{3}O^{+}") == formulu_sadelestir("x^2 + H_3O^+")
    assert formulleri_karsilastir([a], [b]) == []


def test_yazi_tipi_komutlari_ve_cok_satirli_ikinci_okuma_fark_sayilmaz():
    ilk = ["K_{su} = [H_3O^+][OH^-] = 1 \\cdot 10^{-14}", "pOH = -\\log[OH^-]", "X^2 = K_a \\cdot [Asit]"]
    ikinci = [
        "\\mathrm{K}_{\\mathrm{su}}=\\left[\\mathrm{H}_{3} \\mathrm{O}^{+}\\right]\\left[\\mathrm{OH}^{-}\\right]=1 \\cdot 10^{-14}",
        "\\mathrm{pH}=-\\log \\left[\\mathrm{H}^{+}\\right] \\\\ \\mathrm{pOH}=-\\log \\left[\\mathrm{OH}^{-}\\right]",
        "\\mathrm{X}^{2}=\\mathrm{K}_{\\mathrm{a}} \\cdot[\\text { Asit }]",
    ]

    assert formulleri_karsilastir(ilk, ikinci) == []


def test_uyusmayan_formul_isaretlenir_ve_ikinci_okuma_gosterilir():
    uyarilar = formulleri_karsilastir(["P = m \\cdot \\theta \\cdot r"], ["P = m \\cdot \\vartheta \\cdot r + 4"])

    assert uyarilar[0]["tur"] == "formul_uyusmazligi"
    assert "vartheta" in uyarilar[0]["metin"]
    assert formulleri_karsilastir(["a = b + c"], [])[0]["metin"].endswith("karşılığı bulunamadı.")


def _png(genislik, yukseklik, renk):
    akis = BytesIO()
    Image.new("RGB", (genislik, yukseklik), renk).save(akis, format="PNG")
    return akis.getvalue()


def test_sus_gorseller_ayiklanir():
    simge = _png(77, 35, "red")
    resimler = [
        _png(815, 129, "blue"),    # ince başlık bandı
        simge, simge,              # yinelenen küçük simge
        _png(109, 26, "green"),    # kutu içindeki formül
        _resim(240, 160, lambda c: c.ellipse((40, 30, 200, 130), outline="black", width=5)),  # gerçek şekil
        _png(300, 200, "gray"), _png(300, 200, "gray"),  # aynı içerik iki kez: süs
    ]

    assert gorselleri_sec(resimler) == [4]


def test_sekil_isaretleri_numarasina_gore_gorsele_baglanir():
    markdown = "Giriş\n\n[ŞEKİL 4: Tork]\n\nMetin\n\n[Şekil 3: Diskte sağ el kuralı]\n"

    sonuc, uyarilar = sekilleri_yerlestir(markdown, {3: "gorsel-3.png", 4: "gorsel-4.png"})

    assert sonuc.index("![Tork](gorseller/gorsel-4.png)") < sonuc.index("![Diskte sağ el kuralı](gorseller/gorsel-3.png)")
    assert uyarilar == []


def test_bilinmeyen_ve_yinelenen_isaretler_kaldirilir_anilmayan_gorsel_sona_eklenir():
    markdown = "A\n\n[ŞEKİL 1: ilk]\n\n[ŞEKİL 1: yine]\n\n[ŞEKİL 9: yok]\n\n[ŞEKİL: numarasız]\n\nB"

    sonuc, uyarilar = sekilleri_yerlestir(markdown, {1: "gorsel-1.png", 2: "gorsel-2.png"})

    assert sonuc == "A\n\n![ilk](gorseller/gorsel-1.png)\n\nB\n\n![Şekil](gorseller/gorsel-2.png)"
    assert uyarilar[0]["tur"] == "gorsel_eslesmesi" and uyarilar[0]["alinti"] == "gorsel-2.png"
    assert sekilleri_yerlestir("Metin\n\n[ŞEKİL 1: süs]\n", {}) == ("Metin", [])


def test_kelimenin_harfleri_kaynaktan_buyuk_kucuk_bicimi_modelden_alinir():
    kaynak = "AÇISAL İVME TORK İLİŞKİSİ başlığı. Burada açısal ivme birim zamanda açısal hızdaki değişimdir."

    duzeltilmis, duzeltmeler, _ = kelimeleri_duzelt("Burada açısıl ivme birim zamanda. Açısıl ivme birim.", kaynak)

    assert duzeltilmis == "Burada açısal ivme birim zamanda. Açısal ivme birim."
    assert [d["sonra"] for d in duzeltmeler] == ["açısal", "Açısal"]


def test_satir_sonunda_bolunen_kelimenin_parcasi_duzeltme_adayi_olmaz():
    # PDFium satır sonu tiresini U+0002 olarak verir: "ay\x02\nnıdır" aslında "aynıdır"dır.
    kaynak = "Yönü hız vektörüyle ay\x02\nnıdır ve cismin dönme yönün\x02\nde kıvrılır."

    duzeltilmis, duzeltmeler, _ = kelimeleri_duzelt("Yönü hız vektörüyle aynıdır ve cismin dönme yönünde kıvrılır.", kaynak)

    assert duzeltmeler == []
    assert "aynıdır" in kaynagi_hazirla(kaynak)


def test_benzeyen_simge_karisirsa_isaretlenir():
    kaynak = "P = m · ϑ yazılırsa L = m · ϑ · r bulunur. θ kuvvetin yatay eksenle yaptığı açıdır."
    model = "$P = m \\cdot \\theta$ yazılırsa $L = m \\cdot \\theta \\cdot r$. $\\theta$ kuvvetin açısıdır."

    uyarilar = simge_farklari(model, kaynak)

    assert len(uyarilar) == 1 and uyarilar[0]["tur"] == "simge_karisikligi"
    assert "ϑ" in uyarilar[0]["metin"] and "2 yerde θ" in uyarilar[0]["metin"]
    dogru = "$P = m \\cdot \\vartheta$ yazılırsa $L = m \\cdot \\vartheta \\cdot r$. $\\theta$ açıdır."
    assert simge_farklari(dogru, kaynak) == []


def test_buyuk_harfli_baslik_ve_yalnizca_noktasi_farkli_kelime_duzeltilmez():
    # Süslü başlık fontu metin katmanına "KIMYA", "ÇÖZELTI" diye geçer; gövdede "çözeltide" de vardır.
    kaynak = "KIMYA SULU ÇÖZELTI DENGELERI. Sulu çözeltide bulunan iyonların derişimi küçüktür."

    duzeltilmis, duzeltmeler, _ = kelimeleri_duzelt("# KİMYA\n\n## SULU ÇÖZELTİ DENGELERİ\n\nSulu çözelti dengeleri.", kaynak)

    assert duzeltmeler == []
    assert duzeltilmis.startswith("# KİMYA\n\n## SULU ÇÖZELTİ DENGELERİ")


def test_turkce_harfe_benzeyen_yabanci_harfler_duzeltilir():
    assert benzer_harfleri_duzelt("derișimi deșișir, Șekil") == "derişimi deşişir, Şekil"


def test_liste_icindeki_sekil_isareti_de_taninir_ve_sayi_denetimine_girmez():
    markdown = "- [ŞEKİL 12: Konjuge asit-baz çiftleri]\n  Metin"

    sonuc, _ = sekilleri_yerlestir(markdown, {12: "gorsel-12.png"})

    assert "![Konjuge asit-baz çiftleri](gorseller/gorsel-12.png)" in sonuc
    assert sayi_farklari(markdown, "Metin") == []


COGRAFYA = (
    "Coğrafi keşifler, doğal kaynakların varlığı ve siyasi gelişmeler bu değişime neden olmuştur. "
    "Özellikle doğal kaynaklara ulaşma isteği bazı bölge ve güzergâhların işlevselliğini artırarak "
    "daha değerli hâle gelmesini sağlamıştır. Ülkeler arasında ekonomik iş birliği anlaşmaları yapılmıştır."
)


def test_baska_kelimeyle_degistirilen_kelime_iki_komsusuna_bakilarak_duzeltilir():
    model = ("Coğrafi koşullar, doğal kaynakların varlığı ve siyasi gelişmeler bu değişime neden olmuştur. "
             "Özellikle doğal kaynaklara ulaşma isteği bazı bölge ve ülkelerin işlevselliğini artırarak daha değerli.")

    duzeltilmis, duzeltmeler, dogrulanamayan = kelimeleri_duzelt(model, COGRAFYA)

    assert "Coğrafi keşifler, doğal" in duzeltilmis
    assert "bölge ve güzergâhların işlevselliğini" in duzeltilmis
    assert [(d["once"], d["sonra"]) for d in duzeltmeler] == [("koşullar", "keşifler"), ("ülkelerin", "güzergâhların")]
    assert dogrulanamayan == []


def test_atlanan_kelime_eklenir():
    model = "Özellikle doğal kaynaklara ulaşma isteği bazı bölge ve güzergâhların işlevselliğini artırarak değerli hâle gelmesini sağlamıştır."

    duzeltilmis, duzeltmeler, _ = kelimeleri_duzelt(model, COGRAFYA + " Petrol daha ucuz taşınır.")

    assert "artırarak daha değerli hâle" in duzeltilmis
    assert duzeltmeler == [{"once": "artırarak değerli", "sonra": "artırarak daha değerli"}]


def test_kaynakta_ayri_yazilan_kelime_bitisik_yazilinca_kaynaktaki_gibi_ayrilir():
    duzeltilmis, duzeltmeler, dogrulanamayan = kelimeleri_duzelt(
        "Ülkeler arasında ekonomik işbirliği anlaşmaları yapılmıştır.", COGRAFYA)

    assert "ekonomik iş birliği anlaşmaları" in duzeltilmis
    assert duzeltmeler == [{"once": "işbirliği", "sonra": "iş birliği"}] and dogrulanamayan == []


def test_duzeltilemeyen_kelime_dogrulanamayan_olarak_bildirilir():
    _, duzeltmeler, dogrulanamayan = kelimeleri_duzelt(
        "Ülkeler arasında ekonomik uzaylılar anlaşmaları yapılmıştır ve gezegenler çok güzeldir.", COGRAFYA)

    assert "gezegenler" in dogrulanamayan and "güzeldir" in dogrulanamayan


DUNYA = (
    "Bu durumda, Dünya'nın açısal momentumu (L)\nsabit kalmalıdır. Açısal momentum, L = I • ω formülü ile ifade edilir, bu\u0002\n"
    "rada ω açısal hızdır. Dolayısıyla, eylemsizlik momenti azaldığında ve\naçısal momentum sabit kaldığında, açısal hız ω artar. "
    "Sandalye dön-\ndürülünce ellerinde ağırlıklarla kollarını açar. Tork-ivme ilişkisi incelenir."
)


def test_modelin_yazdigi_satir_sonu_tiresi_kaldirilir_gercek_tire_korunur():
    model = "ifade edilir, bu-rada ω açısal hızdır. Sandalye dön-dürülünce ellerinde ağırlıklarla. Tork-ivme ilişkisi incelenir."

    duzeltilmis, duzeltmeler, dogrulanamayan = kelimeleri_duzelt(model, DUNYA)

    assert "burada ω açısal" in duzeltilmis and "Sandalye döndürülünce ellerinde" in duzeltilmis
    assert "Tork-ivme ilişkisi" in duzeltilmis
    assert [(d["once"], d["sonra"]) for d in duzeltmeler] == [("bu-rada", "burada"), ("dön-dürülünce", "döndürülünce")]
    assert dogrulanamayan == []


def test_kelime_sayfada_kaynaktaki_kadar_geciyorsa_ona_duzeltilmez_eksik_kelime_bildirilir():
    # Model "kalmalıdır. Açısal momentum" yerine "kaldığından, açısal momentum" yazmış. Komşulara bakılırsa
    # yakındaki "sabit kaldığında, açısal" kalıbına uyar; ama "kaldığında" sayfada zaten kaynaktaki kadar var.
    model = ("Bu durumda, Dünya'nın açısal momentumu (L) sabit kaldığından, açısal momentum, L = I • ω formülü ile ifade edilir, "
             "burada ω açısal hızdır. Dolayısıyla, eylemsizlik momenti azaldığında ve açısal momentum sabit kaldığında, "
             "açısal hız ω artar. Sandalye döndürülünce ellerinde ağırlıklarla kollarını açar. Tork-ivme ilişkisi incelenir.")

    duzeltilmis, duzeltmeler, dogrulanamayan = kelimeleri_duzelt(model, DUNYA)
    uyarilar = {u["tur"]: u for u in sayim_farklari(duzeltilmis, DUNYA, duzeltmeler)}

    assert duzeltilmis == model and duzeltmeler == [] and dogrulanamayan == ["kaldığından"]
    assert uyarilar["eksik_kelime"]["alinti"] == "kalmalıdır" and "supheli_duzeltme" not in uyarilar


def test_iki_adaydan_sayfada_yeri_olan_secilir():
    kaynak = ("Baz Gibi Davranan Anyonlar\nzayıf asitlerin eşlenik bazları\nAsit Gibi Davranan Katyonlar\n"
              "Zayıf asitlerin eşlenik bazları olan anyonlar ölçülebilir bazlık kuvvetine sahiptir.")
    model = ("Baz Gibi Davranan Anyonlar zayıf asitlerin eşlenik bazları. Asit Gibi Davranan Kanyonlar. "
             "Zayıf asitlerin eşlenik bazları olan anyonlar ölçülebilir bazlık kuvvetine sahiptir.")

    duzeltilmis, duzeltmeler, _ = kelimeleri_duzelt(model, kaynak)

    assert "Asit Gibi Davranan Katyonlar." in duzeltilmis
    assert duzeltmeler == [{"once": "Kanyonlar", "sonra": "Katyonlar"}]


def test_kaynaktan_cok_kullanilan_duzeltme_supheli_sayilir():
    uyarilar = sayim_farklari("sabit kaldığında, açısal momentum. sabit kaldığında, açısal hız artar.",
                              "sabit kalmalıdır. Açısal momentum. sabit kaldığında, açısal hız artar.",
                              [{"once": "kaldığından", "sonra": "kaldığında"}])

    assert [u["tur"] for u in uyarilar] == ["supheli_duzeltme", "eksik_kelime"]


def test_dogru_duzeltme_supheli_sayilmaz_ust_bilgi_ve_sekil_ici_kelime_eksik_sayilmaz():
    kaynak = KAYNAK + "\nFİZİK KONU ÖZETİ\nyörünge çemberi"
    model = ("Açısal momentum ise bir nokta etrafında dönen cisimler için kullanılan bir momentüm türüdür. "
             "Rolle, çağdaşları olan Newton ve Leibnitz'in geliştirdikleri diferansiyel hesap kuramının karşıtlarındandır. "
             "θ kuvvet vektörünün yatay eksenle yaptığı açı, d kuvvetin dönme noktasına olan dik uzaklığıdır.")
    duzeltilmis, duzeltmeler, _ = kelimeleri_duzelt(model, kaynak)

    assert sayim_farklari(duzeltilmis, kaynak, duzeltmeler, {"fizik", "konu", "özeti", "yörünge", "çemberi"}) == []
    # Yalnızca aynen yinelenen satır üst/alt bilgidir; her sayfada geçen içerik kelimesi ("momentum") değildir.
    assert yaygin_kelimeler(["FİZİK - AYT\nmomentum birinci", "FİZİK - AYT\nikinci momentum", "fizik - AYT\nmomentum üç"]) == {
        "fizik", "ayt"}
    assert yaygin_kelimeler(["tek sayfa", "iki sayfa"]) == frozenset()


def test_sayfada_gecen_karisabilir_simge_isteme_adiyla_yazilir():
    assert simge_uyarisi("Düz metin, simge yok.") == ""
    assert "{SIMGE_KURALI}" not in sayfa_istemi(False, "Düz metin") and "{SEKIL_KURALI}" not in sayfa_istemi(True, "")
    yalniz = sayfa_istemi(False, "çizgisel hızı ϑ kadar değişir")
    assert "ϑ simgesi kullanılıyor; onu \\vartheta ile yaz" in yalniz and "θ (\\theta) ya da başka bir harf yapma" in yalniz
    ikisi = simge_uyarisi("P = m • ϑ yazılırsa ... sin θ")
    assert "hem ϑ (\\vartheta) hem θ (\\theta)" in ikisi


def test_simge_baska_harfle_yazilirsa_eksik_diye_isaretlenir():
    uyarilar = simge_farklari("Burada $\\vec{v}$ hız vektörüdür ve $P = m \\cdot v$ olur.", "Burada ϑ hız vektörüdür ve P = m • ϑ olur.")

    assert [u["tur"] for u in uyarilar] == ["simge_eksik"] and "2 kez geçiyor" in uyarilar[0]["metin"]
    assert simge_farklari("$P = m \\cdot \\vartheta$ ve ϑ", "P = m • ϑ ve ϑ") == []


def test_cumle_icindeki_kelime_kaynakta_cogunlukla_buyuk_harfle_gecse_de_kucuk_kalir():
    kaynak = ("Açısal momentum vektöreldir. Açısal momentum korunur. Açısal momentum döner. "
              "Bağıntıya göre açısal momentum ve açısal hızın yönleri aynıdır. Türkiye köprüdür.")

    duzeltilmis, _, _ = kelimeleri_duzelt("Bağıntıya göre açısalmomentum ve açısal hızın yönleri aynıdır. türkiye köprüdür.", kaynak)

    assert "göre açısal momentum ve" in duzeltilmis


DUZ_SAYFA = ("Türkiye, Asya ile Avrupa arasında köprü konumundadır. Bu konum ülkeye tarih boyunca önemli "
             "ekonomik, siyasi ve kültürel üstünlükler sağlamıştır. Boğazlar, Karadeniz'i Akdeniz'e bağlayan "
             "tek su yoludur ve uluslararası ticarette büyük öneme sahiptir. Ülkenin üç tarafı denizlerle çevrilidir; "
             "bu durum deniz ticaretini, balıkçılığı ve turizmi geliştirmiştir. Komşu ülkelerle ilişkiler de bu konumdan etkilenir.")


def test_duz_metin_sayfasi_gorsel_modele_gitmez():
    assert gorsel_model_nedeni(DUZ_SAYFA) is None
    assert gorsel_model_nedeni(DUZ_SAYFA, {"formul": 0, "tablo": 0, "gorsel": 0}) is None
    # Büyük harfli kısaltmalar ve yüzyıl gibi sayılar kimyasal formül sayılmaz.
    assert gorsel_model_nedeni(DUZ_SAYFA + " ABD, SSCB ve AB ülkeleri XX. yüzyılda 1945 sonrası NATO'ya katıldı.") is None


def test_formul_simge_tablo_bozuk_ya_da_eksik_metin_gorsel_modele_gider():
    assert "simge" in gorsel_model_nedeni(DUZ_SAYFA + " Açısal hız ω ile gösterilir.")
    assert "formül" in gorsel_model_nedeni(DUZ_SAYFA + "\npH + pOH = 14")
    assert "formül" in gorsel_model_nedeni(DUZ_SAYFA, {"formul": 1, "tablo": 0})
    assert "tablo" in gorsel_model_nedeni(DUZ_SAYFA, {"formul": 0, "tablo": 2})
    assert "şekil" in gorsel_model_nedeni(DUZ_SAYFA, {"formul": 0, "tablo": 0, "gorsel": 1})
    assert "kimyasal" in gorsel_model_nedeni(DUZ_SAYFA + " Yapısında –COOH grubu içeren bileşikler organik asitlerdir.")
    assert "kimyasal" in gorsel_model_nedeni(DUZ_SAYFA + " Suyun formülü H2O olarak yazılır.")
    assert "çözülemeyen" in gorsel_model_nedeni(DUZ_SAYFA + " P¶ vektörü ve [OH\ufffd] derişimi")
    assert "metin katmanı" in gorsel_model_nedeni("Yalnızca birkaç kelime.")
    assert "metin katmanı" in gorsel_model_nedeni("")


def test_docling_yapisindan_sayfa_basina_formul_ve_tablo_sayilir():
    yapi = {"texts": [{"label": "text", "prov": [{"page_no": 1}]},
                      {"label": "formula", "prov": [{"page_no": 2}]},
                      {"label": "formula", "prov": [{"page_no": 2}]}],
            "tables": [{"prov": [{"page_no": 3}, {"page_no": 4}]}]}

    assert sayfa_ozetleri(yapi) == {2: {"formul": 2, "tablo": 0}, 3: {"formul": 0, "tablo": 1}, 4: {"formul": 0, "tablo": 1}}
    assert sayfa_ozetleri({}) == {} and sayfa_ozetleri({"texts": None, "tables": "bozuk"}) == {}


def test_hizli_sayfada_gorseller_yerine_konur_sus_gorsel_atilir_onarimlar_uygulanir():
    ham = f"## Başlık\n\n{GORSEL_YERI}\n\nJeopoliti k konum \ue001nemlidir.\n\n{GORSEL_YERI}\n\nSon paragraf."
    rapor = {"font_aliases": {"\ue001": "ö"},
             "spacing_repairs": [{"page": 2, "before": "Jeopoliti k konum \ue001nemlidir.", "after": "Jeopolitik konum önemlidir."},
                                 {"page": 5, "before": "Son paragraf.", "after": "Başka sayfa."},
                                 {"unavailable": "OSError"}]}

    markdown, uyarilar = hizli_sayfa(ham, rapor, 2, [None, "gorsel-3.png"])

    assert markdown == "## Başlık\n\nJeopolitik konum önemlidir.\n\n![Görsel](gorseller/gorsel-3.png)\n\nSon paragraf."
    assert uyarilar == []


def test_hizli_sayfada_gorsel_sayisi_tutmazsa_sona_eklenir_ve_uyari_dusulur():
    markdown, uyarilar = hizli_sayfa(f"Metin.\n\n{GORSEL_YERI}", {}, 1, ["gorsel-1.png", None, "gorsel-2.png"])

    assert markdown == "Metin.\n\n![Görsel](gorseller/gorsel-1.png)\n\n![Görsel](gorseller/gorsel-2.png)"
    assert [u["tur"] for u in uyarilar] == ["gorsel_eslesmesi"] and uyarilar[0]["alinti"] == "gorsel-1.png, gorsel-2.png"


def _resim(genislik, yukseklik, ciz=None):
    from PIL import ImageDraw

    resim = Image.new("RGB", (genislik, yukseklik), "white")
    if ciz:
        ciz(ImageDraw.Draw(resim))
    tampon = BytesIO()
    resim.save(tampon, format="PNG")
    return tampon.getvalue()


def test_duz_zeminli_gorsel_sus_sayilir():
    duz = _resim(300, 200)
    cizimli = _resim(300, 200, lambda c: [c.line((0, y, 300, 200 - y), fill="black", width=3) for y in range(0, 200, 20)])

    assert gorselleri_sec([duz, cizimli]) == [1]


def test_karekod_olmayan_gorsel_karekod_sayilmaz():
    assert karekod_mu(_resim(200, 200, lambda c: c.ellipse((40, 40, 160, 160), outline="black", width=4))) is False
    assert karekod_mu(b"resim degil") is False


def test_yeri_belirtilmeyen_gorsel_ustundeki_metnin_arkasina_konur():
    markdown = ("# Açısal Momentum\n\nDönen bir cismin açısal momentumu eylemsizlik momenti ile açısal hızın çarpımıdır.\n\n"
                "Tork uygulanmadığında açısal momentum korunur ve patenci kollarını kapatınca hızlanır.")
    ust = "Dönen bir cismin açısal momentumu eylemsizlik momenti ile açısal hızın çarpımıdır."

    sonuc, yerlesen, bulunamayan = konumdan_yerlestir(markdown, {"gorsel-1.png": (ust, "")})

    bloklar = sonuc.split("\n\n")
    assert bloklar[2] == "![Şekil](gorseller/gorsel-1.png)"
    assert (yerlesen, bulunamayan) == (["gorsel-1.png"], [])


def test_ustunde_metin_olmayan_gorsel_altindaki_metnin_onune_konur():
    markdown = "# Başlık\n\nPatenci kollarını gövdesine çektiğinde eylemsizlik momenti azalır ve dönüşü hızlanır."
    alt = "Patenci kollarını gövdesine çektiğinde eylemsizlik momenti azalır"

    sonuc, yerlesen, _ = konumdan_yerlestir(markdown, {"gorsel-2.png": ("", alt)})

    assert sonuc.split("\n\n")[1] == "![Şekil](gorseller/gorsel-2.png)"
    assert yerlesen == ["gorsel-2.png"]


def test_komsu_metni_tutmayan_gorselin_yeri_bulunamaz():
    sonuc, yerlesen, bulunamayan = konumdan_yerlestir(
        "Bambaşka bir paragraf burada duruyor.", {"gorsel-3.png": ("Hiç ilgisi olmayan kelimeler yazıyor şurada", "")})

    assert (yerlesen, bulunamayan) == ([], ["gorsel-3.png"])
    assert "gorsel-3" not in sonuc


def test_modelin_anmadigi_gorsel_komsu_metin_biliniyorsa_konumdan_yerlesir():
    markdown = "Dönen bir cismin açısal momentumu eylemsizlik momenti ile açısal hızın çarpımıdır.\n\nSon paragraf burada."
    komsular = {"gorsel-1.png": ("cismin açısal momentumu eylemsizlik momenti ile açısal hızın çarpımıdır", "")}

    sonuc, uyarilar = sekilleri_yerlestir(markdown, {1: "gorsel-1.png"}, komsular)

    assert sonuc.split("\n\n")[1] == "![Şekil](gorseller/gorsel-1.png)"
    assert [u["tur"] for u in uyarilar] == ["gorsel_konumdan"]


def test_sayfa_puani_ve_ikinci_okuma_karari():
    hafif = [{"tur": "dogrulanamayan_kelime"}, {"tur": "sayi_bulunamadi"}]
    agir = [{"tur": "formul_derlenmiyor"}, {"tur": "eksik_metin"}]

    assert (sayfa_puani(hafif), sayfa_puani(agir), sayfa_puani([{"tur": "sayfa_yedek"}])) == (2, 5, 10)
    assert ikinci_okuma_gerekli(hafif) is False
    assert ikinci_okuma_gerekli(agir) is True


def test_ayni_sayfa_ikinci_kez_modele_sorulmaz(tmp_path):
    cagrilar = []

    def sahte_sor(baglanti, istem, png, en_fazla_token=4096, dusunme=False):
        cagrilar.append((istem, dusunme))
        return f"yanıt {len(cagrilar)}"

    baglanti = ModelBaglantisi("http://x/v1", "model")
    ilk = SayfaOnbellegi(tmp_path)
    assert ilk.sor(sahte_sor, baglanti, "istem", b"png") == "yanıt 1"

    ikinci = SayfaOnbellegi(tmp_path)  # yeni dönüşüm: aynı klasör
    assert ikinci.sor(sahte_sor, baglanti, "istem", b"png") == "yanıt 1"
    assert ikinci.isabet == 1
    # Düşünme kipi, başka istem ya da başka görüntü ayrı kayıttır.
    assert ikinci.sor(sahte_sor, baglanti, "istem", b"png", dusunme=True) == "yanıt 2"
    assert ikinci.sor(sahte_sor, baglanti, "başka istem", b"png") == "yanıt 3"
    assert ikinci.sor(sahte_sor, baglanti, "istem", b"baska") == "yanıt 4"
    assert len(cagrilar) == 4


def test_onbellek_kapaliyken_her_seferinde_modele_sorulur():
    cagrilar = []
    onbellek = SayfaOnbellegi(None)

    for _ in range(2):
        onbellek.sor(lambda b, i, p, t=4096: cagrilar.append(1) or "yanıt", ModelBaglantisi("http://x/v1", "m"), "i", b"p")

    assert (len(cagrilar), onbellek.isabet) == (2, 0)


def test_karekod_atilir_ama_icinde_kucuk_karekod_olan_sekil_kalir():
    import pytest

    cv2 = pytest.importorskip("cv2")
    import numpy as np

    kod = cv2.QRCodeEncoder.create().encode("https://ornek.meb.gov.tr/konu/12345")
    karekod = cv2.copyMakeBorder(cv2.resize(kod, (330, 330), interpolation=cv2.INTER_NEAREST),
                                 20, 20, 20, 20, cv2.BORDER_CONSTANT, value=255)
    sekil = np.full((600, 600), 255, np.uint8)
    cv2.circle(sekil, (250, 250), 180, 0, 6)
    sekil[450:570, 450:570] = cv2.resize(kod, (120, 120), interpolation=cv2.INTER_NEAREST)
    resimler = [cv2.imencode(".png", r)[1].tobytes() for r in (karekod, sekil)]

    assert [karekod_mu(r) for r in resimler] == [True, False]
    assert gorselleri_sec(resimler) == [1]


def test_alt_bilgiyle_birlesen_cumle_govdeye_gore_aranir_ve_alt_bilgi_uyariya_girmez():
    kaynak = ("DOĞRUSAL DENKLEMLER\nMATEMATİK - LGS MEBİ KONU ÖZETLERİ SAYFASI ÜÇÜNCÜ BÖLÜMÜDÜR.\n"
              "Eğim, doğrunun dikey uzunluğunun yatay uzunluğuna oranıdır ve doğrunun yatıklığını gösterir.")
    govde = "DOĞRUSAL DENKLEMLER\nEğim, doğrunun dikey uzunluğunun yatay uzunluğuna oranıdır ve doğrunun yatıklığını gösterir."
    markdown = "## DOĞRUSAL DENKLEMLER\n\nBaşka bir paragraf burada yazıyor."

    tumu = [u["alinti"] for u in metin_farklari(markdown, kaynak) if u["tur"] == "eksik_metin"]
    govdeden = [u["alinti"] for u in metin_farklari(markdown, kaynak, govde) if u["tur"] == "eksik_metin"]

    assert any("KONU ÖZETLERİ" in a for a in tumu)
    assert len(govdeden) == 1 and "KONU ÖZETLERİ" not in govdeden[0] and "oranıdır" in govdeden[0]


def test_modelin_yazdigi_baslik_ust_bantta_olsa_da_eklenmis_sayilmaz():
    kaynak = "ÜLKELERİN KONUMUNUN ETKİLERİ VE TÜRKİYE'NİN JEOPOLİTİK KONUMU HAKKINDA ÖZET.\nGövde metni burada başlıyor ve sürüyor."
    markdown = "ÜLKELERİN KONUMUNUN ETKİLERİ VE TÜRKİYE'NİN JEOPOLİTİK KONUMU HAKKINDA ÖZET.\n\nGövde metni burada başlıyor ve sürüyor."

    assert metin_farklari(markdown, kaynak, "Gövde metni burada başlıyor ve sürüyor.") == []


def test_basliktan_sonra_gelen_atlanmis_cumle_baslikla_birlesip_gozden_kacmaz():
    govde = ("DOĞRUSAL DENKLEMLER\nDoğrunun Eğimi\nEğim, doğrunun dikey uzunluğunun yatay uzunluğuna oranıdır.\n"
             "Yatay Uzunluk\nDikey Uzunluk\na ve b gerçek sayı olmak üzere denklemin belirttiği doğrunun eğimi katsayıya eşittir.")
    markdown = ("## DOĞRUSAL DENKLEMLER\n\n### Doğrunun Eğimi\n\n"
                "a ve b gerçek sayı olmak üzere denklemin belirttiği doğrunun eğimi katsayıya eşittir.")

    eksikler = [u["alinti"] for u in metin_farklari(markdown, govde, govde) if u["tur"] == "eksik_metin"]

    assert eksikler == ["Eğim, doğrunun dikey uzunluğunun yatay uzunluğuna oranıdır."]

