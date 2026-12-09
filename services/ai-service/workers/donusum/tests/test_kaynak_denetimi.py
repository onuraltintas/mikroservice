from app.kaynak_denetimi import (
    dogrusal_mi, formul_dizisi, formul_kaynak_farklari, formul_simgeleri, harf_rakam_dizisi, hucre_dizisi,
    kaynak_izgaralari, markdown_tablolari, okuma_farklari, sayfa_tablo_uyarilari, simge_farki, tablo_farklari,
    tabloyu_esle)


# ---------- Formül ile metin katmanı ----------

def test_formul_dizisi_bicimi_atar_harf_ve_rakami_korur():
    assert formul_dizisi(r"H_3O^+") == "H3O"
    assert formul_dizisi(r"1 \cdot 10^{-7} \text{ M}") == "1107M"
    assert formul_dizisi(r"\vec{L}_{son} = I \cdot \vec{\omega}") == "LsonIω"
    assert formul_dizisi(r"\tau = F \cdot r \cdot \sin\theta") == "τFrsinθ"
    assert formul_dizisi(r"\mathrm{K}_{\mathrm{su}}") == "Ksu"


def test_metin_katmanindaki_duz_yazim_ayni_diziyi_verir():
    assert harf_rakam_dizisi("H 3 O + ") == formul_dizisi(r"H_3O^+")
    assert harf_rakam_dizisi("[H + ] > 1·10 �7 M") == formul_dizisi(r"[H^+] > 1 \cdot 10^{-7} \text{ M}")
    assert harf_rakam_dizisi("∆t") == formul_dizisi(r"\Delta t")  # U+2206 ile U+0394 aynı sayılır.


def test_iki_boyutlu_formul_dogrusal_degildir():
    assert dogrusal_mi(r"a_t = \alpha \cdot r")
    assert not dogrusal_mi(r"\frac{a}{b}")
    assert not dogrusal_mi(r"\sqrt{K_a}")
    assert not dogrusal_mi(r"a \\ b")


def test_kaynakla_uyusan_formul_isaretlenmez():
    kaynak = "Su iyonlaşır: H 2 O(s) + H + (suda) ø H 3 O + (suda). Derişim 1·10 �7 M olur. K su sabittir."
    markdown = (r"Su iyonlaşır: $H_2O(s) + H^+(suda) \rightleftharpoons H_3O^+(suda)$. "
                r"Derişim $1 \cdot 10^{-7} \text{ M}$ olur. $K_{su}$ sabittir.")
    assert formul_kaynak_farklari(markdown, kaynak) == []


def test_yanlis_okunan_alt_simge_us_ve_harf_yakalanir():
    kaynak = "Hidronyum H 3 O + iyonudur. Derişim 1·10 �7 M olur. Tork τ = F • r ile bulunur."
    for yanlis in (r"Hidronyum $H_2O^+$ iyonudur.", r"Derişim $1 \cdot 10^{-1} \text{ M}$ olur.", r"Tork $\tau = F \cdot d$ ile bulunur."):
        uyarilar = formul_kaynak_farklari(yanlis, kaynak)
        assert [u["tur"] for u in uyarilar] == ["formul_kaynakta_yok"], yanlis


def test_ayri_satir_formulu_ve_kesirli_formul_metin_katmaniyla_denetlenmez():
    # Ayrı satırdaki formüllerde metin katmanının sırası güvenilmez; onlar iki okumayla karşılaştırılır.
    assert formul_kaynak_farklari(r"$$X^2 = K_a \cdot [Asit]$$", "X X K Asit a") == []
    assert formul_kaynak_farklari(r"Oran $\frac{a_1}{b_2}$ olur.", "Oran a 1 b 2 olur.") == []


