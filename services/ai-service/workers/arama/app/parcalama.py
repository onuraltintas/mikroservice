"""Onaylı belge metnini (Markdown) arama parçalarına böler. Saf işlevler; hiçbir dış bağımlılığı yoktur.

KonuLab'in `chunking.py` dosyasından uyarlanmıştır. Farklar:
- Yalnızca Markdown işlenir; dönüşümün bıraktığı `<!-- sayfa: N -->` işaretlerinden her parçanın sayfası çıkarılır
  (öğrenciye "s. 3" diye kaynak göstermek için) ve işaretler metne alınmaz.
- Kısa bölümler atılmaz, bir sonraki bölümle birleştirilir: konu özetlerinde tek cümlelik tanımlar çoktur.
"""

import bisect
from dataclasses import dataclass, replace
import re

HEDEF_KARAKTER = 1_800
EN_FAZLA_KARAKTER = 2_400
EN_AZ_KARAKTER = 180

_BASLIK = re.compile(r"^(#{1,6})\s+(.+?)\s*$")
_SAYFA = re.compile(r"^\s*<!--\s*sayfa:\s*(\d+)\s*-->\s*$")
_YORUM = re.compile(r"<!--.*?-->", re.S)
_KOD = re.compile(r"^\s*```")
_TABLO_SATIRI = re.compile(r"^\s*\|.*\|\s*$", re.M)


@dataclass(frozen=True)
class Parca:
    baslik_yolu: tuple[str, ...]
    metin: str
    tur: str          # "aciklama" | "tablo" | "kod"
    satir_bas: int    # belgedeki 1 tabanlı satır aralığı (kaynak görüntüleyici için)
    satir_son: int
    sayfa_bas: int | None = None
    sayfa_son: int | None = None


def _tur(metin: str) -> str:
    if "```" in metin:
        return "kod"
    return "tablo" if len(_TABLO_SATIRI.findall(metin)) >= 2 else "aciklama"


def _buyuk_parcayi_bol(parca: Parca) -> list[Parca]:
    """Uzun bölümü paragraf (gerekirse cümle) sınırlarından böler. Tablo ve kod bölünmez."""
    if len(parca.metin) <= EN_FAZLA_KARAKTER or parca.tur != "aciklama":
        return [parca]
    cikti: list[Parca] = []
    tampon: list[str] = []
    uzunluk = 0
    satir = parca.satir_bas

    def bosalt() -> None:
        nonlocal tampon, uzunluk, satir
        metin = "\n\n".join(tampon).strip()
        tuketilen = sum(p.count("\n") + 2 for p in tampon)
        if metin:
            cikti.append(replace(parca, metin=metin, satir_bas=satir,
                                 satir_son=min(parca.satir_son, satir + max(tuketilen - 1, 0))))
        satir = min(parca.satir_son, satir + tuketilen)
        tampon, uzunluk = [], 0

    for paragraf in re.split(r"\n\s*\n", parca.metin):
        paragraf = paragraf.strip()
        if not paragraf:
            continue
        if tampon and uzunluk + len(paragraf) + 2 > HEDEF_KARAKTER:
            bosalt()
        if len(paragraf) > EN_FAZLA_KARAKTER:
            for cumle in re.split(r"(?<=[.!?])\s+", paragraf):
                if tampon and uzunluk + len(cumle) + 1 > HEDEF_KARAKTER:
                    bosalt()
                tampon.append(cumle)
                uzunluk += len(cumle) + 1
            continue
        tampon.append(paragraf)
        uzunluk += len(paragraf) + 2
    bosalt()
    return cikti or [parca]


