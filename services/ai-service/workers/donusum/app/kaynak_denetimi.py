"""Görsel modelin yazdığı formül ve tabloları PDF'in kendisiyle karşılaştıran denetimler.

Hiçbiri metni değiştirmez; yalnızca inceleme uyarısı üretir. Üç bağımsız kanıt kullanılır:
- PDF'in metin katmanı (formüldeki harf ve rakamlar kaynakta aynı sırayla geçiyor mu),
- sayfanın ikinci, bağımsız formül okuması (iki okuma simge simge aynı mı),
- Docling'in tablo hücreleri ve hücre konumlarındaki kaynak metin (model hücreleri doğru yere yazmış mı).

Bunlar kaynakla uyum denetimidir; formülün matematiksel doğruluğunu kanıtlamaz.
"""
import difflib
import re

_YUNAN = {
    "alpha": "α", "beta": "β", "gamma": "γ", "delta": "δ", "epsilon": "ϵ", "varepsilon": "ε", "zeta": "ζ",
    "eta": "η", "theta": "θ", "vartheta": "ϑ", "iota": "ι", "kappa": "κ", "lambda": "λ", "mu": "μ", "nu": "ν",
    "xi": "ξ", "pi": "π", "rho": "ρ", "sigma": "σ", "tau": "τ", "upsilon": "υ", "phi": "ϕ", "varphi": "φ",
    "chi": "χ", "psi": "ψ", "omega": "ω", "Gamma": "Γ", "Delta": "Δ", "Theta": "Θ", "Lambda": "Λ", "Xi": "Ξ",
    "Pi": "Π", "Sigma": "Σ", "Phi": "Φ", "Psi": "Ψ", "Omega": "Ω", "ell": "ℓ", "infty": "∞",
}
# Harf olarak okunan işlev adları kaynakta da harfle yazılır.
_ISLEVLER = frozenset(("sin", "cos", "tan", "cot", "sec", "csc", "log", "ln", "lim", "max", "min", "exp", "arcsin",
                       "arccos", "arctan", "det", "mod", "gcd"))
# İçeriği kaynakta harf olarak geçen sarmalayıcılar: komut atılır, içerik kalır.
_SARMALAYICI = re.compile(r"\\(?:text|textbf|textit|textrm|mathrm|mathbf|mathit|mathsf|mathbb|mathcal|operatorname|"
                          r"boldsymbol|vec|overrightarrow|overline|bar|hat|tilde|dot|ddot|underline|left|right|"
                          r"displaystyle|textstyle|mbox|hbox|pmb|bm)(?![A-Za-z])")
# İki boyutlu yerleşim: metin katmanındaki okuma sırası formülün yazılış sırasıyla aynı olmayabilir.
_IKI_BOYUTLU = re.compile(r"\\(?:frac|dfrac|tfrac|sqrt|binom|over|begin|end|sum|int|prod|lim|underset|overset|"
                          r"stackrel|underbrace|overbrace|substack|cases|matrix|atop|choose|root)(?![A-Za-z])|\\\\")
_KOMUT = re.compile(r"\\([A-Za-z]+)")
_FORMUL = re.compile(r"\$\$(.+?)\$\$|(?<![\\$])\$(?!\s)([^$\n]+?)(?<!\s)\$", re.S)
_HARF_RAKAM = re.compile(r"[^\W_]", re.UNICODE)
# Metin katmanında aynı simgenin farklı kod noktaları.
_ESITLE = str.maketrans({"∆": "Δ", "µ": "μ", "Ω": "Ω", "ε": "ϵ", "φ": "ϕ", "²": "2", "³": "3", "¹": "1"})
# Bir harfin karesi ya da küpü (km^2, r^3): metin katmanında üs çoğu kez ayrı bir simge fontundan gelir ve
# bozuk çıkabilir. Bu üsler "yumuşak" sayılır: metin katmanı bozuksa çözülemeyen bir karakterle de eşleşebilir.
_YUMUSAK_US = re.compile(r"(?<=[A-Za-z}])\s*\^\s*\{?\s*([23])\s*\}?")
_YUMUSAK = "\x01"

EN_KISA_DIZI = 2
# Metin katmanında çözülemeyen karakter: özel alan, yer tutucu ya da simge fontundan kalan işaretler.
_BOZUK_KAYNAK = re.compile(r"[\ue000-\uf8ff\ufffd¶¢†]")


def _komutlari_coz(latex: str) -> str:
    """Yunan harflerini karaktere, işlev adlarını harfe çevirir; sarmalayıcıları ve kalan komutları atar."""
    metin = _SARMALAYICI.sub(" ", latex)

    def coz(eslesme):
        ad = eslesme.group(1)
        return _YUNAN.get(ad) or (ad if ad in _ISLEVLER else " ")

    return _KOMUT.sub(coz, metin)


def harf_rakam_dizisi(metin: str) -> str:
    """Karşılaştırma için yalnızca harf ve rakamlar, sırasıyla (işaretler, boşluklar ve biçim atılır).

    Metin katmanında üs ve alt simgeler düz yazılır ve eksi gibi işaretler çoğu fontta bozuk gelir; bu yüzden
    yalnızca harf ve rakam sırası güvenilir kanıttır: "$H_3O^+$" ile "H 3 O +" aynı diziyi ("H3O") verir.
    """
    return "".join(_HARF_RAKAM.findall(metin.translate(_ESITLE)))


def formul_dizisi(latex: str) -> str:
    return harf_rakam_dizisi(_komutlari_coz(latex))