def test_bozuk_simge_fontunda_cozulemeyen_karakter_joker_sayilir():
    # Kaynakta Δ, simge fontu yüzünden "¢" diye geçiyor; vektör oku da "¶" olarak düşmüş.
    kaynak = "¢t süre sonra hız ¢ϑ kadar, açısal hız ¢ω kadar değişir. L¶son = L¶ilk olur. ¢ϑ = ¢ω • r"
    dogru = (r"$\Delta t$ süre sonra hız $\Delta \vartheta$ kadar, açısal hız $\Delta \omega$ kadar değişir. "
             r"$\vec{L}_{son} = \vec{L}_{ilk}$ olur. $\Delta \vartheta = \Delta \omega \cdot r$")
    assert formul_kaynak_farklari(dogru, kaynak) == []
    # Hız simgesi ϑ yerine θ yazılmışsa joker bunu örtmez: ϑ kaynakta açıkça duruyor.
    uyarilar = formul_kaynak_farklari(dogru.replace("vartheta", "theta"), kaynak)
    assert len(uyarilar) == 1 and r"\Delta \theta" in uyarilar[0]["alinti"]
    # Metin katmanı sağlamsa kaynakta olmayan Yunan harfi hatadır.
    assert formul_kaynak_farklari(r"Açı $\beta_1$ olur.", "Açı α 1 olur.")


def test_komsu_kelime_capasi_baska_yerde_gecen_ifadeyle_karisan_hatayi_yakalar():
    kaynak = "NH 3 zayıf baz olup eşleniği olan NH 4 + kuvvetli asittir. Burada m cismin kütlesi, n ise mol sayısıdır."
    dogru = r"$NH_3$ zayıf baz olup eşleniği olan $NH_4^+$ kuvvetli asittir. Burada $m$ cismin kütlesi, $n$ ise mol sayısıdır."
    assert formul_kaynak_farklari(dogru, kaynak) == []
    # "NH4" ve "n" kaynakta başka yerde geçiyor; çapasız arama bunları kaçırırdı.
    for yanlis in (dogru.replace("$NH_3$ zayıf", "$NH_4$ zayıf"), dogru.replace("$m$ cismin", "$n$ cismin")):
        assert [u["tur"] for u in formul_kaynak_farklari(yanlis, kaynak)] == ["formul_kaynakta_yok"], yanlis


def test_komsu_kelime_kaynaktakinden_farkliysa_formul_bos_yere_isaretlenmez():
    # Model formülü doğru, ardındaki eki farklı yazmış ("dir" yerine "dır"): formül bütün olarak önceki çapayla bulunur.
    kaynak = "τ = Ft • r bağıntısında Ft = m • at dir. Bu yüzden ivme vardır."
    assert formul_kaynak_farklari(r"$\tau = F_t \cdot r$ bağıntısında $F_t = m \cdot a_t$ dır.", kaynak) == []


def test_birim_ussu_bozuk_fontta_jokerle_eslesir_ama_taban_sayi_ussu_eslesmez():
    kaynak = "Bölge yaklaşık 440.000 km\ufffd yüz ölçümüne sahiptir. Derişim 1·10 \ufffd7 M olur."
    assert formul_kaynak_farklari(r"Bölge yaklaşık $440.000 \text{ km}^2$ yüz ölçümüne sahiptir.", kaynak) == []
    assert formul_kaynak_farklari(r"Bölge yaklaşık $450.000 \text{ km}^2$ yüz ölçümüne sahiptir.", kaynak)
    # Sayının üssü yumuşak değildir: bozuk eksi işareti yanlış üssü örtmemeli.
    assert formul_kaynak_farklari(r"Derişim $1 \cdot 10^{-1} \text{ M}$ olur.", kaynak)
    assert formul_kaynak_farklari(r"Derişim $1 \cdot 10^{-7} \text{ M}$ olur.", kaynak) == []