def parcala(markdown: str) -> list[Parca]:
    """Başlık yapısını koruyarak belgeyi parçalara ayırır; her parça başlık yolunu ve sayfa aralığını taşır."""
    satirlar = markdown.splitlines()
    sayfalar: list[int | None] = []     # her satırın sayfası
    sayfa: int | None = None
    for satir in satirlar:
        eslesme = _SAYFA.match(satir)
        if eslesme:
            sayfa = int(eslesme.group(1))
        sayfalar.append(sayfa)

    parcalar: list[Parca] = []
    yigin: list[str] = []
    tampon: list[tuple[int, str]] = []   # (satır no, satır)
    bekleyen: Parca | None = None        # kendi başına parça olamayacak kadar kısa bölüm
    kod_icinde = False

    def bosalt() -> None:
        nonlocal tampon, bekleyen
        dolu = [(no, s) for no, s in tampon if s.strip()]
        tampon = []
        if not dolu:
            return
        metin = _YORUM.sub("", "\n".join(s for _, s in dolu)).strip()
        if not metin:
            return
        bas, son = dolu[0][0], dolu[-1][0]
        yol = tuple(yigin) or ("Giriş",)
        if bekleyen is not None:
            # Kısa bölüm, başlığıyla birlikte sonraki bölümün başına eklenir; hiçbir metin kaybolmaz.
            metin = f"{bekleyen.baslik_yolu[-1]}: {bekleyen.metin}\n\n{metin}"
            bas = bekleyen.satir_bas
            bekleyen = None
        parca = Parca(yol, metin, _tur(metin), bas, son, sayfalar[bas - 1], sayfalar[son - 1])
        if len(metin) < EN_AZ_KARAKTER:
            bekleyen = parca
        else:
            parcalar.extend(_buyuk_parcayi_bol(parca))

    for no, satir in enumerate(satirlar, start=1):
        if _KOD.match(satir):
            kod_icinde = not kod_icinde
            tampon.append((no, satir))
            continue
        if _SAYFA.match(satir) and not kod_icinde:
            continue
        baslik = _BASLIK.match(satir) if not kod_icinde else None
        if baslik:
            bosalt()
            duzey = len(baslik.group(1))
            yigin = yigin[: duzey - 1] + [baslik.group(2)]
        else:
            tampon.append((no, satir))
    bosalt()
    if bekleyen is not None and len(bekleyen.metin) >= 20:
        if parcalar and parcalar[-1].tur == "aciklama":
            son = parcalar[-1]
            parcalar[-1] = replace(son, metin=f"{son.metin}\n\n{bekleyen.baslik_yolu[-1]}: {bekleyen.metin}",
                                   satir_son=bekleyen.satir_son, sayfa_son=bekleyen.sayfa_son)
        else:
            parcalar.append(bekleyen)
    return parcalar