def dogrusal_mi(latex: str) -> bool:
    """Formül tek satırda soldan sağa mı yazılıyor (kesir, kök, matris gibi iki boyutlu yapı yok mu)."""
    return not _IKI_BOYUTLU.search(latex)


def formuller(markdown: str) -> list[str]:
    return [(a or b).strip() for a, b in _FORMUL.findall(markdown)]


def satir_ici_formuller(markdown: str) -> list[str]:
    return [b.strip() for a, b in _FORMUL.findall(markdown) if b]


# Formülü parçalara ayıran ilişki ve ok simgeleri. Metin katmanında oklar çoğu fontta başka bir harfe
# (ø, † gibi) eşlenir; iki yanı ayrı ayrı aranırsa bu bozukluk karşılaştırmayı etkilemez.
_AYIRAC = re.compile(r"\\(?:rightleftharpoons|leftrightarrow|rightarrow|leftarrow|longrightarrow|Rightarrow|implies|iff|to|"
                     r"leq|geq|neq|approx|le|ge|ne|sim|equiv|quad|qquad)(?![A-Za-z])|[=<>,;]")


_SATIR_ICI = re.compile(r"(?<![\\$])\$(?!\s)([^$\n]+?)(?<!\s)\$(?!\$)")
_ONCEKI_KELIME = re.compile(r"([^\W\d_]{2,})[ \t]*$", re.UNICODE)
_SONRAKI_KELIME = re.compile(r"[ \t]*([^\W\d_]{2,})", re.UNICODE)


def formul_kaynak_farklari(markdown: str, kaynak: str) -> list[dict]:
    """Cümle içi formülün harf ve rakam sırası kaynağın metin katmanında geçmiyorsa işaretler.

    Model bir alt simgeyi, üssü ya da harfi yanlış okuduysa ("H_3O" yerine "H_2O", "10^{-7}" yerine "10^{-1}")
    formül derlenir ama kaynakla uyuşmaz; bu denetim onu yakalar. Kapsam bilerek dardır:
    - Yalnızca cümle içi ($...$) formüller: metin katmanı akan metinde okuma sırasındadır. Ayrı satırdaki
      formüllerde alt ve üst simgeler metin katmanına sırasız düşebildiği için onlar iki okumanın
      karşılaştırılmasına bırakılır (bkz. okuma_farklari).
    - Yalnızca tek satırlık formüller (kesir, kök, matris yok).
    - Formül eşitlik ve ok simgelerinden parçalara ayrılır; her parça kaynakta aranır.
    - Komşu kelime çapası: formülün hemen önündeki ve ardındaki kelime de aramaya katılır ("$NH_3$ zayıf" için
      "NH3zayıf" aranır). Böylece kaynağın başka bir yerinde geçen bir ifadeyle karışan hata ("$NH_4$ zayıf") ve
      tek harflik değişkenlerdeki hata ("$m$ cismin" yerine "$n$ cismin") da yakalanır. Çapa yalnızca komşu kelime
      kaynakta geçiyorsa kullanılır; iki çapadan birinin tutması yeterlidir (satır düzeni farklı olabilir).
    - Metin katmanındaki çözülemeyen karakterler (simge fontu yanlış eşlenmiş: Δ yerine "¢" gibi) joker sayılır:
      formüldeki bir Yunan harfinin yerini tutabilir ya da (vektör oku, eksi işareti gibi) hiçbir harfe karşılık
      gelmeyebilir. Bozuk font boş yere uyarı üretmez; buna karşılık böyle sayfalarda Yunan harfi hataları
      gözden kaçabilir (benzeyen simgeler ayrıca simge_farklari ile denetlenir).
    """
    hazir = _BOZUK_KAYNAK.sub(" \x00 ", kaynak.translate(_ESITLE))
    kaynak_dizisi = "".join(re.findall(r"[^\W_]|\x00", hazir, re.UNICODE))
    if not kaynak_dizisi.replace("\x00", ""):
        return []
    jokerli = "\x00" in kaynak_dizisi

    def var_mi(dizi: str) -> bool:
        if not jokerli:
            return dizi.replace(_YUMUSAK, "") in kaynak_dizisi
        # Her karakterin arasına isteğe bağlı joker; ASCII olmayan harf ve yumuşak üs jokerle de eşleşebilir.
        # Eşleşmenin en az bir karakteri gerçek olmalı: yan yana duran iki bozuk karakter her formüle uyardı.
        parcalar, yumusak = [], False
        for c in dizi:
            if c == _YUMUSAK:
                yumusak = True
                continue
            parcalar.append(f"(?:{re.escape(c)}|\x00)" if yumusak or not c.isascii() else re.escape(c))
            yumusak = False
        desen = "\x00?".join(parcalar)
        return any(e.group(1).strip("\x00") for e in re.finditer(f"(?=({desen}))", kaynak_dizisi))

    def capa(eslesme) -> str | None:
        kelime = harf_rakam_dizisi(eslesme.group(1)) if eslesme else ""
        return kelime if kelime and var_mi(kelime) else None

    bulunamayan: list[str] = []
    for eslesme in _SATIR_ICI.finditer(markdown):
        formul = eslesme.group(1).strip()
        if not dogrusal_mi(formul) or formul in bulunamayan:
            continue
        isaretli = _YUMUSAK_US.sub(lambda e: _YUMUSAK + e.group(1), formul)
        parcalar = ["".join(re.findall(r"[^\W_]|\x01", _komutlari_coz(p).translate(_ESITLE), re.UNICODE))
                    for p in _AYIRAC.split(isaretli)]
        parcalar = [p for p in parcalar if p.replace(_YUMUSAK, "")]
        if not parcalar:
            continue
        onceki = capa(_ONCEKI_KELIME.search(markdown[max(0, eslesme.start() - 40):eslesme.start()]))
        sonraki = capa(_SONRAKI_KELIME.match(markdown[eslesme.end():eslesme.end() + 40]))
        # Önce formülün tamamı tek dizi olarak aranır (parçalar kaynakta art ardadır); çapa varsa çapayla.
        butun = "".join(parcalar)
        butun_adaylari = ([onceki + butun] if onceki else []) + ([butun + sonraki] if sonraki else [])
        if any(var_mi(a) for a in butun_adaylari) or (
                not butun_adaylari and len(butun.replace(_YUMUSAK, "")) >= EN_KISA_DIZI and var_mi(butun)):
            continue
        # Bütün olarak bulunamadıysa (ok simgesi metin katmanında başka bir harfe dönmüş olabilir) parça parça.
        uygun = True
        for sira, parca in enumerate(parcalar):
            capali = []
            if sira == 0 and onceki:
                capali.append(onceki + parca)
            if sira == len(parcalar) - 1 and sonraki:
                capali.append(parca + sonraki)
            if capali:
                uygun = any(var_mi(d) for d in capali)
            elif len(parca.replace(_YUMUSAK, "")) >= EN_KISA_DIZI:
                uygun = var_mi(parca)
            if not uygun:
                break
        if not uygun:
            bulunamayan.append(formul)
    if not bulunamayan:
        return []
    return [{"tur": "formul_kaynakta_yok", "alinti": " ; ".join(f"${f}$" for f in bulunamayan[:6])[:300],
             "metin": f"Bu sayfadaki {len(bulunamayan)} cümle içi formülün harf ve rakamları kaynağın metin katmanında "
                      "bu sırayla geçmiyor; bir alt simge, üs ya da harf yanlış okunmuş olabilir. Kaynakla karşılaştırın."}]


