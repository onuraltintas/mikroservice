"""Taranmış sayfalar (metin katmanı yok) için bağımsız kanıt: Tesseract OCR.

Metin katmanı olan sayfada görsel modelin okuması PDF'in kendi metniyle doğrulanır. Taranmış sayfada o kanıt
yoktur; yerine sayfa ikinci, bağımsız bir okuyucuya (Tesseract) okutulur. İki okuyucu farklı yoldan çalıştığı
için aynı kelimede aynı hatayı yapmaları beklenmez: ayrıştıkları yer insanın bakması gereken yerdir.

OCR, metin katmanı kadar güvenilir değildir. Bu yüzden:
- OCR'a göre hiçbir kelime düzeltilmez; yalnızca uyarı üretilir.
- Yalnızca OCR'ın güvenle okuduğu kelimeler kanıt sayılır.
- OCR sayfayı okuyamadıysa (az kelime ya da düşük güven) sayfa "denetlenemedi" diye bildirilir.
"""

import csv
import io
import re
import subprocess

_HARF = "A-Za-zÇĞİÖŞÜçğıöşüÂâÎîÛû"
_KELIME = re.compile(rf"[{_HARF}]+")
EN_AZ_GUVEN = 80.0          # Kelime ayrışmasında kanıt sayılan OCR kelimesinin en düşük güveni (0–100).
EN_AZ_OCR_KELIMESI = 30     # Bundan az kelime okunan sayfada OCR kanıt sayılmaz.
EN_AZ_ORTALAMA_GUVEN = 60.0
EN_KISA_KELIME = 5          # Daha kısa kelimelerde tek harflik fark başka bir kelimeye denk gelebilir.
OCR_OLCEGI = 300 / 72       # Tesseract 300 dpi'da en iyi sonucu verir.


def tr_kucuk(metin: str) -> str:
    return metin.replace("İ", "i").replace("I", "ı").lower()


def ocr_oku(png: bytes, olcek: float, sayfa_yuksekligi: float, sure_siniri: float = 120.0) -> list[tuple]:
    """Sayfa görüntüsünü Tesseract'a okutur.

    Döndürür: okuma sırasıyla (metin, sol, alt, sağ, üst, güven, satır anahtarı). Koordinatlar PDF birimindedir
    (y yukarı doğru artar), kelime_kutulari ile aynı düzende. Tesseract yoksa ya da okuyamazsa boş liste.
    """
    try:
        sonuc = subprocess.run(["tesseract", "stdin", "stdout", "-l", "tur+eng", "--psm", "3", "--dpi", "300", "tsv"],
                               input=png, capture_output=True, timeout=sure_siniri, check=True)
    except (OSError, subprocess.SubprocessError):
        return []
    return tsv_kelimeleri(sonuc.stdout.decode("utf-8", errors="replace"), olcek, sayfa_yuksekligi)


def tsv_kelimeleri(tsv: str, olcek: float, sayfa_yuksekligi: float) -> list[tuple]:
    kelimeler = []
    for satir in csv.DictReader(io.StringIO(tsv), delimiter="\t", quoting=csv.QUOTE_NONE):
        try:
            metin = (satir.get("text") or "").strip()
            if satir.get("level") != "5" or not metin:
                continue
            sol, ust = float(satir["left"]), float(satir["top"])
            genislik, yukseklik = float(satir["width"]), float(satir["height"])
            kelimeler.append((metin, sol / olcek, sayfa_yuksekligi - (ust + yukseklik) / olcek,
                              (sol + genislik) / olcek, sayfa_yuksekligi - ust / olcek, float(satir["conf"]),
                              (satir["block_num"], satir["par_num"], satir["line_num"])))
        except (KeyError, TypeError, ValueError):
            continue
    return kelimeler


def ocr_guvenilir_mi(kelimeler: list[tuple]) -> bool:
    """OCR bu sayfada kanıt sayılacak kadar okuyabildi mi."""
    if len(kelimeler) < EN_AZ_OCR_KELIMESI:
        return False
    return sum(k[5] for k in kelimeler) / len(kelimeler) >= EN_AZ_ORTALAMA_GUVEN


def ocr_metni(kelimeler: list[tuple], alt_sinir: float | None = None, ust_sinir: float | None = None) -> str:
    """OCR kelimelerinden satır satır metin. Sınır verilirse yalnızca o yükseklik aralığındaki satırlar alınır
    (üst ve alt bilgi bantlarını dışarıda bırakmak için). Satır sonunda tireyle bölünen kelimeler birleştirilir."""
    satirlar: list[list[str]] = []
    onceki = None
    for k in kelimeler:
        orta = (k[2] + k[4]) / 2
        if (alt_sinir is not None and orta < alt_sinir) or (ust_sinir is not None and orta > ust_sinir):
            continue
        if k[6] != onceki:
            satirlar.append([])
            onceki = k[6]
        satirlar[-1].append(k[0])
    metin = "\n".join(" ".join(s) for s in satirlar)
    return re.sub(rf"(?<=[{_HARF}])-\n(?=[a-zçğıöşüâîû])", "", metin)


def _yakin_mi(a: str, b: str, sinir: int) -> bool:
    """a ile b arasındaki düzenleme uzaklığı 1..sinir aralığında mı (aynıysa False)."""
    if a == b or abs(len(a) - len(b)) > sinir or min(len(a), len(b)) <= sinir:
        return False
    onceki = list(range(len(b) + 1))
    for i, ca in enumerate(a, start=1):
        simdiki = [i]
        for j, cb in enumerate(b, start=1):
            simdiki.append(min(onceki[j] + 1, simdiki[j - 1] + 1, onceki[j - 1] + (ca != cb)))
        if min(simdiki) > sinir:
            return False
        onceki = simdiki
    return onceki[-1] <= sinir