def test_satir_ici_formul_ikinci_okumayla_karsilastirilir():
    from app.kaynak_denetimi import satir_ici_okuma_farklari

    ikinci = [r"\frac{d}{dx}(f+g)(x)=(f(x)+g(x))'=f'(x)+g'(x)", r"\mathrm{[OH^-] \ M}", r"H_3O^+", r"\sqrt{K_a}"]
    # Fazladan parantez: uzun formülde tek simge.
    uyarilar = satir_ici_okuma_farklari([r"\frac{d}{dx}(f + g)(x) = ((f(x) + g(x))' = f'(x) + g'(x)"], ikinci)
    assert [u["tur"] for u in uyarilar] == ["formul_simge_farki"]
    # Aynı okuma, başka bir ifadenin içinde geçen formül ve kısa tek satırlık formül işaretlenmez.
    assert satir_ici_okuma_farklari([r"\dfrac{d}{dx}(f+g)(x) = (f(x)+g(x))' = f'(x)+g'(x)", r"OH^-", r"CN^-", r"x_1"], ikinci) == []
    # Kısa da olsa köklü formül denetlenir; altı simgelik tek satırlık formül de.
    assert satir_ici_okuma_farklari([r"\sqrt{K_b}"], ikinci)
    assert satir_ici_okuma_farklari([r"H_2O^+"], ikinci)
    # İkinci okumada karşılığı hiç yoksa uyarı üretilmez.
    assert satir_ici_okuma_farklari([r"\frac{a+b}{c-d}"], ikinci) == []


# ---------- İki okumanın simge simge karşılaştırması ----------

def test_yazi_tipi_ve_bosluk_farki_simge_farki_degildir():
    assert simge_farki(r"K_{su} = [H_3O^+][OH^-] = 1 \cdot 10^{-14}",
                       r"K_{\mathrm{su}}=[\mathrm{H}_{3}\mathrm{O}^{+}][\mathrm{OH}^{-}]=1\cdot10^{-14}") is None
    assert simge_farki(r"X = \sqrt{K_a \cdot [Asit]}", r"\mathrm{X}=\sqrt{\mathrm{K}_{\mathrm{a}} \cdot[\text { Asit }]}") is None
    assert formul_simgeleri(r"\dfrac{a}{b}") == formul_simgeleri(r"\frac{a}{b}")


def test_formule_katilan_aciklama_fark_sayilmaz():
    assert simge_farki(r"\vec{L}_{son} = \vec{L}_{ilk} \text{ olur.}", r"\vec{L}_{son} = \vec{L}_{ilk}") is None
    assert simge_farki(r"pK_{su} = pH + pOH = 14 \text{ (25 °C sıcaklıkta)}",
                       r"\mathrm{p}K_{\mathrm{su}}=\mathrm{pH}+\mathrm{pOH}=14\ (25\ ^{\circ}\mathrm{C}\ \mathrm{sıcaklıkta})") is None


def test_tek_simgelik_fark_bulunur():
    assert simge_farki(r"\tau = m \cdot \alpha \cdot r^2", r"\tau = m \cdot \alpha \cdot r^3") == ("2", "3")
    assert simge_farki(r"\tau = \frac{\Delta L}{\Delta t}", r"\vec{\tau} = \frac{\Delta L}{\Delta t}") == ("(yok)", r"\vec")
    assert simge_farki(r"a + b", r"a - b") == ("+", "-")


def test_okuma_farklari_yalnizca_cok_benzeyip_ayrisan_formulu_isaretler():
    ilk = [r"K_{su} = [H_3O^+][OH^-] = 1 \cdot 10^{-14}", r"pH = -\log[H^+]", r"E = m c^2"]
    ikinci = [r"K_{su} = [H_3O^+][OH^-] = 1 \cdot 10^{-13}", r"\mathrm{pH}=-\log[\mathrm{H}^{+}]", r"F = m a"]
    uyarilar = okuma_farklari(ilk, ikinci)
    # 1.: tek rakam farklı → işaretlenir. 2.: aynı → işaretlenmez. 3.: karşılığı yok → eski denetimin işi.
    assert [u["tur"] for u in uyarilar] == ["formul_simge_farki"]
    assert "10^{-14}" in uyarilar[0]["alinti"] and "4" in uyarilar[0]["metin"] and "3" in uyarilar[0]["metin"]


# ---------- Tablolar ----------