def denetlenebilir_formul_sayisi(markdown: str) -> int:
    return sum(1 for f in satir_ici_formuller(markdown) if dogrusal_mi(f)
               and any(len(formul_dizisi(p)) >= EN_KISA_DIZI for p in _AYIRAC.split(f)))


# ---------------------------------------------------------------------------
# İki bağımsız okumanın simge simge karşılaştırması
# ---------------------------------------------------------------------------

_BICIM = re.compile(r"\\(?:mathrm|mathbf|mathit|mathsf|text|textbf|textrm|operatorname|boldsymbol|left|right|"
                    r"displaystyle|textstyle|quad|qquad|limits|nolimits|,|;|!|:| )(?![A-Za-z])")
_SIMGE = re.compile(r"\\[A-Za-z]+|\\.|[^\s{}]")


def formul_simgeleri(latex: str, metinsiz: bool = False) -> list[str]:
    """Formülün anlam taşıyan simgeleri, sırasıyla. Yazı tipi, boşluk ve süslü parantez farkları sayılmaz.

    metinsiz=True ise \\text{…} içindeki yazı da atılır (bir okuma "olur." gibi sözleri formüle katmış olabilir).
    """
    sade = re.sub(r"\\text\s*\{[^{}]*\}", "", latex) if metinsiz else latex
    sade = _BICIM.sub("", sade).replace(r"\dfrac", r"\frac").replace(r"\tfrac", r"\frac")
    sade = re.sub(r"\\(?:to|longrightarrow)(?![A-Za-z])", r"\\rightarrow", sade)
    sade = re.sub(r"\\(ne|le|ge)(?![A-Za-z])", r"\\\1q", sade)
    sade = sade.replace(r"\prime", "'").replace("^{'}", "'").replace("^'", "'").replace(r"\times", r"\cdot")
    return _SIMGE.findall(sade)


def simge_farki(ilk: str, ikinci: str) -> tuple[str, str] | None:
    """İki okuma simge simge aynıysa None; değilse ilk farkın iki okumadaki karşılığı.

    Açıklama yazısı bir okumada formülün içinde, ötekinde dışında kalmış olabilir; bu yüzden yazılar hem
    sayılarak hem atılarak karşılaştırılır ve ikisinden biri aynıysa fark sayılmaz.
    """
    if any(formul_simgeleri(ilk, m) == formul_simgeleri(ikinci, m) for m in (False, True)):
        return None
    a, b = formul_simgeleri(ilk, True), formul_simgeleri(ikinci, True)
    kisa, uzun = (a, b) if len(a) <= len(b) else (b, a)
    if kisa and uzun[:len(kisa)] == kisa and ("\\text" in ilk + ikinci or "\\mathrm" in ilk + ikinci):
        return None  # Uzun okuma, formülün ardındaki açıklamayı ("25 °C sıcaklıkta" gibi) formüle katmış.
    for etiket, a1, a2, b1, b2 in difflib.SequenceMatcher(None, a, b, autojunk=False).get_opcodes():
        if etiket != "equal":
            return "".join(a[a1:a2]) or "(yok)", "".join(b[b1:b2]) or "(yok)"
    return None