def token_sinirina_gore_bol(parcalar: list[Parca], sozcukleyici, en_fazla_token: int, ortusme: int = 48) -> list[Parca]:
    """Parçaları gömme modelinin gerçek token penceresine göre kayıpsız böler.

    Karakter uzunluğu yalnızca ilk yapısal bölme içindir. Token sınırı aşılırsa metin, sözcükleyicinin konum
    bilgisiyle kesilir; böylece model metnin sonunu sessizce kırpmaz. Örtüşme sınırdaki bağlamı korur.
    sozcukleyici: `transformers` sözcükleyicisi gibi çağrılabilen nesne (input_ids ve offset_mapping döndürür).
    """
    if en_fazla_token < 32:
        raise ValueError("Gömme için token bütçesi çok düşük.")
    ortusme = max(0, min(ortusme, en_fazla_token // 4))
    cikti: list[Parca] = []
    for parca in parcalar:
        baslik = " > ".join(parca.baslik_yolu) + "\n\n"
        butce = en_fazla_token - len(sozcukleyici(baslik, add_special_tokens=False).get("input_ids", [])) - 4
        if butce < 32:
            raise ValueError("Bölüm başlığı gömme token bütçesini aşıyor.")
        kodlu = sozcukleyici(parca.metin, add_special_tokens=False, return_offsets_mapping=True)
        tokenlar, konumlar = kodlu.get("input_ids", []), kodlu.get("offset_mapping", [])
        if len(tokenlar) <= butce or not konumlar:
            cikti.append(parca)
            continue
        bas = 0
        while bas < len(tokenlar):
            son = min(bas + butce, len(tokenlar))
            k_bas = konumlar[bas][0]
            k_son = konumlar[son - 1][1] if son < len(konumlar) else len(parca.metin)
            metin = parca.metin[k_bas:k_son]
            if metin.strip():
                cikti.append(replace(parca, metin=metin,
                                     satir_bas=parca.satir_bas + parca.metin[:k_bas].count("\n"),
                                     satir_son=min(parca.satir_son, parca.satir_bas + parca.metin[:k_son].count("\n"))))
            if son == len(tokenlar):
                break
            bas = son - ortusme
    return cikti


def _sade(metin: str) -> str:
    return " ".join(_YORUM.sub("", metin).split())


def satir_araliklarini_duzelt(parcalar: list[Parca], markdown: str) -> list[Parca]:
    """Her parçanın belgedeki satır ve sayfa aralığını metnin kendisinden bulur.

    Bölünen parçalarda (uzun bölüm, token sınırı) satır numarası hesapla tutturulamaz: boş satırlar ve yorumlar
    parça metninde yoktur. Burada parça metni belgede aranır (boşluk ve yorum farkı sayılmaz); bulunursa satır ve
    sayfa aralığı kesinleşir, bulunamazsa (kısa bölümün başlığıyla birleştirildiği parçalar) eski değer kalır.
    Kaynak görüntüleyici ve "s. 3" etiketi bu aralıklara dayanır.
    """
    satirlar = markdown.splitlines()
    sayfalar: list[int | None] = []
    sayfa: int | None = None
    baslangiclar: list[int] = []     # sadeleştirilmiş belgede her satırın başladığı konum
    numaralar: list[int] = []        # o konumdaki satırın 1 tabanlı numarası
    govde: list[str] = []
    uzunluk = 0
    for no, satir in enumerate(satirlar, start=1):
        eslesme = _SAYFA.match(satir)
        if eslesme:
            sayfa = int(eslesme.group(1))
        sayfalar.append(sayfa)
        sade = _sade(satir)
        if not sade:
            continue
        baslangiclar.append(uzunluk)
        numaralar.append(no)
        govde.append(sade)
        uzunluk += len(sade) + 1
    belge = " ".join(govde)

    def satir_no(konum: int) -> int:
        return numaralar[max(0, bisect.bisect_right(baslangiclar, konum) - 1)]

    cikti: list[Parca] = []
    for parca in parcalar:
        aranan = _sade(parca.metin)
        konumlar = [e.start() for e in re.finditer(re.escape(aranan), belge)] if aranan else []
        if not konumlar:
            cikti.append(parca)
            continue
        # Aynı metin belgede birden çok kez geçiyorsa, hesaplanan satıra en yakın olan alınır.
        konum = min(konumlar, key=lambda k: abs(satir_no(k) - parca.satir_bas))
        bas, son = satir_no(konum), satir_no(konum + len(aranan) - 1)
        cikti.append(replace(parca, satir_bas=bas, satir_son=son, sayfa_bas=sayfalar[bas - 1], sayfa_son=sayfalar[son - 1]))
    return cikti


def tablo_arama_metni(metin: str) -> str:
    """Markdown tablosunu gömme için "sütun adı: değer" biçimine çevirir (KonuLab `table_search_text`).

    Özgün tablo parçada aynen saklanır; bu biçim yalnızca arama girdisidir ve "sütun adı + değer" sorgularının
    daha güvenilir eşleşmesini sağlar.
    """
    satirlar = metin.splitlines()
    cikti: list[str] = []
    sira = 0
    while sira < len(satirlar):
        if not satirlar[sira].lstrip().startswith("|"):
            cikti.append(satirlar[sira])
            sira += 1
            continue
        tablo: list[list[str]] = []
        while sira < len(satirlar) and satirlar[sira].lstrip().startswith("|"):
            hucreler = [h.strip() for h in satirlar[sira].strip().strip("|").split("|")]
            if not all(re.fullmatch(r":?-{2,}:?", h.replace(" ", "")) for h in hucreler):
                tablo.append(hucreler)
            sira += 1
        if len(tablo) < 2:
            cikti.extend(" | ".join(s) for s in tablo)
            continue
        basliklar = tablo[0]
        cikti.append("Tablo:")
        for satir in tablo[1:]:
            cikti.append("; ".join(f"{basliklar[i] if i < len(basliklar) and basliklar[i] else f'Sütun {i + 1}'}: {deger}"
                                   for i, deger in enumerate(satir) if deger))
    return "\n".join(cikti)