_KATLA = str.maketrans("ıİçğöşüâîû", "iicgosuaiu")


def _katli(kelime: str) -> str:
    """Türkçe işaretleri atılmış hâl. Tesseract'ın en sık hatası noktayı ya da çengeli kaçırmaktır
    ("şartlarda" -> "sartlarda"); yalnızca bu kadar ayrışan iki okuma fark sayılmaz."""
    return kelime.translate(_KATLA)


def ocr_sozcukleri(kelimeler: list[tuple]) -> list[tuple[str, float]]:
    """OCR kelimelerinden okuma sırasıyla (küçük harfli sözcük, güven). Noktalama ayrılır; satır sonunda tireyle
    bölünen kelime birleştirilir (güveni iki parçanın düşüğüdür)."""
    sozcukler: list[tuple[str, float]] = []
    bolunmus = False
    for sira, k in enumerate(kelimeler):
        parcalar = [tr_kucuk(p) for p in _KELIME.findall(k[0])]
        if bolunmus and parcalar and sozcukler and k[0][:1].islower():
            onceki, guven = sozcukler.pop()
            sozcukler.append((onceki + parcalar.pop(0), min(guven, k[5])))
        sozcukler += [(p, k[5]) for p in parcalar]
        satir_sonu = sira + 1 == len(kelimeler) or kelimeler[sira + 1][6] != k[6]
        bolunmus = satir_sonu and k[0].endswith("-") and len(k[0]) > 1
    return sozcukler


def _fark_siniri(kelime: str) -> int:
    return 1 if len(kelime) < 6 else 2 if len(kelime) < 10 else 3


def _ayrisiyor(model: str, ocr: str, sinir: int) -> bool:
    """İki okuma gerçekten ayrışıyor mu: yakın ama farklı, fark yalnızca Türkçe işaretlerde değil ve OCR'ın okuduğu,
    modelin kelimesinin bir parçası değil (OCR kelimeyi bölmüş ya da başını/sonunu kaçırmış olabilir)."""
    if any(c in ocr and c not in model for c in "wqx"):  # Türkçe kelimede olmayan harf: OCR yanlış okumuştur.
        return False
    return _yakin_mi(model, ocr, sinir) and _katli(model) != _katli(ocr) and ocr not in model


def kelime_ayrismalari(model_metni: str, kelimeler: list[tuple]) -> list[tuple[str, str]]:
    """Görsel modelin ve OCR'ın farklı okuduğu kelimeler: [(modelin yazdığı, OCR'ın okuduğu)].

    İki yoldan aranır; ikisinde de yalnızca OCR'ın güvenle (EN_AZ_GUVEN) okuduğu kelime kanıt sayılır:
    1. Komşularıyla: modelin "a X b" yazdığı yerde OCR "a Y b" okuduysa ve X ile Y birbirine benziyorsa. Kelime
       sayfanın başka yerinde doğru yazılmış olsa da bulunur ("insanların … insanlara büyük bir kısmı").
    2. Komşusuz: modelin yazdığı kelime OCR okumasında hiç geçmiyor ve OCR'ın okuduğu, modelin metninde hiç
       geçmeyen bir kelimeye çok benziyorsa (komşu kelimelerden biri de farklı okunduysa 1. yol bulamaz).
    Yalnızca birinde eksik olan kelimeler (atlanan cümle, şekil içi yazı) ayrışma değildir; onları cümle
    düzeyindeki denetim yakalar.
    """
    model = [tr_kucuk(k) for k in _KELIME.findall(model_metni)]
    ocr = ocr_sozcukleri(kelimeler)
    ocr_kumesi, model_kumesi = {k for k, _ in ocr}, set(model)
    ortadakiler: dict[tuple[str, str], list[tuple[str, float]]] = {}
    for sira in range(1, len(ocr) - 1):
        ortadakiler.setdefault((ocr[sira - 1][0], ocr[sira + 1][0]), []).append(ocr[sira])
    ayrismalar: dict[str, str] = {}
    for sira in range(1, len(model) - 1):
        kelime = model[sira]
        if len(kelime) < 4 or kelime in ayrismalar:
            continue
        secenekler = ortadakiler.get((model[sira - 1], model[sira + 1]), [])
        if not secenekler or any(o == kelime for o, _ in secenekler):
            continue
        yakin = [o for o, guven in secenekler if guven >= EN_AZ_GUVEN and _ayrisiyor(kelime, o, _fark_siniri(kelime))]
        if yakin:
            ayrismalar[kelime] = yakin[0]
    adaylar = {k for k, guven in ocr if guven >= EN_AZ_GUVEN and len(k) >= EN_KISA_KELIME and k not in model_kumesi}
    for kelime in model:
        if len(kelime) < EN_KISA_KELIME or kelime in ocr_kumesi or kelime in ayrismalar:
            continue
        yakin = [a for a in adaylar if _ayrisiyor(kelime, a, 2 if len(kelime) >= 9 else 1)]
        if yakin:
            ayrismalar[kelime] = min(yakin, key=lambda a: abs(len(a) - len(kelime)))
    return list(ayrismalar.items())


def ayrisma_uyarisi(ayrismalar: list[tuple[str, str]]) -> list[dict]:
    if not ayrismalar:
        return []
    ornekler = ", ".join(f"{m} (OCR: {o})" for m, o in ayrismalar[:15])
    return [{"tur": "ocr_kelime_farki", "alinti": ornekler,
             "metin": f"Bu sayfa taranmış. {len(ayrismalar)} kelimeyi görsel model ile OCR farklı okudu; hangisinin "
                      "doğru olduğu bilinmiyor, kaynak görüntüyle karşılaştırın."}]