def okuma_farklari(ilk: list[str], ikinci: list[str], benzerlik_esigi: float = 0.6) -> list[dict]:
    """Birbirine çok benzeyen ama simge simge aynı olmayan okumaları işaretler.

    Mevcut denetim (formulleri_karsilastir) yalnızca benzerliği %90'ın altında kalan formülleri işaretler; bir
    formülde tek bir üssün ya da harfin farklı okunması bu eşiği aşar ve fark edilmez. Burada tam o durum yakalanır:
    ikinci okumada karşılığı bulunan (simgelerinin en az benzerlik_esigi kadarı ortak) ama en az bir simgesi farklı
    olan formül. Karşılığı hiç bulunmayan formül burada işaretlenmez; o, mevcut denetimin işidir. İkisinin de
    işaretlediği formül çağıran tarafta tek uyarıya indirilir.
    """
    adaylar = [parca.strip() for formul in ikinci for parca in {formul, *re.split(r"\\\\", formul)} if parca.strip()]
    uyarilar = []
    for formul in ilk:
        simgeler = formul_simgeleri(formul)
        if not simgeler:
            continue
        en_iyi, benzerlik = None, 0.0
        for aday in adaylar:
            oran = max(difflib.SequenceMatcher(None, formul_simgeleri(formul, m), formul_simgeleri(aday, m),
                                               autojunk=False).ratio() for m in (False, True))
            if oran > benzerlik:
                en_iyi, benzerlik = aday, oran
        if en_iyi is None or benzerlik < benzerlik_esigi:
            continue  # Karşılığı yok: mevcut "formul_uyusmazligi" denetimi işaretler.
        fark = simge_farki(formul, en_iyi)
        if fark:
            uyarilar.append({"tur": "formul_simge_farki", "alinti": formul.strip()[:300],
                             "metin": "Bu formülün iki bağımsız okuması bir simgede ayrışıyor "
                                      f"(ilk okuma: {fark[0][:40]}, ikinci okuma: {fark[1][:40]}); kaynakla karşılaştırın. "
                                      f"İkinci okuma: {en_iyi[:160]}"})
    return uyarilar


# ---------------------------------------------------------------------------
# Tablolar
# ---------------------------------------------------------------------------

_TABLO_SATIRI = re.compile(r"^\s*\|.*\|\s*$")
_AYIRICI = re.compile(r"^\s*\|?\s*:?-{2,}:?\s*(?:\|\s*:?-{2,}:?\s*)*\|?\s*$")


def markdown_tablolari(markdown: str) -> list[list[list[str]]]:
    """Markdown'daki tablolar; her tablo satır listesi, her satır hücre metinleri (ayırıcı satır hariç)."""
    tablolar, tablo = [], []
    for satir in markdown.splitlines() + [""]:
        if _TABLO_SATIRI.match(satir):
            if not _AYIRICI.match(satir):
                govde = satir.strip()[1:-1]
                tablo.append([h.strip() for h in re.split(r"(?<!\\)\|", govde)])
        elif tablo:
            tablolar.append(tablo)
            tablo = []
    return tablolar


_HUCRE_SIMGESI = re.compile(r"[^\W_]|[<>=+]", re.UNICODE)


_ALT_UST = str.maketrans("₀₁₂₃₄₅₆₇₈₉⁰¹²³⁴⁵⁶⁷⁸⁹⁺₊", "01234567890123456789++")


def hucre_dizisi(metin: str) -> str:
    """Hücre metninin karşılaştırma dizisi: Markdown ve LaTeX biçimi atılmış, küçük harfli harf-rakam sırası.

    Harf ve rakamlara ek olarak <, >, = ve + da sayılır: bunlar metin katmanında sağlam gelir ve "pH < 7" ile
    "pH > 7" gibi yalnızca işaretiyle ayrışan hücreleri ayırt etmek için gerekir. Eksi işareti çoğu fontta bozuk
    geldiği için sayılmaz.
    """
    metin = re.sub(r"<br\s*/?>", " ", metin)
    metin = re.sub(r"\\(lt|gt)(?![A-Za-z])", lambda e: "<" if e.group(1) == "lt" else ">", metin)
    # İkinci okuma ya da metin katmanı alt/üst simgeyi Unicode karakteriyle verebilir (NH₄⁺); LaTeX'tekiyle eşitlenir.
    cozulmus = _komutlari_coz(metin).translate(_ESITLE).translate(_ALT_UST)
    return "".join(_HUCRE_SIMGESI.findall(cozulmus)).replace("İ", "i").replace("I", "ı").lower().replace("ı", "i")