TABLO = """Giriş cümlesi.

| Asit Çözeltileri | Baz Çözeltileri | Nötr Çözeltiler |
| :--- | :--- | :--- |
| $[H^+] > [OH^-]$ | $[OH^-] > [H^+]$ | $[H^+] = [OH^-] = 1 \\cdot 10^{-7} \\text{ M}$ |
| $pH < 7$ | $pH > 7$ | $pOH = 7$ |

Son cümle.
"""
IZGARA = [["Asit Çözeltileri", "Baz Çözeltileri", "Nötr Çözeltiler"],
          ["[H + ] > [OH � ]", "[OH � ] > [H + ]", "[H + ] = [OH � ] = 1·10 �7 M"],
          ["pH < 7", "pH > 7", "pOH = 7"]]


def test_markdown_tablosu_hucrelere_ayrilir():
    tablolar = markdown_tablolari(TABLO)
    assert len(tablolar) == 1 and len(tablolar[0]) == 3 and tablolar[0][2] == ["$pH < 7$", "$pH > 7$", "$pOH = 7$"]
    assert markdown_tablolari("| a \\| b | c |\n|---|---|\n| 1 | 2 |")[0][0] == ["a \\| b", "c"]


def test_hucre_dizisi_bicimden_ve_buyuk_kucuk_harften_bagimsizdir():
    assert hucre_dizisi("$[H^+] > 1 \\cdot 10^{-7} \\text{ M}$") == hucre_dizisi("[H + ] > 1·10 �7 M")
    assert hucre_dizisi("**Brönsted – Lowry Tanımı**") == hucre_dizisi("Brönsted - Lowry Tanımı")
    assert hucre_dizisi("KİMYA") == hucre_dizisi("kimya")


def test_dogru_tablo_hucre_hucre_dogrulanir():
    uyarilar, ozet = sayfa_tablo_uyarilari(TABLO, [IZGARA])
    assert uyarilar == [] and (ozet["tablo"], ozet["denetlenen"], ozet["hucre"], ozet["denetlenemeyen"]) == (1, 1, 1, 0)


def test_yer_degistiren_hucreler_yakalanir():
    yatay = TABLO.replace("| $pH < 7$ | $pH > 7$ |", "| $pH > 7$ | $pH < 7$ |")
    uyarilar, _ = sayfa_tablo_uyarilari(yatay, [IZGARA])
    assert [u["tur"] for u in uyarilar] == ["tablo_hucre_uyusmazligi"] and "2 hücresi" in uyarilar[0]["metin"]
    dikey = TABLO.replace("$pOH = 7$ |", "$[H^+] = [OH^-] = 1 \\cdot 10^{-7} \\text{ M}$ |", 1)
    assert sayfa_tablo_uyarilari(dikey, [IZGARA])[0]


def test_hucrede_yanlis_okunan_rakam_yakalanir():
    uyarilar, _ = sayfa_tablo_uyarilari(TABLO.replace("$pOH = 7$", "$pOH = 1$"), [IZGARA])
    assert len(uyarilar) == 1 and "satır 3, sütun 3" in uyarilar[0]["alinti"]


def test_boyutu_farkli_tablo_satir_satir_denetlenir():
    # Model, kaynakta ayrı satır olan alt başlığı atmış: boyut tutmaz, satırlar yine kaynak satırlarıyla eşleşmeli.
    izgara = [["Ad", "x", "y"], ["Koordinatlar", "", ""], ["A", "1", "2"], ["B", "3", "4"]]
    dogru = [["Ad", "x", "y"], ["A", "1", "2"], ["B", "3", "4"]]
    assert tablo_farklari(dogru, izgara) == {"yontem": "satir", "denetlenen": 9, "farklar": []}
    kaymis = [["Ad", "x", "y"], ["A", "1", "4"], ["B", "3", "2"]]
    sonuc = tablo_farklari(kaymis, izgara)
    assert sonuc["yontem"] == "satir" and [f[0] for f in sonuc["farklar"]] == [1, 2]


def test_kaynakta_karsiligi_olmayan_tablo_denetlenemedi_diye_bildirilir():
    assert tabloyu_esle(markdown_tablolari(TABLO)[0], [[["Bambaşka", "bir"], ["tablo", "içeriği"]]]) is None
    uyarilar, ozet = sayfa_tablo_uyarilari(TABLO, [])
    assert [u["tur"] for u in uyarilar] == ["tablo_denetlenemedi"] and ozet["denetlenen"] == 0
    assert sayfa_tablo_uyarilari("Tablosuz sayfa.", [IZGARA])[0] == []