def tablo_farklari(tablo: list[list[str]], kaynak_izgarasi: list[list[str]]) -> dict:
    """Modelin yazdığı tabloyu, kaynağın hücre ızgarasıyla karşılaştırır.

    kaynak_izgarasi: Docling'in bulduğu satır ve sütunlar; her hücrede PDF'in o hücre konumundaki metni.
    Boyutlar aynıysa hücre hücre karşılaştırılır (kaymış ya da yer değiştirmiş hücre yakalanır). Farklıysa
    (model başlık satırını birleştirmiş, boş satırı atmış olabilir) satır satır karşılaştırılır: modelin her
    satırının dolu hücreleri, kaynağın tek bir satırında aynı sırayla bulunmalıdır.
    Döndürür: {"yontem": "hucre" | "satir", "denetlenen": n, "farklar": [(satır, sütun, model, kaynak)]}
    """
    model = [[hucre_dizisi(h) for h in satir] for satir in tablo]
    kaynak = [[hucre_dizisi(h) for h in satir] for satir in kaynak_izgarasi]
    # Tamamen boş satırlar (model bir alt başlığı ayrı satıra almış olabilir) karşılaştırmaya girmez.
    dolu_model = [(i, s) for i, s in enumerate(model) if any(s)]
    dolu_kaynak = [s for s in kaynak if any(s)]
    farklar: list[tuple[int, int, str, str]] = []
    ayni_boyut = len(dolu_model) == len(dolu_kaynak) and all(
        len(s) == len(k) for (_, s), k in zip(dolu_model, dolu_kaynak))
    if ayni_boyut:
        denetlenen = 0
        for (i, satir), kaynak_satiri in zip(dolu_model, dolu_kaynak):
            for j, (m, k) in enumerate(zip(satir, kaynak_satiri)):
                denetlenen += 1
                if m != k:
                    farklar.append((i, j, tablo[i][j], kaynak_satiri[j]))
        return {"yontem": "hucre", "denetlenen": denetlenen, "farklar": farklar}

    denetlenen = 0
    for i, satir in dolu_model:
        hucreler = [(j, h) for j, h in enumerate(satir) if h]
        denetlenen += len(hucreler)
        bulundu = False
        for kaynak_satiri in dolu_kaynak:
            birlesik, konum = "".join(kaynak_satiri), 0
            for _, h in hucreler:
                yer = birlesik.find(h, konum)
                if yer < 0:
                    break
                konum = yer + len(h)
            else:
                bulundu = True
                break
        if not bulundu:
            j, h = hucreler[0]
            farklar.append((i, -1, " | ".join(tablo[i]), ""))
    return {"yontem": "satir", "denetlenen": denetlenen, "farklar": farklar}


def tabloyu_esle(tablo: list[list[str]], izgaralar: list[list[list[str]]]) -> int | None:
    """Modelin tablosuna içerik olarak en çok benzeyen kaynak tablosunun sırası; yeterince benzeyen yoksa None."""
    dizi = "".join(hucre_dizisi(h) for satir in tablo for h in satir)
    if not dizi:
        return None
    en_iyi, oran = None, 0.0
    for sira, izgara in enumerate(izgaralar):
        kaynak = "".join(hucre_dizisi(h) for satir in izgara for h in satir)
        if not kaynak:
            continue
        # Hızlı ve sıradan bağımsız benzerlik: ortak beşli harf dizilerinin oranı.
        def besliler(m):
            return {m[i:i + 5] for i in range(max(1, len(m) - 4))}
        a, b = besliler(dizi), besliler(kaynak)
        benzerlik = len(a & b) / max(1, min(len(a), len(b)))
        if benzerlik > oran:
            en_iyi, oran = sira, benzerlik
    return en_iyi if oran >= 0.5 else None


def _fark_uyarisi(sonuc: dict, tablo: list[list[str]]) -> dict:
    ornekler = []
    for i, j, m, k in sonuc["farklar"][:4]:
        if sonuc["yontem"] == "konum":
            ornekler.append(f"satır {i + 1}, sütun {j + 1}: \"{m[:50]}\" ({k})")
        elif j >= 0:
            ornekler.append(f"satır {i + 1}, sütun {j + 1}: \"{m[:50]}\" ({'ikinci okumada' if sonuc['yontem'] == 'okuma' else 'kaynakta'}: \"{k[:50]}\")")
        else:
            ornekler.append(f"satır {i + 1}: \"{m[:80]}\"")
    birim = "satırı" if sonuc["yontem"] == "satir" else "hücresi"
    if sonuc["yontem"] == "okuma":
        return {"tur": "tablo_okuma_farki", "alinti": " ; ".join(ornekler)[:300],
                "metin": f"Bu tablonun {len(sonuc['farklar'])} {birim} iki bağımsız okumada farklı çıktı. Kaynakta metin "
                         "katmanı olmadığı için hangisinin doğru olduğu bilinmiyor; tabloyu kaynakla karşılaştırın."}
    aciklama = {"hucre": "hücreleri kaynaktaki konumlarıyla uyuşmuyor",
                "satir": "satırları kaynağın hiçbir satırıyla aynı sırada eşleşmiyor",
                "konum": "hücrelerinin sayfadaki yeri, tabloda yazıldıkları satır ve sütunla uyuşmuyor"}[sonuc["yontem"]]
    return {"tur": "tablo_hucre_uyusmazligi", "alinti": " ; ".join(ornekler)[:300],
            "metin": f"Bu tablonun {len(sonuc['farklar'])} {birim} kaynakla uyuşmuyor: {aciklama}. Hücre kaymış, yer "
                     "değiştirmiş ya da yanlış okunmuş olabilir; tabloyu kaynakla karşılaştırın."}


def sayfa_tablo_uyarilari(markdown: str, izgaralar: list[list[list[str]]], kelime_kutulari: list[tuple] | None = None,
                          bozuk_kaynak: bool = False, ikinci_tablolar: list[list[list[str]]] | None = None
                          ) -> tuple[list[dict], dict]:
    """Sayfadaki model tablolarını eldeki en güçlü kanıtla denetler. Sırayla:

    1. Docling'in doğrulanmış hücre ızgarası (hücre hücre ya da satır satır),
    2. hücre metinlerinin PDF'teki konumları (Docling tabloyu tanımadıysa; bkz. konum_denetimi),
    3. tablonun ikinci, bağımsız okuması (metin katmanı yoksa; iki okuma hücre hücre karşılaştırılır).
    Hiçbiri yoksa tablo için "denetlenemedi" uyarısı üretilir.
    Döndürür: (uyarılar, özet). Özet: {"tablo", "denetlenen", "hucre", "konum", "okuma", "denetlenemeyen"}.
    """
    tablolar = markdown_tablolari(markdown)
    ozet = {"tablo": len(tablolar), "denetlenen": 0, "hucre": 0, "konum": 0, "okuma": 0, "denetlenemeyen": 0}
    uyarilar: list[dict] = []
    for tablo in tablolar:
        sonuc = None
        sira = tabloyu_esle(tablo, izgaralar)
        if sira is not None:
            sonuc = tablo_farklari(tablo, izgaralar[sira])
            ozet["hucre"] += sonuc["yontem"] == "hucre"
        if sonuc is None and kelime_kutulari:
            sonuc = konum_denetimi(tablo, kelime_kutulari, bozuk_kaynak)
            ozet["konum"] += sonuc is not None
        if sonuc is None and ikinci_tablolar:
            sira = tabloyu_esle(tablo, ikinci_tablolar)
            if sira is not None:
                sonuc = {**tablo_farklari(tablo, ikinci_tablolar[sira])}
                sonuc["yontem"] = "okuma" if sonuc["yontem"] == "hucre" else sonuc["yontem"]
                if sonuc["yontem"] == "satir" and sonuc["farklar"]:
                    sonuc["yontem"] = "okuma"
                ozet["okuma"] += 1
        if sonuc is None:
            ozet["denetlenemeyen"] += 1
            continue
        ozet["denetlenen"] += 1
        if sonuc["farklar"]:
            uyarilar.append(_fark_uyarisi(sonuc, tablo))
    if ozet["denetlenemeyen"]:
        uyarilar.append({"tur": "tablo_denetlenemedi", "alinti": None,
                         "metin": f"Bu sayfadaki {ozet['denetlenemeyen']} tablo kaynakla karşılaştırılamadı (kaynakta tablo "
                                  "olarak tanınmadı, metin katmanı yok ve ikinci okumada karşılığı bulunamadı); "
                                  "hücrelerin yerini kaynakla kendiniz karşılaştırın."})
    return uyarilar, ozet


def denetlenemeyen_tablo_var_mi(markdown: str, izgaralar: list[list[list[str]]],
                                kelime_kutulari: list[tuple] | None = None) -> bool:
    """Sayfada, ne kaynak ızgarasıyla ne de kelime konumlarıyla denetlenebilen bir tablo var mı.

    Varsa çağıran taraf tabloları modele ikinci kez okutur (bkz. sayfa_tablo_uyarilari, 3. kanıt).
    """
    return sayfa_tablo_uyarilari(markdown, izgaralar, kelime_kutulari)[1]["denetlenemeyen"] > 0


def kaynak_izgaralari(yapi: dict, rapor: dict) -> tuple[dict[int, list[list[list[str]]]], dict[int, int]]:
    """Docling'in tablolarından sayfa başına hücre ızgaraları çıkarır.

    Yalnızca hücreleri PDF'teki konumlarıyla doğrulanmış tablolar (bkz. conversion_tables.inspect_pdf_table)
    kanıt sayılır; Docling'in kendisinin yanlış böldüğü bir tablo modelin tablosunu denetlemek için kullanılmaz.
    Döndürür: ({sayfa: [ızgara]}, {sayfa: kanıt sayılmayan tablo sayısı}).
    """
    izgaralar: dict[int, list[list[list[str]]]] = {}
    kullanilamayan: dict[int, int] = {}
    dogrulamalar = {t.get("index"): t for t in (rapor or {}).get("tables", []) if isinstance(t, dict)}
    try:
        tablolar = list((yapi or {}).get("tables", []))
    except AttributeError:
        return {}, {}
    for sira, tablo in enumerate(tablolar):
        try:
            sayfa = tablo["prov"][0]["page_no"]
            veri = tablo.get("data") or {}
            satir, sutun = int(veri.get("num_rows") or 0), int(veri.get("num_cols") or 0)
            dogrulama = dogrulamalar.get(sira, {})
            guvenilir = (satir > 0 and sutun > 0 and not dogrulama.get("source_image_fallback")
                         and not (dogrulama.get("validation") or {}).get("mismatched_cells"))
            if not guvenilir:
                kullanilamayan[sayfa] = kullanilamayan.get(sayfa, 0) + 1
                continue
            izgara = [["" for _ in range(sutun)] for _ in range(satir)]
            for hucre in veri.get("table_cells", []):
                i, j = hucre["start_row_offset_idx"], hucre["start_col_offset_idx"]
                if 0 <= i < satir and 0 <= j < sutun and not izgara[i][j]:
                    izgara[i][j] = hucre.get("text") or ""
            izgaralar.setdefault(sayfa, []).append(izgara)
        except (KeyError, IndexError, TypeError, ValueError):
            continue
    return izgaralar, kullanilamayan


EN_AZ_SATIR_ICI_SIMGE = 6


def _icinde_mi(kisa: list[str], uzun: list[str]) -> bool:
    """kisa, uzun'un içinde kesintisiz geçiyor mu."""
    n = len(kisa)
    return n > 0 and any(uzun[i:i + n] == kisa for i in range(len(uzun) - n + 1))