def test_izgara_yalnizca_dogrulanmis_docling_tablosundan_kurulur():
    def tablo(sayfa, hucreler, satir=1, sutun=2):
        return {"prov": [{"page_no": sayfa}], "data": {"num_rows": satir, "num_cols": sutun, "table_cells": [
            {"start_row_offset_idx": i, "start_col_offset_idx": j, "text": m} for i, j, m in hucreler]}}

    yapi = {"tables": [tablo(1, [(0, 0, "a"), (0, 1, "b")]), tablo(2, [(0, 0, "c"), (0, 1, "d")]),
                       tablo(2, [], satir=0, sutun=0)]}
    rapor = {"tables": [{"index": 0, "validation": {"mismatched_cells": []}},
                        {"index": 1, "validation": {"mismatched_cells": [3]}},
                        {"index": 2, "source_image_fallback": True, "validation": {"mismatched_cells": [-2]}}]}
    izgaralar, kullanilamayan = kaynak_izgaralari(yapi, rapor)
    assert izgaralar == {1: [[["a", "b"]]]} and kullanilamayan == {2: 2}
    assert kaynak_izgaralari({}, {}) == ({}, {})


# ---------- Font onarımı görsel yolda ----------

def test_cozulen_font_karakterleri_kaynak_metne_uygulaninca_kelimeler_dogrulanir():
    """Gömülü fonttan çözülen özel alan karakterleri metin katmanına uygulanmazsa, modelin doğru okuduğu
    kelimeler kaynakta bulunamaz ve "doğrulanamayan kelime" olarak işaretlenir (guclendir bunu uygular)."""
    from app.guclendirme import kelimeleri_duzelt

    harita = str.maketrans({"": "ı", "": "ç", "": "ü", "": "ş"})
    ham = ("Basn, birim yzeye etki eden dik kuvvettir. Kuvvet aynyken yzey alan "
           "kldke basn artar. Kat cisimler arlklar "
           "nedeniyle bulunduklar yzeye basn uygular.").replace("", "ğ")
    okunan = ("Basınç, birim yüzeye etki eden dik kuvvettir. Kuvvet aynıyken yüzey alanı küçüldükçe basınç artar. "
              "Katı cisimler ağırlıkları nedeniyle bulundukları yüzeye basınç uygular.")

    _, _, onarimsiz = kelimeleri_duzelt(okunan, ham, okunan)
    _, _, onarimli = kelimeleri_duzelt(okunan, ham.translate(harita), okunan)

    assert len(onarimsiz) >= 8
    assert onarimli == []


# ---------- Tablo: kelime konumları ve ikinci okuma ----------

def _kelimeler(izgara, x0=50.0, y0=700.0, dx=120.0, dy=20.0):
    """Izgaradaki her hücre için o hücrenin konumunda tek kelimelik kutu (PDF koordinatı: y yukarı artar)."""
    return [(metin, x0 + j * dx, y0 - i * dy, x0 + j * dx + 8 * len(metin), y0 - i * dy + 10)
            for i, satir in enumerate(izgara) for j, metin in enumerate(satir) if metin]


KONUM_TABLOSU = [["Nokta", "x", "y"], ["Ankara", "12", "34"], ["Bursa", "56", "78"], ["Konya", "90", "21"]]