def satir_ici_okuma_farklari(ilk: list[str], ikinci: list[str], benzerlik_esigi: float = 0.75) -> list[dict]:
    """Cümle içi formülleri, sayfanın ikinci (bağımsız) formül okumasıyla simge simge karşılaştırır.

    Metin katmanı denetimi (formul_kaynak_farklari) kesirli ve köklü formülleri denetleyemez; bu denetim onları da
    kapsar. Boş alarmı önlemek için kapsam bilerek dardır:
    - Tek satırlık kısa formüller (EN_AZ_SATIR_ICI_SIMGE simgeden az: "x", "OH^-" gibi) denetlenmez. İkinci okuma
      onları çoğu kez listelemez ve en yakın aday başka bir iyon ya da değişken olur; onlar metin katmanı
      denetimine bırakılır. Kesirli ve köklü formüller kısa da olsa denetlenir.
    - Formül, ikinci okumadaki bir ifadenin içinde aynen geçiyorsa (ikinci okuma onu bir cümleyle ya da daha uzun
      bir eşitlikle birlikte yazmışsa) uyuşuyor sayılır.
    - Fark, yalnızca uzunluğu yakın (yarısı ile iki katı arası) ve simgelerinin en az benzerlik_esigi kadarı
      ortak olan bir aday varsa işaretlenir. İkinci okumada karşılığı hiç bulunmayan formül için uyarı üretilmez.
    Sayfa başına tek uyarı döner.
    """
    adaylar = [p.strip() for f in ikinci for p in {f, *re.split(r"\\\\", f)} if p.strip()]
    aday_simgeleri = [(a, formul_simgeleri(a, False), formul_simgeleri(a, True)) for a in adaylar]
    farklar: list[tuple[str, str]] = []
    gorulen: set[str] = set()
    for formul in ilk:
        if formul in gorulen:
            continue
        gorulen.add(formul)
        simgeler, yazisiz = formul_simgeleri(formul, False), formul_simgeleri(formul, True)
        if len(yazisiz) < EN_AZ_SATIR_ICI_SIMGE and dogrusal_mi(formul):
            continue
        if any(simge_farki(formul, a) is None or _icinde_mi(simgeler, s) or _icinde_mi(yazisiz, m)
               for a, s, m in aday_simgeleri):
            continue
        en_iyi, benzerlik = None, 0.0
        for aday, s, m in aday_simgeleri:
            if not len(yazisiz) / 2 <= len(m) <= len(yazisiz) * 2:
                continue
            oran = difflib.SequenceMatcher(None, yazisiz, m, autojunk=False).ratio()
            if oran > benzerlik:
                en_iyi, benzerlik = aday, oran
        if en_iyi is not None and benzerlik >= benzerlik_esigi:
            farklar.append((formul, en_iyi))
    if not farklar:
        return []
    ornekler = " ; ".join(f"${a}$ (ikinci okuma: ${b}$)" for a, b in farklar[:4])
    return [{"tur": "formul_simge_farki", "alinti": ornekler[:400],
             "metin": f"Bu sayfadaki {len(farklar)} cümle içi formülün iki bağımsız okuması bir simgede ayrışıyor; "
                      "kaynakla karşılaştırın."}]


# ---------------------------------------------------------------------------
# Tablo: kelime konumlarından denetim (Docling'in tablo saymadığı tablolar)
# ---------------------------------------------------------------------------

def _duz_dizi(metin: str) -> str:
    """Yalnızca harf ve rakamlar, küçük harfli (hücre ile kaynak kelimesini eşleştirmek için)."""
    return "".join(c for c in hucre_dizisi(metin) if c not in "<>=+")


def _kumele(degerler: list[float], kume_sayisi: int) -> list[int]:
    """Tek boyutlu değerleri, aralarındaki en büyük boşluklardan bölerek sıralı kümelere ayırır.

    Döndürür: her değerin küme sırası (küçükten büyüğe 0, 1, 2 …). Tablo satırları ya da sütunları arasındaki
    boşluk, aynı satırın/sütunun hücreleri arasındaki sapmadan büyüktür; en büyük (küme_sayisi - 1) boşluk sınırdır.
    """
    sirali = sorted(set(degerler))
    if kume_sayisi <= 1 or len(sirali) <= 1:
        return [0] * len(degerler)
    bosluklar = sorted(range(1, len(sirali)), key=lambda i: sirali[i] - sirali[i - 1], reverse=True)[:kume_sayisi - 1]
    sinirlar = sorted((sirali[i - 1] + sirali[i]) / 2 for i in bosluklar)
    return [sum(1 for s in sinirlar if d > s) for d in degerler]