def test_konum_denetimi_dogru_tabloyu_gecirir_yer_degisimini_ve_yanlis_okumayi_yakalar():
    from app.kaynak_denetimi import konum_denetimi

    kelimeler = _kelimeler(KONUM_TABLOSU) + [("Sayfadaki", 50, 500, 110, 510), ("başka", 120, 500, 150, 510), ("metin", 160, 500, 190, 510)]
    assert konum_denetimi(KONUM_TABLOSU, kelimeler) == {"yontem": "konum", "denetlenen": 12, "farklar": []}

    yatay = [list(s) for s in KONUM_TABLOSU]; yatay[1][1], yatay[1][2] = yatay[1][2], yatay[1][1]
    assert [(f[0], f[1]) for f in konum_denetimi(yatay, kelimeler)["farklar"]] == [(1, 1), (1, 2)]
    dikey = [list(s) for s in KONUM_TABLOSU]; dikey[1][2], dikey[2][2] = dikey[2][2], dikey[1][2]
    assert [(f[0], f[1]) for f in konum_denetimi(dikey, kelimeler)["farklar"]] == [(1, 2), (2, 2)]
    yanlis = [list(s) for s in KONUM_TABLOSU]; yanlis[3][1] = "99"
    assert konum_denetimi(yanlis, kelimeler)["farklar"] == [(3, 1, "99", "kaynakta bulunamadı")]
    # Metin katmanı bozuksa bulunamayan hücre hata sayılmaz.
    assert konum_denetimi(yanlis, kelimeler, bozuk_kaynak=True)["farklar"] == []


def test_konum_denetimi_metin_katmani_yoksa_ya_da_duzen_izgara_degilse_karar_vermez():
    from app.kaynak_denetimi import konum_denetimi

    assert konum_denetimi(KONUM_TABLOSU, []) is None
    assert konum_denetimi(KONUM_TABLOSU, [("ilgisiz", 10, 10, 50, 20), ("kelimeler", 60, 10, 120, 20)]) is None
    # Model düz metni iki sütunlu tabloya çevirmiş: ikinci hücre sayfada satır boyunca akıyor.
    tablo = [["Asitler", "(zayıf bazların eşlenik asitleri ile çapı küçük katyonlar)"], ["Bazlar", "(eşlenik bazlar)"]]
    kelimeler = [("Asitler", 50, 700, 90, 710), ("(zayıf", 95, 700, 125, 710), ("bazların", 130, 700, 170, 710),
                 ("eşlenik", 175, 700, 210, 710), ("asitleri", 215, 700, 250, 710), ("ile", 255, 700, 265, 710),
                 ("çapı", 270, 700, 290, 710), ("küçük", 50, 688, 80, 698), ("katyonlar)", 85, 688, 130, 698),
                 ("Bazlar", 50, 660, 85, 670), ("(eşlenik", 90, 660, 130, 670), ("bazlar)", 135, 660, 170, 670)]
    assert konum_denetimi(tablo, kelimeler) is None


def test_tablo_kanit_zinciri_izgara_konum_ikinci_okuma():
    md = "| Nokta | x | y |\n|---|---|---|\n| Ankara | 12 | 34 |\n| Bursa | 56 | 78 |\n| Konya | 90 | 21 |\n"
    # Kaynak ızgarası yok, kelime konumları var: konumla denetlenir.
    uyarilar, ozet = sayfa_tablo_uyarilari(md, [], _kelimeler(KONUM_TABLOSU))
    assert uyarilar == [] and ozet["konum"] == 1 and ozet["denetlenemeyen"] == 0
    # Metin katmanı da yok: ikinci okumayla hücre hücre karşılaştırılır.
    uyarilar, ozet = sayfa_tablo_uyarilari(md, [], [], False, [KONUM_TABLOSU])
    assert uyarilar == [] and ozet["okuma"] == 1
    farkli = [list(s) for s in KONUM_TABLOSU]; farkli[2][1] = "58"
    uyarilar, _ = sayfa_tablo_uyarilari(md, [], [], False, [farkli])
    assert [u["tur"] for u in uyarilar] == ["tablo_okuma_farki"] and "satır 3, sütun 2" in uyarilar[0]["alinti"]
    # Hiçbir kanıt yoksa tablo "denetlenemedi" diye bildirilir.
    assert [u["tur"] for u in sayfa_tablo_uyarilari(md, [], [])[0]] == ["tablo_denetlenemedi"]


def test_unicode_alt_ust_simge_latex_ile_ayni_sayilir():
    from app.kaynak_denetimi import hucre_dizisi

    assert hucre_dizisi("$H^+$ veren asit: $NH_4^+$") == hucre_dizisi("H⁺ veren asit: NH₄⁺")