def konum_denetimi(tablo: list[list[str]], kelime_kutulari: list[tuple], bozuk_kaynak: bool = False) -> dict | None:
    """Modelin tablosunu, hücre metinlerinin PDF'teki konumlarıyla denetler (kaynakta ızgara yoksa).

    kelime_kutulari: sayfanın metin katmanındaki kelimeler, okuma sırasıyla: (metin, sol, alt, sağ, üst); PDF
    koordinatlarında y yukarı doğru artar. Her hücrenin metni kelime dizisinde aranır ve kutusu bulunur. Sonra:
    - Aynı satıra yazılan hücreler PDF'te aynı yükseklikte, farklı satırdakiler farklı yükseklikte olmalı.
    - Aynı sütuna yazılan hücreler aynı hizada olmalı (yalnızca bütün hücreleri dolu satırlarda denetlenir; boş
      hücreli satırda model metni bir yana yaslamış olabilir).
    Bir hücre hem ortasına hem kenarına (üst/sol) göre kümelenir; ikisinden biri tutuyorsa yeri doğru sayılır
    (çok satırlı hücrelerde orta, komşularından farklı düşer).
    Metni kaynakta hiç bulunamayan hücre de farktır (yanlış okunmuş); metin katmanı bozuksa sayılmaz.
    None döner (tablo bu yolla denetlenemez) eğer:
    - hücrelerin %60'ından azı kaynakta bulunabiliyorsa (metin katmanı yok), ya da
    - kaynaktaki düzen ızgara değilse: çok sütunlu tabloda bir hücrenin metni bölgenin genişliğinin %60'ından
      fazlasını kaplıyorsa o metin sayfada satır boyunca akan bir paragraftır; model düz metni tabloya çevirmiştir
      ve hücre konumu karşılaştırması anlamsız olur.
    """
    diziler = [_duz_dizi(k[0]) for k in kelime_kutulari]
    birlesik, sahip = "", []
    for sira, dizi in enumerate(diziler):
        birlesik += dizi
        sahip.extend([sira] * len(dizi))
    if not birlesik:
        return None

    def kutu(bas: int, son: int) -> tuple[float, float, float, float]:
        kutular = [kelime_kutulari[i][1:5] for i in sorted(set(sahip[bas:son]))]
        return (min(k[0] for k in kutular), min(k[1] for k in kutular), max(k[2] for k in kutular), max(k[3] for k in kutular))

    hucreler = [(i, j, _duz_dizi(h)) for i, satir in enumerate(tablo) for j, h in enumerate(satir)]
    hucreler = [(i, j, d) for i, j, d in hucreler if d]
    if len(hucreler) < 2:
        return None
    adaylar: dict[tuple[int, int], list[tuple]] = {}
    for i, j, dizi in hucreler:
        yerler, konum = [], birlesik.find(dizi)
        while konum >= 0 and len(yerler) < 40:
            yerler.append(kutu(konum, konum + len(dizi)))
            konum = birlesik.find(dizi, konum + 1)
        adaylar[(i, j)] = yerler
    tekler = {h: y[0] for h, y in adaylar.items() if len(y) == 1}
    if sum(1 for y in adaylar.values() if y) < 0.6 * len(hucreler) or len(tekler) < 2:
        return None

    # Tablonun bölgesi: yeri kesin (tek) olan hücrelerin kapladığı alan, biraz genişletilmiş.
    sol, alt = min(k[0] for k in tekler.values()), min(k[1] for k in tekler.values())
    sag, ust = max(k[2] for k in tekler.values()), max(k[3] for k in tekler.values())
    pay_x, pay_y = max(20.0, (sag - sol) * 0.15), max(12.0, (ust - alt) * 0.15)

    def orta(k):
        return (k[0] + k[2]) / 2, (k[1] + k[3]) / 2

    yerler: dict[tuple[int, int], tuple] = dict(tekler)
    for (i, j), secenekler in adaylar.items():
        if (i, j) in yerler or not secenekler:
            continue
        icinde = [k for k in secenekler if sol - pay_x <= orta(k)[0] <= sag + pay_x and alt - pay_y <= orta(k)[1] <= ust + pay_y]
        if not icinde:
            continue
        # Aynı metin tabloda birkaç kez geçiyorsa (1, 2, 3 gibi), aynı satır ve sütundaki kesin hücrelere en yakını.
        satir_y = [orta(k)[1] for (a, _), k in tekler.items() if a == i]
        sutun_x = [orta(k)[0] for (_, b), k in tekler.items() if b == j]

        def uzaklik(k):
            x, y = orta(k)
            return ((abs(y - sum(satir_y) / len(satir_y)) if satir_y else 0.0) * 3
                    + (abs(x - sum(sutun_x) / len(sutun_x)) if sutun_x else 0.0))

        yerler[(i, j)] = min(icinde, key=uzaklik)

    satirlar = sorted({i for i, _ in yerler})
    sutunlar = sorted({j for _, j in yerler})
    genislik = max(k[2] for k in yerler.values()) - min(k[0] for k in yerler.values())
    if len(sutunlar) >= 2 and genislik > 0 and any(k[2] - k[0] > 0.6 * genislik for k in yerler.values()):
        return None
    anahtarlar = list(yerler)
    # PDF'te y yukarı doğru artar: en üstteki satır en büyük y'dir; sıra tersine çevrilir.
    satir_orta = _kumele([-orta(yerler[a])[1] for a in anahtarlar], len(satirlar))
    satir_ust = _kumele([-yerler[a][3] for a in anahtarlar], len(satirlar))
    sutun_orta = _kumele([orta(yerler[a])[0] for a in anahtarlar], len(sutunlar))
    sutun_sol = _kumele([yerler[a][0] for a in anahtarlar], len(sutunlar))
    dolu_satirlar = {i for i, satir in enumerate(tablo) if satir and all(_duz_dizi(h) for h in satir)}

    farklar: list[tuple[int, int, str, str]] = []
    for sira, (i, j) in enumerate(anahtarlar):
        beklenen_satir, beklenen_sutun = satirlar.index(i), sutunlar.index(j)
        satir_tamam = beklenen_satir in (satir_orta[sira], satir_ust[sira])
        sutun_tamam = i not in dolu_satirlar or beklenen_sutun in (sutun_orta[sira], sutun_sol[sira])
        if not (satir_tamam and sutun_tamam):
            farklar.append((i, j, tablo[i][j], "konumu farklı"))
    if not bozuk_kaynak:
        farklar += [(i, j, tablo[i][j], "kaynakta bulunamadı") for i, j, _ in hucreler if not adaylar[(i, j)]]
    return {"yontem": "konum", "denetlenen": len(yerler), "farklar": sorted(farklar)}
