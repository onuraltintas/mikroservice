"""Görsel modelle güçlendirilmiş dönüşüm.

Her PDF sayfası iki yoldan okunur ve her yolun güçlü olduğu kısım alınır:

- Docling / PDF metin katmanı kelimeleri birebir verir, ama formülleri, özel simgeleri ve çok
  sütunlu sayfalarda okuma sırasını bozar.
- Görsel model sayfanın resmine bakıp formülleri, simgeleri ve sırayı doğru yazar, ama metni
  yeniden yazdığı için kelimeleri sessizce değiştirebilir.

Bu yüzden temel olarak görsel modelin çıktısı alınır; düz metindeki kelimeler PDF'in metin
katmanıyla karşılaştırılıp küçük farklar kaynağa göre düzeltilir, büyük farklar ve doğrulanamayan
formüller inceleme uyarısına dönüşür. Model bir sayfayı okuyamaz ya da atlarsa o sayfa için
Docling çıktısına dönülür.
"""

import base64
import difflib
import hashlib
import re
from collections import Counter
from dataclasses import dataclass
from concurrent.futures import ThreadPoolExecutor, as_completed
from io import BytesIO
from pathlib import Path

import httpx

from app.formul_denetimi import formul_uyarilari
from app.kaynak_denetimi import (
    denetlenemeyen_tablo_var_mi, formul_kaynak_farklari, kaynak_izgaralari, markdown_tablolari, okuma_farklari,
    satir_ici_formuller, satir_ici_okuma_farklari, sayfa_tablo_uyarilari)
from app import tarama

SAYFA_ISTEMI = """Bu görüntü bir ders kitabı ya da konu özeti sayfasıdır. Sayfadaki ders içeriğini Markdown olarak, görüntüde yazdığı gibi aktar.

Kurallar:
- Metni kelimesi kelimesine yaz. Özetleme, düzeltme, yorum ya da ekleme yapma.
- Okuma sırasını koru: çok sütunlu yerlerde önce sol sütunu, sonra sağ sütunu yaz. Bir şeklin yanındaki açıklama metnini şekilden hemen sonra yaz.
- Başlıklar için #, ##, ### kullan; madde işaretlerini "- " ile yaz.
- Formülleri LaTeX ile yaz: cümle içinde $...$, ayrı satırda $$...$$. Kutu içindeki formüller de ayrı satır formülüdür. Vektörleri \\vec{...} ile, üst ve alt simgeleri ^ ve _ ile göster (örnek: $H_3O^+$, $10^{-7}$). Simgeleri görüntüdeki harfle yaz; benzeyen başka bir harfle değiştirme.
- Tabloları Markdown tablosu olarak yaz.
- {SEKIL_KURALI}{SIMGE_KURALI}
- Şunları yazma: sayfanın üstündeki ve altındaki süs bantları, tekrar eden "AYT" gibi etiketler, logo ve amblemler, sayfa numarası, alt bilgi.
- Okuyamadığın yere [okunamadı] yaz; tahmin etme.
- Yalnızca Markdown içeriğini döndür; açıklama ya da kod bloğu işareti ekleme."""

# Benzeyen simgeler: model birini diğerinin yerine yazabilir. (kaynaktaki karakter, LaTeX komutu)
_KARISAN_SIMGELER = [(("ϑ", "\\vartheta"), ("θ", "\\theta")), (("ϕ", "\\phi"), ("φ", "\\varphi")),
                     (("ϵ", "\\epsilon"), ("ε", "\\varepsilon"))]

SEKIL_KURALI_ETIKETLI = (
    "Sayfadaki şekiller kırmızı çerçeveyle ve \"ŞEKİL 1\", \"ŞEKİL 2\" gibi kırmızı etiketlerle işaretlendi. "
    "İşaretli her şekil için, metinde bulunduğu yere tek satır olarak [ŞEKİL 1: en fazla on kelimelik açıklama] yaz; "
    "numarayı etiketten al ve her numarayı yalnızca bir kez kullan. İşaretlenmemiş görselleri (süs, simge, logo) yazma. "
    "Kırmızı çerçeve ve etiketler belgeye ait değildir, onları metne aktarma. Şeklin içindeki yazıları ayrıca aktarma; "
    "şeklin altındaki başlığı normal metin olarak yaz.")
SEKIL_KURALI_ETIKETSIZ = "Bu sayfada aktarılacak şekil yok; şekil, simge ve logolar için hiçbir şey yazma."


def simge_uyarisi(kaynak: str) -> str:
    """Sayfanın metin katmanında karışmaya yatkın bir simge varsa modele bunu adıyla söyleyen cümle.

    Genel "simgeleri değiştirme" kuralı yetmiyor: model hız simgesi ϑ'yi θ diye yazıyor. Simge adıyla
    söylendiğinde doğru yazıyor. Hangi simgenin geçtiği metin katmanından bilindiği için uyarı sayfaya özeldir.
    """
    cumleler = []
    for (a_simge, a_komut), (b_simge, b_komut) in _KARISAN_SIMGELER:
        a_var, b_var = a_simge in kaynak, b_simge in kaynak
        if a_var and b_var:
            cumleler.append(f"Bu sayfada hem {a_simge} ({a_komut}) hem {b_simge} ({b_komut}) simgesi geçiyor; "
                            "her birini görüntüde durduğu yerde olduğu gibi yaz, birini ötekine çevirme.")
        elif a_var or b_var:
            (var, var_komut), (yok, yok_komut) = ((a_simge, a_komut), (b_simge, b_komut)) if a_var else (
                (b_simge, b_komut), (a_simge, a_komut))
            cumleler.append(f"Bu sayfada {var} simgesi kullanılıyor; onu {var_komut} ile yaz, "
                            f"{yok} ({yok_komut}) ya da başka bir harf yapma.")
    return " ".join(cumleler)


def sayfa_istemi(sekil_var: bool, kaynak: str = "") -> str:
    uyari = simge_uyarisi(kaynak)
    return (SAYFA_ISTEMI.replace("{SEKIL_KURALI}", SEKIL_KURALI_ETIKETLI if sekil_var else SEKIL_KURALI_ETIKETSIZ)
            .replace("{SIMGE_KURALI}", f"\n- {uyari}" if uyari else ""))


def formul_istemi(kaynak: str = "") -> str:
    uyari = simge_uyarisi(kaynak)
    return FORMUL_ISTEMI + (" " + uyari if uyari else "")


# İkinci okuma cümle içindeki formülleri de listeler: kesirli ve köklü cümle içi formüller metin katmanıyla
# denetlenemediği için tek kanıt bu bağımsız okumadır (bkz. kaynak_denetimi.satir_ici_okuma_farklari).
FORMUL_ISTEMI = """Bu sayfa görüntüsündeki bütün matematiksel ve kimyasal ifadeleri sayfadaki sırayla listele: ayrı satırda duranları, kutu içindekileri ve cümlelerin içinde geçenleri (değişkenler, alt ve üst simgeli ifadeler, kesirler, kökler, eşitlikler, tepkimeler). Her ifadeyi ayrı bir satırda $$...$$ arasında LaTeX olarak yaz. Vektörleri \\vec{...} ile göster. Simgeleri görüntüdeki harfle yaz. İfadelerin dışında hiçbir şey yazma; sayfada böyle bir ifade yoksa yalnızca YOK yaz."""

# Kaynakta ne ızgarası ne metin katmanı olan tablo (resim olarak gömülü) için tek kanıt ikinci bir okumadır.
TABLO_ISTEMI = """Bu sayfa görüntüsündeki tabloları Markdown tablosu olarak yaz. Her hücreyi görüntüde durduğu satır ve sütuna yaz; hücre metnini görüntüdeki gibi aktar, boş hücreyi boş bırak. Formülleri $...$ arasında LaTeX ile yaz. Birden çok tablo varsa aralarında boş satır bırak. Tabloların dışında hiçbir şey yazma; sayfada tablo yoksa yalnızca YOK yaz."""

_HARF = "A-Za-zÇĞİÖŞÜçğıöşüÂâÎîÛû"
_KELIME = re.compile(rf"[{_HARF}]+(?:'[{_HARF}]+)?")
_SAYI = re.compile(r"\d+(?:[.,]\d+)?")
_MATEMATIK = re.compile(r"\$\$.+?\$\$|\$[^$\n]+?\$", re.S)
_AYRI_FORMUL = re.compile(r"\$\$(.+?)\$\$", re.S)
_SEKIL = re.compile(r"^[ \t]*(?:[-*][ \t]+)?\[\s*ŞEK[İI]L\s*(\d+)?\s*(?::\s*(.*?))?\s*\][ \t]*$", re.M | re.I)
_TIRELI = re.compile(rf"(?<![{_HARF}-])([{_HARF}]+)-[ \t]*\n?[ \t]*([a-zçğıöşüâîû][{_HARF}]*)(?![{_HARF}-])")
_CUMLE_SONU = re.compile(r"(?<=[.!?:;])\s+")
_KOD_CITI = re.compile(r"^\s*```[a-zA-Z]*\s*\n|\n```\s*$")

EN_KISA_KELIME = 4
SAYFA_KAPSAMA_ESIGI = 0.6
CUMLE_KAPSAMA_ESIGI = 0.5
FORMUL_BENZERLIK_ESIGI = 0.9


@dataclass(frozen=True)
class ModelBaglantisi:
    """OpenAI uyumlu görsel model. Bağlantıyı ai-service her istekte gönderir; servis saklamaz."""

    temel_adres: str
    model: str
    api_anahtari: str | None = None
    dusunme_kapali: bool = False
    # Aynı anda modele gönderilecek sayfa sayısı. Sunucu paralel işleyemiyorsa istekler orada sıraya girer.
    eszamanli: int = 1


def modele_sor(baglanti: ModelBaglantisi, istem: str, png: bytes, en_fazla_token: int = 4096,
               dusunme: bool = False) -> str:
    """dusunme açıksa model yanıttan önce düşünür (ikinci okuma). Yavaştır; yalnızca sorunlu sayfada kullanılır."""
    govde = {
        "model": baglanti.model,
        "temperature": 0,
        "max_tokens": en_fazla_token,
        "messages": [{"role": "user", "content": [
            {"type": "text", "text": istem},
            {"type": "image_url", "image_url": {"url": "data:image/png;base64," + base64.b64encode(png).decode("ascii")}},
        ]}],
    }
    if dusunme:
        # llama-server düşünmeyi istek başına bu alanla açar; Ollama alanı yok sayar ve kendiliğinden düşünür.
        govde["chat_template_kwargs"] = {"enable_thinking": True}
    elif baglanti.dusunme_kapali:
        govde["reasoning_effort"] = "none"
    basliklar = {"Authorization": f"Bearer {baglanti.api_anahtari}"} if baglanti.api_anahtari else {}
    yanit = httpx.post(
        baglanti.temel_adres.rstrip("/") + "/chat/completions", json=govde, headers=basliklar, timeout=900)
    yanit.raise_for_status()
    icerik = yanit.json()["choices"][0]["message"].get("content") or ""
    return _KOD_CITI.sub("", icerik.strip()).strip()


class SayfaOnbellegi:
    """Modelin sayfa okumalarını diskte saklar: aynı sayfa aynı istem ve modelle yeniden okutulmaz.

    Dönüşüm yarıda kalıp yeniden denendiğinde ya da belge başka kiple yeniden dönüştürüldüğünde okunmuş
    sayfalar buradan gelir. Anahtar; modelin, istemin ve sayfa görüntüsünün özetidir. Yalnızca modelin ham
    yanıtı saklanır; düzeltme ve denetimler her seferinde yeniden yapılır. Eski kayıtlar kendiliğinden silinir.
    """

    def __init__(self, klasor: Path | None, en_fazla_gun: int = 14, en_fazla_bayt: int = 300 * 1024 * 1024):
        self.klasor, self.isabet = klasor, 0
        if klasor is None:
            return
        try:
            klasor.mkdir(parents=True, exist_ok=True)
            import time
            dosyalar = sorted(klasor.glob("*.md"), key=lambda d: d.stat().st_mtime, reverse=True)
            toplam, simdi = 0, time.time()
            for dosya in dosyalar:
                bilgi = dosya.stat()
                toplam += bilgi.st_size
                if simdi - bilgi.st_mtime > en_fazla_gun * 86400 or toplam > en_fazla_bayt:
                    dosya.unlink(missing_ok=True)
        except OSError:
            self.klasor = None  # Önbellek yazılamıyorsa dönüşüm önbelleksiz sürer.

    def _yol(self, baglanti: "ModelBaglantisi", istem: str, png: bytes, ek: str) -> Path:
        ozet = hashlib.sha256()
        for parca in (baglanti.temel_adres, baglanti.model, str(baglanti.dusunme_kapali), ek, istem):
            ozet.update(parca.encode("utf-8") + b"\0")
        ozet.update(png)
        return self.klasor / f"{ozet.hexdigest()}.md"

    def sor(self, sor, baglanti: "ModelBaglantisi", istem: str, png: bytes, en_fazla_token: int = 4096,
            dusunme: bool = False) -> str:
        if self.klasor is None:
            return sor(baglanti, istem, png, en_fazla_token, dusunme=dusunme) if dusunme else sor(
                baglanti, istem, png, en_fazla_token)
        yol = self._yol(baglanti, istem, png, f"{en_fazla_token}:{dusunme}")
        try:
            metin = yol.read_text(encoding="utf-8")
            self.isabet += 1
            return metin
        except OSError:
            pass
        metin = sor(baglanti, istem, png, en_fazla_token, dusunme=dusunme) if dusunme else sor(
            baglanti, istem, png, en_fazla_token)
        if metin.strip():
            try:
                gecici = yol.with_suffix(".tmp")
                gecici.write_text(metin, encoding="utf-8")
                gecici.replace(yol)
            except OSError:
                pass
        return metin


# Uyarı türlerinin ağırlığı: iki okumadan hangisinin daha az sorunlu olduğuna bununla karar verilir.
_UYARI_AGIRLIGI = {"sayfa_yedek": 10, "formul_derlenmiyor": 3, "formul_uyusmazligi": 2, "simge_karisikligi": 2,
                   "formul_simge_farki": 2, "formul_kaynakta_yok": 2, "tablo_hucre_uyusmazligi": 2,
                   "tablo_okuma_farki": 2,
                   "simge_eksik": 2, "eksik_metin": 2, "eklenen_metin": 2, "tarama_denetlenemedi": 2}
# Bu uyarılardan biri varsa sayfa, düşünme kipi açık ikinci kez okutulur.
_IKINCI_OKUMA_NEDENLERI = frozenset({"sayfa_yedek", "formul_derlenmiyor", "formul_uyusmazligi",
                                     "simge_karisikligi", "simge_eksik", "eksik_metin", "formul_simge_farki",
                                     "formul_kaynakta_yok", "tablo_hucre_uyusmazligi"})


def sayfa_puani(uyarilar: list[dict]) -> int:
    """Sayfanın sorun puanı; küçük olan daha iyidir."""
    return sum(_UYARI_AGIRLIGI.get(u["tur"], 1) for u in uyarilar)


def ikinci_okuma_gerekli(uyarilar: list[dict]) -> bool:
    return any(u["tur"] in _IKINCI_OKUMA_NEDENLERI for u in uyarilar)


# ---------------------------------------------------------------------------
# Metin yardımcıları
# ---------------------------------------------------------------------------

def tr_kucuk(metin: str) -> str:
    return metin.replace("İ", "i").replace("I", "ı").lower()


def noktasiz(metin: str) -> str:
    """ı ile i'yi eşit sayar: süslü başlık fontlarında "KİMYA" metin katmanına "KIMYA" diye geçebilir."""
    return metin.replace("ı", "i")


def benzer_harfleri_duzelt(metin: str) -> str:
    """Modelin Türkçe harf yerine yazdığı, aynı görünen başka dil harflerini düzeltir (ș → ş gibi)."""
    return metin.translate(str.maketrans({"ș": "ş", "Ș": "Ş", "ţ": "t", "ț": "t", "ǧ": "ğ", "Ǧ": "Ğ"}))


def tr_buyuk(metin: str) -> str:
    return metin.replace("i", "İ").replace("ı", "I").upper()


def kaynagi_hazirla(metin: str) -> str:
    """PDF metin katmanını karşılaştırmaya hazırlar: satır sonu tirelerini birleştirir, kesme işaretlerini eşitler."""
    metin = metin.replace("\r", "").replace("’", "'").replace("‘", "'")
    # PDFium satır sonunda bölünen kelimenin tiresini U+0002 olarak verir; yumuşak tire U+00AD'dir.
    metin = re.sub(r"[\u0002\u00ad\ufffe]\n?", "", metin)
    return re.sub(r"(?<=[" + _HARF + r"])-\n(?=[a-zçğıöşüâîû])", "", metin)


def matematik_disi(markdown: str) -> str:
    """Formüllerin dışındaki metin (formüllerin yerine boşluk konur)."""
    return _MATEMATIK.sub(" ", markdown)


def duz_metin(markdown: str) -> str:
    """Karşılaştırma için Markdown işaretlerinden ve şekil satırlarından arınmış metin."""
    metin = _SEKIL.sub(" ", matematik_disi(markdown.replace("’", "'")))
    metin = re.sub(r"!\[[^\]]*\]\([^)]*\)", " ", metin)
    return re.sub(r"[#*_|>`]", " ", metin)


def kelimeler(metin: str) -> list[str]:
    return _KELIME.findall(metin)


def _temiz(kelime_listesi: list[str]) -> list[str]:
    return [tr_kucuk(k) for k in kelime_listesi if len(k) >= EN_KISA_KELIME]


def duzenleme_uzakligi(a: str, b: str) -> int:
    if abs(len(a) - len(b)) > 2:
        return 3
    onceki = list(range(len(b) + 1))
    for i, harf_a in enumerate(a, start=1):
        satir = [i]
        for j, harf_b in enumerate(b, start=1):
            satir.append(min(onceki[j] + 1, satir[j - 1] + 1, onceki[j - 1] + (harf_a != harf_b)))
        onceki = satir
    return onceki[-1]


# ---------------------------------------------------------------------------
# Kelime düzeltme ve fark işaretleme
# ---------------------------------------------------------------------------

def kelimeleri_duzelt(markdown: str, kaynak: str, sayfa_metni: str | None = None) -> tuple[str, list[dict], list[str]]:
    """Görsel modelin düz metindeki kelime sapmalarını PDF'in metin katmanına göre düzeltir.

    Model metni yeniden yazdığı için kelimeleri değiştirebilir, atlayabilir. Kaynak metin katmanı
    kelimeleri birebir verir; bu yüzden her kelime kaynaktaki komşularıyla sınanır. Kelime, kaynakta
    önceki ya da sonraki kelimesiyle yan yana geçiyorsa doğru sayılır. Geçmiyorsa üç kural denenir:

    1. Yer değiştirme: kaynakta önceki ve sonraki kelimenin arasında geçen tek bir kelime varsa o alınır
       ("bölge ve ülkelerin işlevselliğini" -> "bölge ve güzergâhların işlevselliğini").
    2. Yazım sapması: kaynakta olmayan kelimeye en çok iki harf farkla benzeyen ve aynı komşuyla geçen
       bir kelime varsa o alınır ("momentüm" -> "momentum").
    3. Atlanan kelime: yan yana iki kelime kaynakta yan yana değilse ve aralarında geçen tek bir kelime
       varsa o eklenir.

    1. ve 2. kuralda kelime sayısına da bakılır: yazılacak kelime sayfada zaten kaynaktaki kadar geçiyorsa
    düzeltme yapılmaz. Komşular tek başına yanıltabilir: "Asit Gibi Davranan Kanyonlar" hem "Anyonlar"a hem
    "Katyonlar"a uyar, ama "Anyonlar" sayfada zaten kaynaktaki kadar vardır; doğrusu "Katyonlar"dır.
    sayfa_metni, markdown bir sayfanın yalnızca bir parçasıysa sayımın yapılacağı sayfanın tamamıdır.

    Formüllerin içine ve tamamı büyük harfli başlık kelimelerine dokunulmaz. Düzeltilemeyen ve
    kaynakla doğrulanamayan kelimeler üçüncü değer olarak döner; inceleme uyarısına dönüşür.
    """
    def katla(kelime: str) -> str:
        return noktasiz(tr_kucuk(kelime))

    kaynak_kelimeleri = kelimeler(kaynagi_hazirla(kaynak))
    katli = [katla(k) for k in kaynak_kelimeleri]
    tekler = set(katli)
    ikililer = set(zip(katli, katli[1:]))
    # Kaynakta ayrı yazılan iki kelimeyi model bitişik yazmış olabilir ("açısalmomentum").
    birlesikler: dict[str, tuple[str, str] | None] = {}
    for x, y in ikililer:
        birlesikler[x + y] = None if x + y in birlesikler else (x, y)
    aradakiler: dict[tuple[str, str], set[str]] = {}
    for x, orta, y in zip(katli, katli[1:], katli[2:]):
        aradakiler.setdefault((x, y), set()).add(orta)
    bicimler: dict[str, Counter] = {}
    for kat, kelime in zip(katli, kaynak_kelimeleri):
        bicimler.setdefault(kat, Counter())[kelime] += 1
    adaylar = sorted(k for k in tekler if len(k) >= EN_KISA_KELIME)
    kaynak_sayimi = Counter(katli)
    cikti_sayimi = Counter(katla(k) for k in kelimeler(matematik_disi((sayfa_metni or markdown).replace("’", "'"))))

    def yer_var(aday: str) -> bool:
        return cikti_sayimi[aday] < kaynak_sayimi[aday]
    duzeltmeler: list[dict] = []
    dogrulanamayan: list[str] = []

    def kaynaktaki_hali(kat: str, model_kelimesi: str) -> str:
        yeni = bicimler[kat].most_common(1)[0][0]
        if model_kelimesi[0].islower() and not yeni[0].islower():
            # Kaynakta en sık biçim cümle başındaki büyük harfli hali olabilir; model küçük yazdıysa
            # kaynaktaki küçük harfli biçim yeğlenir. (Yalnızca büyük harfli geçen özel adlar olduğu gibi kalır.)
            kucukler = [b for b, _ in bicimler[kat].most_common() if b[0].islower()]
            yeni = kucukler[0] if kucukler else yeni
        if yeni.isupper() and len(yeni) > 1 and not model_kelimesi.isupper():
            yeni = tr_kucuk(yeni)  # Kaynakta yalnızca başlıkta geçen kelime gövdeye küçük harfle alınır.
        if model_kelimesi[0].isupper() and not yeni[0].isupper():
            yeni = tr_buyuk(yeni[0]) + yeni[1:]
        return yeni

    def tireyi_birlestir(eslesme):
        # Model satır sonunda bölünen kelimeyi tiresiyle yazmış olabilir ("bu-rada"). Parçalar kaynakta
        # ayrı ayrı yan yana geçmiyor ama birleşik hali geçiyorsa tire kaldırılır.
        ilk, ikinci = katla(eslesme.group(1)), katla(eslesme.group(2))
        if ilk + ikinci in tekler and (ilk, ikinci) not in ikililer:
            yeni = eslesme.group(1) + eslesme.group(2)
            duzeltmeler.append({"once": re.sub(r"\s+", " ", eslesme.group()), "sonra": yeni})
            return yeni
        return eslesme.group()

    def parcayi_duzelt(parca: str) -> str:
        parca = _TIRELI.sub(tireyi_birlestir, parca)
        eslesmeler = list(_KELIME.finditer(parca.replace("’", "'")))
        kat = [katla(e.group()) for e in eslesmeler]
        cikti, son = [], 0
        for sira, eslesme in enumerate(eslesmeler):
            kelime, k = eslesme.group(), kat[sira]
            onceki = kat[sira - 1] if sira > 0 else None
            sonraki = kat[sira + 1] if sira + 1 < len(kat) else None
            yeni = None
            komsulu = (onceki, k) in ikililer or (k, sonraki) in ikililer
            dogru = k in tekler and (komsulu or (onceki is None and sonraki is None))
            if not dogru and not kelime.isupper() and k in birlesikler and k not in tekler:
                if birlesikler[k] is not None:
                    ilk, ikinci = birlesikler[k]
                    yeni = f"{kaynaktaki_hali(ilk, kelime)} {kaynaktaki_hali(ikinci, 'a')}"
            elif not dogru and not kelime.isupper():
                arada = aradakiler.get((onceki, sonraki), set()) - {k}
                secilen = None
                if len(arada) == 1:
                    secilen = next(iter(arada))
                elif k not in tekler and len(k) >= EN_KISA_KELIME:
                    for aday in difflib.get_close_matches(k, adaylar, n=5, cutoff=0.72):
                        if (((onceki, aday) in ikililer or (aday, sonraki) in ikililer)
                                and duzenleme_uzakligi(k, aday) <= 2 and yer_var(aday)):
                            secilen = aday
                            break
                if secilen is not None and yer_var(secilen):
                    yeni = kaynaktaki_hali(secilen, kelime)
                    cikti_sayimi[secilen] += 1
                    cikti_sayimi[k] -= 1
                if yeni is None and len(k) >= EN_KISA_KELIME and (k not in tekler or onceki is not None and sonraki is not None):
                    dogrulanamayan.append(kelime)
            if yeni is not None and yeni != kelime:
                cikti.append(parca[son:eslesme.start()] + yeni)
                son = eslesme.end()
                duzeltmeler.append({"once": kelime, "sonra": yeni})
                kat[sira] = katla(yeni.split()[-1])
            # Atlanan kelime: bu kelimeyle sonraki kaynakta yan yana değil ama aralarında tek bir kelime geçiyor.
            simdiki = kat[sira]
            if (sonraki is not None and simdiki in tekler and sonraki in tekler and (simdiki, sonraki) not in ikililer
                    and len(aradakiler.get((simdiki, sonraki), ())) == 1
                    and re.fullmatch(r"[ \t]+", parca[eslesme.end():eslesmeler[sira + 1].start()] or "x")):
                eksik = kaynaktaki_hali(next(iter(aradakiler[(simdiki, sonraki)])), "a")
                cikti.append(parca[son:eslesme.end()] + " " + eksik)
                son = eslesme.end()
                duzeltmeler.append({"once": f"{eslesme.group()} {eslesmeler[sira + 1].group()}",
                                    "sonra": f"{eslesme.group()} {eksik} {eslesmeler[sira + 1].group()}"})
        return "".join(cikti) + parca[son:]

    parcalar, son = [], 0
    for formul in _MATEMATIK.finditer(markdown):
        parcalar.append(parcayi_duzelt(markdown[son:formul.start()]))
        parcalar.append(formul.group())
        son = formul.end()
    parcalar.append(parcayi_duzelt(markdown[son:]))
    return "".join(parcalar), duzeltmeler, dogrulanamayan


def sayfa_kapsamasi(markdown: str, kaynak: str) -> float | None:
    """Kaynaktaki kelimelerin ne kadarı model çıktısında var. Kaynakta yeterli metin yoksa None."""
    kaynak_kelimeleri = _temiz(kelimeler(kaynagi_hazirla(kaynak)))
    if len(kaynak_kelimeleri) < 30:
        return None
    # Formüllerin içindeki \text{...} parçaları da metin sayılır.
    model_kumesi = set(_temiz(kelimeler(markdown.replace("’", "'"))))
    return sum(1 for k in kaynak_kelimeleri if k in model_kumesi) / len(kaynak_kelimeleri)


def _cumleler(metin: str) -> list[str]:
    return [c.strip() for c in _CUMLE_SONU.split(re.sub(r"\s+", " ", metin)) if c.strip()]


def _kaynak_cumleleri(metin: str) -> list[str]:
    """Metin katmanını cümlelere böler; başlık gibi duran satırlar kendi başına bir parça olur.

    Başlıkların sonunda nokta olmadığı için yalnızca noktalamaya bakılırsa başlık, ardından gelen cümleyle
    birleşir ("DOĞRUSAL DENKLEMLER Doğrunun Eğimi Eğim, doğrunun … oranıdır."); başlığın kelimeleri çıktıda
    bulunduğu için atlanan cümle de bulunmuş sayılır. Kısa (en çok altı kelime), noktalamayla bitmeyen ve
    ardından büyük harfle başlayan satır gelen satır başlık sayılır.
    """
    satirlar = [s.strip() for s in metin.split("\n") if s.strip()]
    parcalar, tampon = [], []
    for sira, satir in enumerate(satirlar):
        tampon.append(satir)
        sonraki = satirlar[sira + 1] if sira + 1 < len(satirlar) else ""
        baslik_gibi = (len(satir.split()) <= 6 and not re.search(r"[.!?:;,]$", satir)
                       and (not sonraki or sonraki[0].isupper() or sonraki[0].isdigit()))
        if baslik_gibi:
            parcalar.append(" ".join(tampon))
            tampon = []
    if tampon:
        parcalar.append(" ".join(tampon))
    return [cumle for parca in parcalar for cumle in _cumleler(parca)]


def metin_farklari(markdown: str, kaynak: str, govde: str | None = None) -> list[dict]:
    """Kaynakta olup model çıktısında olmayan ve modelin kaynakta olmayan cümlelerini işaretler.

    govde verilirse atlanan cümleler yalnızca onun içinde aranır (üst ve alt bilgi bantları dışındaki metin);
    modelin eklediği cümleler ise her zaman kaynağın tamamına göre sınanır.
    """
    kaynak_metni = kaynagi_hazirla(kaynak)
    model_metni = duz_metin(markdown)
    kaynak_kumesi = set(_temiz(kelimeler(kaynak_metni)))
    model_kumesi = set(_temiz(kelimeler(markdown.replace("’", "'"))))
    uyarilar = []

    def tara(cumleler, kume, tur, metin):
        for cumle in cumleler:
            temiz = _temiz(kelimeler(cumle))
            if len(temiz) >= 6 and sum(1 for k in temiz if k in kume) / len(temiz) < CUMLE_KAPSAMA_ESIGI:
                uyarilar.append({"tur": tur, "metin": metin, "alinti": cumle[:300]})

    tara(_kaynak_cumleleri(kaynagi_hazirla(govde if govde is not None else kaynak)), model_kumesi, "eksik_metin",
         "Kaynakta bulunan bu cümle dönüştürülen metinde görünmüyor; atlanmış olabilir.")
    tara(_cumleler(model_metni), kaynak_kumesi, "eklenen_metin",
         "Bu cümle kaynağın metin katmanında bulunamadı; model eklemiş ya da değiştirmiş olabilir.")
    return uyarilar


def _sayilar(metin: str) -> set[str]:
    # "2 000" ile "2000", "0,5" ile "0.5" aynı sayılır.
    birlesik = re.sub(r"(?<=\d) (?=\d{3}(?!\d))", "", metin)
    return {s.replace(",", ".") for kaynak in (metin, birlesik) for s in _SAYI.findall(kaynak)}


def sayi_farklari(markdown: str, kaynak: str) -> list[dict]:
    """Model çıktısındaki, kaynağın metin katmanında bulunmayan sayıları işaretler (tek haneliler hariç)."""
    kaynak_sayilari = _sayilar(kaynagi_hazirla(kaynak))
    # LaTeX'te sayılar parçalanabildiği için formüllerdeki boşluklar atılarak okunur.
    gorselsiz = re.sub(r"!\[[^\]]*\]\([^)]*\)", " ", _SEKIL.sub(" ", markdown))
    model_metni = _MATEMATIK.sub(lambda m: re.sub(r"\s+", "", m.group()), gorselsiz)
    eksik = sorted({s for s in _sayilar(model_metni) if len(s) >= 2 and s not in kaynak_sayilari})
    if not eksik:
        return []
    return [{"tur": "sayi_bulunamadi", "alinti": ", ".join(eksik[:12]),
             "metin": "Bu sayılar kaynağın metin katmanında bulunamadı; kaynakla karşılaştırın."}]


def simge_farklari(markdown: str, kaynak: str) -> list[dict]:
    """Benzeyen iki simgeden kaynakta biri varken modelin diğerini yazdığı durumları işaretler.

    Örnek: kaynağın metin katmanında hız simgesi ϑ geçiyor ama model θ yazmış. Sayılar karşılaştırılır:
    kaynakta bir simge modeldekinden çok, benzeri ise modelde kaynaktakinden çoksa karışmış sayılır.
    """
    def say(metin, karakter, komut):
        return metin.count(karakter) + len(re.findall(re.escape(komut) + r"(?![A-Za-z])", metin))

    uyarilar = []
    for a, b in _KARISAN_SIMGELER:
        for (kaynak_simgesi, kaynak_komutu), (model_simgesi, model_komutu) in ((a, b), (b, a)):
            kaynakta_fazla = kaynak.count(kaynak_simgesi) - say(markdown, kaynak_simgesi, kaynak_komutu)
            modelde_fazla = say(markdown, model_simgesi, model_komutu) - kaynak.count(model_simgesi)
            if kaynakta_fazla > 0 and modelde_fazla > 0:
                uyarilar.append({
                    "tur": "simge_karisikligi", "alinti": None,
                    "metin": f"Kaynakta {kaynak_simgesi} simgesi geçiyor ama dönüştürülen metinde yaklaşık "
                             f"{min(kaynakta_fazla, modelde_fazla)} yerde {model_simgesi} yazılmış görünüyor; "
                             "formülleri kaynakla karşılaştırın."})
            elif kaynakta_fazla > 0 and (kaynak_simgesi, kaynak_komutu) == a:
                # Simge benzeriyle değil bambaşka bir harfle de yazılmış olabilir (hız simgesi ϑ yerine v gibi).
                uyarilar.append({
                    "tur": "simge_eksik", "alinti": None,
                    "metin": f"Kaynakta {kaynak_simgesi} simgesi {kaynak.count(kaynak_simgesi)} kez geçiyor, dönüştürülen "
                             f"metinde {say(markdown, kaynak_simgesi, kaynak_komutu)} kez; başka bir harfle yazılmış ya da "
                             "şeklin içinde kalmış olabilir. Formülleri kaynakla karşılaştırın."})
    return uyarilar


def yaygin_kelimeler(sayfa_metinleri: list[str]) -> frozenset[str]:
    """Sayfaların çoğunda aynen yinelenen satırların kelimeleri: üst ve alt bilgi. Model bunları bilerek atlar.

    Satıra bakılır, kelimeye değil: "momentum" gibi içerik kelimeleri de çoğu sayfada geçer ama aynı satırda değil.
    """
    if len(sayfa_metinleri) < 3:
        return frozenset()

    def satirlar(metin: str) -> set[str]:
        return {anahtar for satir in metin.splitlines()
                # Tek ve çift sayfalarda üst bilginin kelime sırası değişebildiği için sıra dikkate alınmaz.
                if (anahtar := " ".join(sorted(noktasiz(tr_kucuk(k)) for k in kelimeler(satir))))}

    sayim = Counter(satir for metin in sayfa_metinleri for satir in satirlar(metin))
    esik = max(3, 0.6 * len(sayfa_metinleri))
    return frozenset(k for satir, adet in sayim.items() if adet >= esik for k in satir.split())


def _katli(kelime_listesi: list[str]) -> list[str]:
    return [noktasiz(tr_kucuk(k)) for k in kelime_listesi if len(k) >= EN_KISA_KELIME]


def sayim_farklari(markdown: str, kaynak: str, duzeltmeler: list[dict],
                   sayilmayan: frozenset[str] | set[str] = frozenset()) -> list[dict]:
    """Kelime sayılarına bakarak iki durumu işaretler.

    - Şüpheli düzeltme: kendiliğinden düzeltmeyle yazılan kelime, çıktıda kaynaktakinden çok geçiyorsa
      düzeltme yanlış yere uygulanmış olabilir. Kelime kuralları yalnızca komşulara baktığı için bunu göremez
      ("sabit kalmalıdır. Açısal" yerine yakındaki "sabit kaldığında, açısal" kalıbına uydurmak gibi).
    - Eksik kelime: kaynakta geçen ama çıktıda hiç bulunmayan kelimeler. Üst/alt bilgi ve şekil içi yazılar
      (sayilmayan) bilerek atlandığı için sayılmaz.
    """
    kaynak_sayimi = Counter(_katli(kelimeler(kaynagi_hazirla(kaynak))))
    model_sayimi = Counter(_katli(kelimeler(duz_metin(markdown))))
    hepsi = set(_katli(kelimeler(markdown.replace("’", "'"))))  # formül içindeki \\text{...} dahil
    uyarilar = []
    supheli = []
    for d in duzeltmeler:
        once, sonra = kelimeler(d["once"]), kelimeler(d["sonra"])
        if len(once) != 1 or len(sonra) != 1 or len(sonra[0]) < EN_KISA_KELIME:
            continue
        kat = noktasiz(tr_kucuk(sonra[0]))
        if model_sayimi[kat] > kaynak_sayimi[kat] and f'{d["once"]} → {d["sonra"]}' not in supheli:
            supheli.append(f'{d["once"]} → {d["sonra"]}')
    if supheli:
        uyarilar.append({"tur": "supheli_duzeltme", "alinti": ", ".join(supheli[:12]),
                         "metin": "Bu kendiliğinden düzeltmelerde yazılan kelime, kaynakta geçtiğinden daha çok "
                                  "kullanılmış; düzeltme yanlış yere uygulanmış olabilir. Kaynakla karşılaştırın."})
    # Yöneticiye kelimenin kaynaktaki yazılışı gösterilir (karşılaştırma ı/i ayrımı yapmadan yapılır).
    yazilis = {noktasiz(tr_kucuk(k)): tr_kucuk(k) for k in kelimeler(kaynagi_hazirla(kaynak))}
    eksik = [yazilis[k] for k in kaynak_sayimi
             if k not in hepsi and k not in sayilmayan and len(k.split("'")[0]) >= EN_KISA_KELIME]
    if eksik:
        uyarilar.append({"tur": "eksik_kelime", "alinti": ", ".join(eksik[:20]),
                         "metin": f"Kaynakta geçen {len(eksik)} kelime dönüştürülen metinde yok; atlanmış ya da "
                                  "başka kelimeyle değiştirilmiş olabilir. Kaynakla karşılaştırın."})
    return uyarilar


# ---------------------------------------------------------------------------
# Formüller
# ---------------------------------------------------------------------------

def formulu_sadelestir(latex: str, metinsiz: bool = False) -> str:
    """İki okumayı karşılaştırmak için yazım farklarını ortadan kaldırır.

    Boşluklar, süslü parantezler, \\left/\\right ve yazı tipi komutları (\\mathrm, \\text …) atılır;
    böylece "K_{su}" ile "\\mathrm{K}_{\\mathrm{su}}" aynı sayılır. metinsiz=True ise \\text{…} içindeki
    açıklama yazıları da atılır (bir okuma "olur." gibi sözleri formüle katmış olabilir).
    """
    sade = re.sub(r"\\text\s*\{[^{}]*\}", "", latex) if metinsiz else latex
    sade = re.sub(r"\\(mathrm|mathbf|mathit|mathsf|text|textbf|operatorname|boldsymbol)(?![A-Za-z])", "", sade)
    sade = re.sub(r"\\(left|right|displaystyle|quad|qquad|,|;|!|:)(?![A-Za-z])", "", sade)
    sade = sade.replace("\\dfrac", "\\frac").replace("\\tfrac", "\\frac").replace("\\prime", "'")
    return re.sub(r"[\s{}]", "", sade).replace("^'", "'")


def formulleri_karsilastir(ilk: list[str], ikinci: list[str]) -> list[dict]:
    """İlk okumadaki her formül için ikinci okumada yeterince benzeyen bir formül arar."""
    # İkinci okuma birkaç satırı tek blokta vermiş olabilir; satırlar ayrıca da aday sayılır.
    adaylar = [parca for formul in ikinci for parca in {formul, *re.split(r"\\\\", formul)} if parca.strip()]
    uyarilar = []
    for formul in ilk:
        if not formulu_sadelestir(formul, metinsiz=True):
            continue
        en_iyi, benzerlik = None, 0.0
        for aday in adaylar:
            oran = max(
                difflib.SequenceMatcher(None, formulu_sadelestir(formul, m), formulu_sadelestir(aday, m)).ratio()
                for m in (False, True))
            if oran > benzerlik:
                en_iyi, benzerlik = aday, oran
        if benzerlik < FORMUL_BENZERLIK_ESIGI:
            ikinci_metin = f" İkinci okuma: {en_iyi.strip()[:160]}" if en_iyi and benzerlik > 0.5 else " İkinci okumada karşılığı bulunamadı."
            uyarilar.append({"tur": "formul_uyusmazligi", "alinti": formul.strip()[:300],
                             "metin": "Bu formülün iki bağımsız okuması uyuşmadı; kaynakla karşılaştırın." + ikinci_metin})
    return uyarilar


# ---------------------------------------------------------------------------
# Görseller
# ---------------------------------------------------------------------------

def gorselleri_sec(resimler: list[bytes]) -> list[int]:
    """Süs sayılmayan görsellerin sıra numaralarını döndürür.

    Süs sayılanlar: küçük simgeler, ince başlık bantları ve belgede yinelenen kopyalar. Kutu içindeki
    formüller de küçük görsel olarak gelir; onlar metne formül olarak yazıldığı için atılır.
    """
    from PIL import Image, ImageStat

    ozetler = Counter(hashlib.md5(icerik).hexdigest() for icerik in resimler)
    secilen = []
    for sira, icerik in enumerate(resimler):
        try:
            with Image.open(BytesIO(icerik)) as resim:
                genislik, yukseklik = resim.size
                # Neredeyse tek renkli kırpımlar bilgi taşımaz: zemin, çerçeve, renk bandı.
                duz_zemin = max(ImageStat.Stat(resim.convert("L")).stddev) < 4
        except Exception:
            continue
        sus = (yukseklik < 60 or genislik * yukseklik < 12_000 or genislik / max(yukseklik, 1) > 5
               or ozetler[hashlib.md5(icerik).hexdigest()] > 1 or duz_zemin or karekod_mu(icerik))
        if not sus:
            secilen.append(sira)
    return secilen


def karekod_mu(icerik: bytes) -> bool:
    """Görsel bir karekodsa True. Karekod ders içeriği değildir; metne bağlanmaz.

    Yalnızca kareye yakın görsellere bakılır. OpenCV yoksa ya da okuyamazsa görsel karekod sayılmaz.
    """
    try:
        import cv2
        import numpy as np

        resim = cv2.imdecode(np.frombuffer(icerik, np.uint8), cv2.IMREAD_GRAYSCALE)
        if resim is None:
            return False
        yukseklik, genislik = resim.shape[:2]
        if not 0.8 <= genislik / max(yukseklik, 1) <= 1.25:
            return False
        bulundu, koseler = cv2.QRCodeDetector().detect(resim)
        if not bulundu or koseler is None:
            return False
        # Karekod görselin büyük kısmını kaplamalı; içinde küçük bir karekod bulunan şekil atılmaz.
        alan = cv2.contourArea(koseler.reshape(-1, 2).astype("float32"))
        return alan >= 0.5 * genislik * yukseklik
    except Exception:
        return False


def sekil_kutulari(yapi: dict) -> list | None:
    """Docling yapısındaki şekillerin (sayfa numarası, kutu) listesi; dışa aktarma sırasıyla aynıdır.

    Konumu bilinmeyen şekil için None konur. Yapı okunamazsa None döner.
    """
    try:
        from docling_core.types.doc import DoclingDocument

        belge = DoclingDocument.model_validate(yapi)
        kutular = []
        for oge, *_ in belge.iterate_items():
            if oge.__class__.__name__ not in {"PictureItem", "FigureItem"}:
                continue
            kaynak = (getattr(oge, "prov", []) or [None])[0]
            kutular.append(None if kaynak is None else (kaynak.page_no, kaynak.bbox))
        return kutular
    except Exception:
        return None


def sekilleri_etiketle(sayfa_resmi, sayfa_yuksekligi: float, olcek: float, kutular: dict):
    """Sayfa görüntüsünde her şeklin çevresine kırmızı çerçeve çizer ve "ŞEKİL n" etiketi koyar.

    Model şekilleri kendi saymak yerine etiketi okur; böylece hangi görselin nereye ait olduğu
    sıraya değil numaraya göre belirlenir.
    """
    from PIL import ImageDraw, ImageFont

    resim = sayfa_resmi.copy()
    cizim = ImageDraw.Draw(resim)
    kat = olcek / 1.5  # Etiket boyutları 1.5 ölçeğe göre seçilmişti; çözünürlükle birlikte büyür.
    yukseklik = round(22 * kat)
    try:
        yazi = ImageFont.truetype("/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf", round(15 * kat))
        on_ek = "ŞEKİL"
    except OSError:
        yazi, on_ek = ImageFont.load_default(), "SEKIL"
    for no, kutu in kutular.items():
        k = kutu.to_bottom_left_origin(sayfa_yuksekligi)
        sol, ust = k.l * olcek, (sayfa_yuksekligi - k.t) * olcek
        sag, alt = k.r * olcek, (sayfa_yuksekligi - k.b) * olcek
        cizim.rectangle((sol, ust, sag, alt), outline=(220, 0, 0), width=round(3 * kat))
        etiket = f"{on_ek} {no}"
        genislik = cizim.textlength(etiket, font=yazi) + 10 * kat
        # Etiket şeklin üstünü kapatmasın diye çerçevenin hemen üstüne konur (yer yoksa içine).
        etiket_ust = ust - yukseklik if ust >= yukseklik else ust
        cizim.rectangle((sol, etiket_ust, sol + genislik, etiket_ust + yukseklik), fill=(220, 0, 0))
        cizim.text((sol + 5 * kat, etiket_ust + 2 * kat), etiket, fill=(255, 255, 255), font=yazi)
    return resim


def komsu_metin(metin_sayfasi, kutu, sayfa_genisligi: float, sayfa_yuksekligi: float) -> tuple[str, str]:
    """Şeklin hemen üstündeki ve hemen altındaki metin (sayfa yüksekliğinin dörtte biri kadar bir bantta).

    Model şeklin yerini bildirmediğinde şekli metne bu komşularına göre yerleştirmek için kullanılır. Çok
    sütunlu sayfada öbür sütunun metni karışmasın diye bant, şeklin genişliğinden biraz geniş tutulur.
    """
    b = kutu.to_bottom_left_origin(sayfa_yuksekligi)
    pay = 0.12 * sayfa_genisligi
    sol, sag = max(0.0, b.l - pay), min(sayfa_genisligi, b.r + pay)
    bant = 0.25 * sayfa_yuksekligi

    def oku(alt: float, ust: float) -> str:
        if ust - alt < 4:
            return ""
        try:
            return kaynagi_hazirla(metin_sayfasi.get_text_bounded(left=sol, bottom=alt, right=sag, top=ust))
        except Exception:
            return ""

    return oku(b.t, min(sayfa_yuksekligi, b.t + bant)), oku(max(0.0, b.b - bant), b.b)


def _blok_puani(blok: str, aranan: list[str]) -> int:
    kume = set(_katli(kelimeler(duz_metin(blok))))
    return sum(1 for k in dict.fromkeys(aranan) if k in kume)


def konumdan_yerlestir(markdown: str, kalan: dict[str, tuple[str, str]],
                       etiket: str = "Şekil") -> tuple[str, list[str], list[str]]:
    """Modelin yerini bildirmediği görselleri, PDF'te hemen üstünde ve altında duran metne göre yerleştirir.

    kalan: dosya adı -> (üstündeki metin, altındaki metin). Görsel, üstündeki metnin son kelimelerini en çok
    içeren paragrafın arkasına; üstünde metin yoksa altındaki metnin ilk kelimelerini içeren paragrafın önüne
    konur. En az üç kelime tutmalıdır. Dönüş: (markdown, yerleştirilenler, yeri bulunamayanlar).
    """
    bloklar = [b for b in re.split(r"\n\s*\n", markdown.strip()) if b.strip()]
    yerlesen, bulunamayan = [], []
    for ad, (ust, alt) in kalan.items():
        baglanti = f"![{etiket}](gorseller/{ad})"
        ust_kelimeleri = _katli(kelimeler(ust))[-10:]
        alt_kelimeleri = _katli(kelimeler(alt))[:10]
        yer = None
        metin_bloklari = [(i, b) for i, b in enumerate(bloklar) if not b.lstrip().startswith("![")]
        if len(ust_kelimeleri) >= 3 and metin_bloklari:
            # Eşitlikte sayfada daha aşağıdaki blok seçilir: şekil o metnin altındadır.
            puan, sira = max((_blok_puani(b, ust_kelimeleri), i) for i, b in metin_bloklari)
            if puan >= 3:
                yer = sira + 1
        if yer is None and len(alt_kelimeleri) >= 3 and metin_bloklari:
            puan, eksi_sira = max((_blok_puani(b, alt_kelimeleri), -i) for i, b in metin_bloklari)
            if puan >= 3:
                yer = -eksi_sira
        if yer is None:
            bulunamayan.append(ad)
        else:
            bloklar.insert(yer, baglanti)
            yerlesen.append(ad)
    return "\n\n".join(bloklar), yerlesen, bulunamayan


def sekilleri_yerlestir(markdown: str, adlar: dict[int, str],
                        komsular: dict[str, tuple[str, str]] | None = None) -> tuple[str, list[dict]]:
    """Modelin [ŞEKİL n: …] işaretlerini numarasına göre görsele bağlar.

    Numarası bilinmeyen ya da yinelenen işaretler kaldırılır. Modelin hiç anmadığı görseller, komşu metinleri
    biliniyorsa (komsular) sayfadaki konumlarına göre yerleştirilir; yeri bulunamayanlar sayfanın sonuna
    eklenir. Her iki durumda da yerin elle kontrol edilmesi için uyarı düşülür.
    """
    kullanilan: set[int] = set()

    def bagla(eslesme):
        no = int(eslesme.group(1)) if eslesme.group(1) else None
        if no is None or no not in adlar or no in kullanilan:
            return ""
        kullanilan.add(no)
        aciklama = re.sub(r"[\[\]\n]", " ", eslesme.group(2) or "Şekil").strip() or "Şekil"
        return f"![{aciklama}](gorseller/{adlar[no]})"

    sonuc = re.sub(r"\n{3,}", "\n\n", _SEKIL.sub(bagla, markdown)).strip()
    kalan = [ad for no, ad in sorted(adlar.items()) if no not in kullanilan]
    return sona_ya_da_konuma(sonuc, kalan, komsular)


def sona_ya_da_konuma(markdown: str, kalan: list[str], komsular: dict[str, tuple[str, str]] | None,
                      etiket: str = "Şekil") -> tuple[str, list[dict]]:
    """Yeri bilinmeyen görselleri önce konumdan yerleştirmeyi dener, olmayanı sayfanın sonuna ekler."""
    if not kalan:
        return markdown, []
    uyarilar = []
    markdown, yerlesen, bulunamayan = konumdan_yerlestir(
        markdown, {ad: (komsular or {}).get(ad, ("", "")) for ad in kalan}, etiket)
    if yerlesen:
        uyarilar.append({
            "tur": "gorsel_konumdan", "alinti": ", ".join(yerlesen),
            "metin": f"Bu sayfadaki {len(yerlesen)} görselin yeri belirtilmemişti; kaynaktaki komşu metne göre "
                     "yerleştirildi. Yerini kontrol edin."})
    if bulunamayan:
        markdown += "\n\n" + "\n\n".join(f"![{etiket}](gorseller/{ad})" for ad in bulunamayan)
        uyarilar.append({
            "tur": "gorsel_eslesmesi", "alinti": ", ".join(bulunamayan),
            "metin": f"Bu sayfadaki {len(bulunamayan)} görselin yeri belirlenemedi; sayfanın sonuna eklendi, "
                     "yerleri elle düzenlenmeli."})
    return markdown, uyarilar


# ---------------------------------------------------------------------------
# Sayfa sayfa birleştirme
# ---------------------------------------------------------------------------

GORSEL_YERI = "<!-- image -->"
EN_AZ_SAYFA_KELIMESI = 30
# Model üst ve alt bilgi bantlarını bilerek atlar; oradaki yazılar "atlanmış" diye uyarıya dönüşmemeli.
# Alt bant her sayfada sayfa numarası ve yayın adıdır. İlk sayfanın tepesi ders adı, "KONU ÖZETİ" gibi etiketler
# ve belgenin başlığıdır; başlık metne zaten alınır. İç sayfalarda tepede ders içeriği bulunabildiği için orada
# üst bant atlanmaz (yinelenen üst bilgi satırlarını yaygin_kelimeler yakalar).
ALT_BANT = 0.05
ILK_SAYFA_UST_BANDI = 0.12


def govde_metni(metin_sayfasi, sayfa_no: int, genislik: float, yukseklik: float, kaynak: str) -> str:
    """Sayfanın üst/alt bilgi bantları dışındaki metni. Okunamazsa ya da metnin çoğu bantta kalıyorsa kaynağın tamamı."""
    try:
        ust = yukseklik * (1 - ILK_SAYFA_UST_BANDI) if sayfa_no == 1 else yukseklik
        govde = metin_sayfasi.get_text_bounded(left=0, bottom=yukseklik * ALT_BANT, right=genislik, top=ust)
    except Exception:
        return kaynak
    return govde if len(govde) >= 0.5 * len(kaynak) else kaynak
# Metin katmanında özel fonttan çözülememiş karakterler: özel kullanım alanı, yer tutucu ve bu belgelerde
# vektör oku ile delta yerine çıkan işaretler.
_BOZUK_KARAKTER = re.compile(r"[\ue000-\uf8ff\ufffd¶¢†]")
_MATEMATIK_SIMGESI = re.compile(r"[α-ωΑ-Ωϑϕϵ∑∫√∞≤≥≠≈±×÷⇒→←↔⇌∆∂∈∉⊂∪∩²³¹⁰⁴-⁹₀-₉⁺⁻]")


# Kimyasal formül: element simgesi ve sayı (H2, Fe3, NH2) ya da tireyle yazılan grup (–COOH). Metin katmanında
# alt simge düz rakam olarak gelir; hızlı yolda alt simge kaybolur.
_KIMYASAL_FORMUL = re.compile(r"(?<![A-Za-zÇĞİÖŞÜçğıöşü])(?:[A-Z][a-z]?\d+|[–-][A-Z]{2,}\d*)(?![a-zçğıöşü])")


def sayfa_ozetleri(yapi: dict) -> dict[int, dict]:
    """Docling yapısından sayfa başına formül ve tablo sayısı."""
    ozetler: dict[int, dict] = {}

    def say(ogeler, anahtar):
        for oge in ogeler or []:
            for sayfa in {k.get("page_no") for k in (oge.get("prov") or []) if isinstance(k, dict)}:
                if sayfa is not None:
                    ozet = ozetler.setdefault(sayfa, {"formul": 0, "tablo": 0})
                    ozet[anahtar] += 1

    try:
        say([m for m in yapi.get("texts", []) if m.get("label") == "formula"], "formul")
        say(yapi.get("tables", []), "tablo")
    except (AttributeError, TypeError):
        return {}
    return ozetler


def gorsel_model_nedeni(kaynak: str, ozet: dict | None = None) -> str | None:
    """Sayfanın görsel modele okutulması gerekiyorsa nedenini, gerekmiyorsa None döndürür.

    Otomatik kipte karar yalnızca ucuz işaretlere bakar: PDF'in metin katmanı ve Docling'in zaten
    çıkardığı yapı. Hızlı yoldan yalnızca düz metin sayfaları geçer; formül, simge, kimyasal formül, tablo,
    şekil ya da grafik içeren ve metin katmanı bozuk ya da eksik olan sayfalar modele gider. Şekilli sayfada
    model şekli metindeki yerine koyar ve açıklamasını yazar; hızlı yol bunu yapamaz. Kuşkuda model yeğlenir.
    ozet: {"formul", "tablo", "gorsel"} sayıları; gorsel, süs sayılmayan görsellerin sayısıdır.
    """
    ozet = ozet or {}
    if len(_temiz(kelimeler(kaynagi_hazirla(kaynak)))) < EN_AZ_SAYFA_KELIMESI:
        return "metin katmanı yok ya da çok az"
    if _BOZUK_KARAKTER.search(kaynak):
        return "metin katmanında çözülemeyen karakter var"
    if ozet.get("formul") or _MATEMATIK_SIMGESI.search(kaynak) or "=" in kaynak:
        return "formül ya da matematik simgesi var"
    if _KIMYASAL_FORMUL.search(kaynak):
        return "kimyasal formül var"
    if ozet.get("tablo"):
        return "tablo var"
    if ozet.get("gorsel"):
        return "şekil ya da grafik var"
    return None


def hizli_sayfa(ham: str, rapor: dict, sayfa_no: int, resim_adlari: list[str | None],
                komsular: dict[str, tuple[str, str]] | None = None) -> tuple[str, list[dict]]:
    """Otomatik kipte görsel modele gitmeyen sayfa: Docling'in sayfa Markdown'ı, hızlı kipteki onarımlarla.

    ham, Docling'in o sayfa için ürettiği Markdown'dır (görsel yer tutucularıyla). resim_adlari sayfadaki
    görsellerin belge sırasıyla dosya adlarıdır; süs sayılıp atılan görsel için None gelir.
    """
    harita = str.maketrans(rapor.get("font_aliases") or {})
    markdown = ham.translate(harita)
    for onarim in rapor.get("spacing_repairs", []):
        if onarim.get("page") == sayfa_no and "after" in onarim:
            markdown = markdown.replace(onarim["before"].translate(harita), onarim["after"], 1)
    uyarilar = []
    if markdown.count(GORSEL_YERI) == len(resim_adlari):
        for ad in resim_adlari:
            markdown = markdown.replace(GORSEL_YERI, f"![Görsel](gorseller/{ad})" if ad else "", 1)
    else:
        kalan = [ad for ad in resim_adlari if ad]
        markdown = re.sub(r"<!--.*?-->", "", markdown.replace(GORSEL_YERI, ""), flags=re.S)
        markdown, uyarilar = sona_ya_da_konuma(markdown.strip(), kalan, komsular, "Görsel")
    markdown = re.sub(r"<!--.*?-->", "", markdown, flags=re.S)
    return re.sub(r"\n{3,}", "\n\n", markdown).strip(), uyarilar


def atlanan_cumleler(markdown: str, kaynak: str) -> list[dict]:
    """Kaynakta (OCR okumasında) olup model çıktısında art arda kelimeleriyle bulunmayan cümleler.

    metin_farklari yalnızca kelimelerin çıktıda bir yerde geçip geçmediğine bakar; konu özetlerinde aynı kelimeler
    sayfa boyunca yinelendiği için atlanan bir cümlenin kelimeleri çoğu kez başka cümlelerde bulunur. Burada komşu
    kelime çiftlerine bakılır: cümlenin art arda gelen kelime çiftlerinin yarısından azı çıktıda aynı sırayla
    geçiyorsa cümle atlanmış sayılır.
    """
    model = _temiz(kelimeler(duz_metin(markdown)))
    model_ciftleri = set(zip(model, model[1:])) | set(zip(model, model[2:]))
    uyarilar = []
    for cumle in _kaynak_cumleleri(kaynagi_hazirla(kaynak)):
        temiz = _temiz(kelimeler(cumle))
        ciftler = list(zip(temiz, temiz[1:]))
        if len(temiz) >= 6 and sum(1 for c in ciftler if c in model_ciftleri) / len(ciftler) < CUMLE_KAPSAMA_ESIGI:
            uyarilar.append({"tur": "eksik_metin", "alinti": cumle[:300],
                             "metin": "OCR'ın okuduğu bu cümle dönüştürülen metinde görünmüyor; atlanmış olabilir."})
    return uyarilar


def tarama_uyarilari(markdown: str, ocr: list[tuple], alt_sinir: float | None = None,
                     ust_sinir: float | None = None) -> list[dict]:
    """Taranmış sayfada (metin katmanı yok) görsel modelin okumasını OCR okumasıyla karşılaştırır.

    Metin katmanlı sayfadaki denetimlerin OCR'a dayanan, daha temkinli karşılığıdır: kelime düzeltilmez, yalnızca
    uyarı üretilir. Dört denetim yapılır: atlanan/eklenen cümle, OCR'da bulunmayan sayı, iki okuyucunun farklı
    okuduğu kelime. OCR sayfayı güvenilir okuyamadıysa tek bir "denetlenemedi" uyarısı döner.
    alt_sinir/ust_sinir: atlanan cümle aranırken dışarıda bırakılan alt ve üst bilgi bantları (PDF birimi).
    """
    if not tarama.ocr_guvenilir_mi(ocr):
        return [{"tur": "tarama_denetlenemedi", "alinti": None,
                 "metin": "Bu sayfa taranmış (metin katmanı yok) ve OCR da güvenilir okuyamadı; görsel modelin "
                          "okuması hiçbir kanıtla karşılaştırılamadı. Sayfayı kaynak görüntüyle kendiniz karşılaştırın."}]
    metin = tarama.ocr_metni(ocr)
    eklenen = [u for u in metin_farklari(markdown, metin, "") if u["tur"] == "eklenen_metin"]
    # Formüllerdeki sayılar (üsler, alt simgeler) OCR'ın en zayıf olduğu yerdir; onları ikinci formül okuması denetler.
    # OCR sayının başına sonuna işaret yapıştırabilir ("%100" -> "26100"); sayı OCR'daki bir rakam dizisinin içinde
    # geçiyorsa bulunmuş sayılır.
    rakam_dizileri = re.findall(r"\d+", metin)
    sayilar = []
    for uyari in sayi_farklari(matematik_disi(markdown), metin):
        kalan = [s for s in uyari["alinti"].split(", ") if not any(s.replace(".", "") in d for d in rakam_dizileri)]
        if kalan:
            sayilar.append({**uyari, "alinti": ", ".join(kalan)})
    for uyari in eklenen + sayilar:
        uyari["metin"] = uyari["metin"].replace("kaynağın metin katmanında", "sayfanın OCR okumasında")
    uyarilar = atlanan_cumleler(markdown, tarama.ocr_metni(ocr, alt_sinir, ust_sinir)) + eklenen + sayilar
    return uyarilar + tarama.ayrisma_uyarisi(tarama.kelime_ayrismalari(duz_metin(markdown), ocr))


def kelime_kutulari(metin_sayfasi, font_haritasi: dict | None = None) -> list[tuple]:
    """Sayfanın metin katmanındaki kelimeler ve kutuları, okuma sırasıyla: (metin, sol, alt, sağ, üst).

    Tabloların hücre konumlarını denetlemek için kullanılır (bkz. kaynak_denetimi.konum_denetimi).
    Okunamazsa boş liste döner; o zaman konum denetimi yapılmaz.
    """
    try:
        adet = metin_sayfasi.count_chars()
        metin = metin_sayfasi.get_text_range(0, adet).translate(font_haritasi or {})
        if len(metin) != adet:
            return []
        kelimeler_, bas = [], None
        for sira in range(adet + 1):
            bosluk = sira == adet or metin[sira].isspace()
            if bosluk and bas is not None:
                kutular = [metin_sayfasi.get_charbox(i) for i in range(bas, sira)]
                kelimeler_.append((metin[bas:sira], min(k[0] for k in kutular), min(k[1] for k in kutular),
                                   max(k[2] for k in kutular), max(k[3] for k in kutular)))
                bas = None
            elif not bosluk and bas is None:
                bas = sira
        return kelimeler_
    except Exception:
        return []


def _docling_belgesi(yapi: dict):
    try:
        from docling_core.types.doc import DoclingDocument

        return DoclingDocument.model_validate(yapi)
    except Exception:
        return None


def _docling_sayfasi(belge, sayfa_no: int, kaynak: str, yer_tutuculu: bool = False) -> str:
    """Docling'in o sayfa için Markdown'ı, o da olmazsa metin katmanının düz metni.

    Model sayfayı okuyamadığında yedek olarak, otomatik kipte de düz metin sayfaları için kullanılır.
    """
    try:
        markdown = belge.export_to_markdown(page_no=sayfa_no)
        if not yer_tutuculu:
            markdown = re.sub(r"<!--.*?-->", "", markdown, flags=re.S)
        if markdown.strip():
            return markdown.strip()
    except Exception:
        pass
    return "\n\n".join(p.strip() for p in re.split(r"\n\s*\n", kaynagi_hazirla(kaynak)) if p.strip())


def guclendir(yol: Path, sonuc, baglanti: ModelBaglantisi, bildir=lambda asama, tamamlanan, toplam: None,
              sor=modele_sor, yonlendir: bool = False, ikinci_okuma: bool = False,
              onbellek: SayfaOnbellegi | None = None) -> dict:
    """PDF'i sayfa sayfa görsel modele okutur ve Docling çıktısıyla birleştirir.

    yonlendir açıksa (otomatik kip) yalnızca gereken sayfalar modele gider (bkz. gorsel_model_nedeni);
    diğerleri Docling'in çıktısıyla kalır. ikinci_okuma açıksa, denetimlerden ağır uyarıyla çıkan sayfa
    düşünme kipi açık bir kez daha okutulur ve iki okumadan daha az sorunlu olan alınır.
    """
    import pypdfium2 as pdfium

    onbellek = onbellek or SayfaOnbellegi(None)
    belge = _docling_belgesi(sonuc.source_structure)
    ozetler = sayfa_ozetleri(sonuc.source_structure) if yonlendir else {}
    rapor = getattr(sonuc, "quality_report", None) or {}
    # Gömülü fonttan çözülen özel alan karakterleri (bkz. conversion_fonts): metin katmanı, modelin okumasını
    # doğrulayan kanıttır; çözülmeden bırakılırsa o kelimeler "doğrulanamayan" çıkar ve düzeltme yapılamaz.
    font_haritasi = str.maketrans(rapor.get("font_aliases") or {})
    # Modelin yazdığı tabloları denetlemek için Docling'in doğrulanmış hücre ızgaraları.
    izgaralar, _ = kaynak_izgaralari(sonuc.source_structure, rapor)

    resimler = [v for v in sonuc.assets if v.kind == "picture"]
    secilen = gorselleri_sec([v.content for v in resimler])
    kutular = sekil_kutulari(sonuc.source_structure)
    if kutular is None or len(kutular) != len(resimler):
        kutular = [None] * len(resimler)  # Kutular bilinmiyorsa şekiller etiketlenemez; sayfa sonuna eklenir.

    # Sayfa numarasına göre: belge genelindeki şekil numarası -> (dosya adı, kutu)
    sayfa_sekilleri: dict[int, dict[int, tuple[str, object]]] = {}
    gorseller = []
    sira_adlari: dict[int, str] = {}
    for no, sira in enumerate(secilen, start=1):
        varlik, ad = resimler[sira], f"gorsel-{no}.png"
        sira_adlari[sira] = ad
        kutu = kutular[sira][1] if kutular[sira] else None
        sayfa_sekilleri.setdefault(varlik.page_number or 1, {})[no] = (ad, kutu)
        gorseller.append({"ad": ad, "tur": "gorsel", "sayfa": varlik.page_number, "icerik": varlik.content})
    for varlik in sonuc.assets:
        if varlik.kind == "table":
            gorseller.append({"ad": f"tablo-{(varlik.table_index or 0) + 1}.png", "tur": "tablo",
                              "sayfa": varlik.page_number, "icerik": varlik.content})

    # 2.1 ≈ 150 dpi. 1.5'te (108 dpi) model ϑ ile θ'yı ayıramıyordu; süre ölçülür biçimde değişmedi.
    olcek = 2.1

    # 1. Hazırlık (sırayla; pdfium aynı anda tek iş parçacığından kullanılır): her sayfanın metin katmanı
    #    okunur, hangi yoldan geçeceğine karar verilir ve modele gidecek sayfaların görüntüleri çıkarılır.
    hazirliklar: list[dict] = []
    with pdfium.PdfDocument(str(yol)) as pdf:
        toplam = len(pdf)
        sayfa_metinleri = []
        for sira in range(toplam):
            on_sayfa = pdf[sira]
            try:
                on_metin = on_sayfa.get_textpage()
                try:
                    sayfa_metinleri.append(on_metin.get_text_bounded().translate(font_haritasi))
                finally:
                    on_metin.close()
            finally:
                on_sayfa.close()
        yaygin = yaygin_kelimeler(sayfa_metinleri)
        bildir("sayfa_okuma", 0, toplam)
        for sayfa_no in range(1, toplam + 1):
            sayfa = pdf[sayfa_no - 1]
            try:
                sekiller = sayfa_sekilleri.get(sayfa_no, {})
                metin_sayfasi = sayfa.get_textpage()
                try:
                    kaynak = metin_sayfasi.get_text_bounded().translate(font_haritasi)
                    # Şekillerin içindeki yazılar metne aktarılmaz; eksik kelime denetiminde sayılmamalı.
                    sekil_ici: set[str] = set()
                    for kutu in (k[1] for k in kutular if k is not None and k[0] == sayfa_no):
                        try:
                            b = kutu.to_bottom_left_origin(sayfa.get_height())
                            sekil_ici.update(_katli(kelimeler(kaynagi_hazirla(metin_sayfasi.get_text_bounded(
                                left=b.l, bottom=b.b, right=b.r, top=b.t).translate(font_haritasi)))))
                        except Exception:
                            pass
                    # Model bir şeklin yerini bildirmezse şekil, PDF'teki komşu metnine göre yerleştirilir.
                    komsular: dict[str, tuple[str, str]] = {}
                    for ad, kutu in sekiller.values():
                        if kutu is not None:
                            try:
                                komsular[ad] = komsu_metin(metin_sayfasi, kutu, sayfa.get_width(), sayfa.get_height())
                            except Exception:
                                pass
                    govde = govde_metni(metin_sayfasi, sayfa_no, sayfa.get_width(), sayfa.get_height(),
                                        kaynak).translate(font_haritasi)
                    kutulu_kelimeler = kelime_kutulari(metin_sayfasi, font_haritasi)
                finally:
                    metin_sayfasi.close()
                bant_kelimeleri = (set(_katli(kelimeler(kaynagi_hazirla(kaynak))))
                                   - set(_katli(kelimeler(kaynagi_hazirla(govde)))))
                hazirlik = {"no": sayfa_no, "kaynak": kaynak, "sekil_ici": sekil_ici, "komsular": komsular,
                            "govde": govde, "bant": bant_kelimeleri, "kelime_kutulari": kutulu_kelimeler,
                            "adlar": {no: ad for no, (ad, _) in sekiller.items()}}
                hazirlik["neden"] = gorsel_model_nedeni(
                    kaynak, {**ozetler.get(sayfa_no, {}), "gorsel": len(sekiller)}) if yonlendir else None
                hazirlik["modele"] = not (yonlendir and hazirlik["neden"] is None)
                # Taranmış sayfa: metin katmanı yok. Kanıt olarak sayfa OCR'a da okutulur (bkz. tarama).
                hazirlik["taranmis"] = len(_temiz(kelimeler(kaynagi_hazirla(kaynak)))) < EN_AZ_SAYFA_KELIMESI
                hazirlik["yukseklik"] = sayfa.get_height()
                if hazirlik["modele"] and hazirlik["taranmis"]:
                    ocr_resmi = BytesIO()
                    sayfa.render(scale=tarama.OCR_OLCEGI).to_pil().convert("L").save(ocr_resmi, format="PNG")
                    hazirlik["ocr_resmi"] = ocr_resmi.getvalue()
                if hazirlik["modele"]:
                    etiketlenecek = {no: kutu for no, (_, kutu) in sekiller.items() if kutu is not None}
                    sayfa_resmi = sayfa.render(scale=olcek).to_pil().convert("RGB")
                    if etiketlenecek:
                        sayfa_resmi = sekilleri_etiketle(sayfa_resmi, sayfa.get_height(), olcek, etiketlenecek)
                    resim, buyuk_resim = BytesIO(), BytesIO()
                    sayfa_resmi.save(resim, format="PNG")
                    # İkinci formül okuması etiketsiz, daha yüksek çözünürlüklü görüntüyle yapılır.
                    sayfa.render(scale=2.2).to_pil().convert("RGB").save(buyuk_resim, format="PNG")
                    hazirlik.update(istem=sayfa_istemi(bool(etiketlenecek), kaynak), resim=resim.getvalue(),
                                    buyuk_resim=buyuk_resim.getvalue())
                hazirliklar.append(hazirlik)
            finally:
                sayfa.close()

    # 2. Okuma (eşzamanlı): süreyi modelin yazması belirler. Model sunucusu aynı anda birden çok isteği
    #    işleyebiliyorsa sayfalar paralel okunur; işleyemiyorsa istekler sunucuda sıraya girer, sonuç değişmez.
    def sayfayi_oku(hazirlik: dict, dusunme: bool = False) -> dict:
        try:
            ham = onbellek.sor(sor, baglanti, hazirlik["istem"], hazirlik["resim"], 8192 if dusunme else 4096, dusunme)
            markdown = benzer_harfleri_duzelt(ham)
            kapsama = sayfa_kapsamasi(markdown, hazirlik["kaynak"])
            if not markdown.strip() or (kapsama is not None and kapsama < SAYFA_KAPSAMA_ESIGI):
                return {"hata": "Görsel model bu sayfanın metninin büyük kısmını atladı"}
        except Exception:
            return {"hata": "Görsel model bu sayfayı okuyamadı"}
        okuma = {"markdown": markdown, "ikinci": None, "ikinci_okunamadi": False, "tablo_ikinci": None, "ocr": None}
        if hazirlik["taranmis"]:
            if "ocr" not in hazirlik:  # İkinci (düşünme kipli) okumada OCR yinelenmez.
                hazirlik["ocr"] = tarama.ocr_oku(hazirlik.pop("ocr_resmi"), tarama.OCR_OLCEGI, hazirlik["yukseklik"])
            okuma["ocr"] = hazirlik["ocr"]
        # Tablo ne kaynak ızgarasıyla ne kelime konumlarıyla denetlenebiliyorsa (metin katmanı yok) ikinci kez okutulur.
        # Taranmış sayfada da böyledir: OCR formüllü hücreleri güvenilir okuyamadığı için tabloya kanıt sayılmaz.
        if denetlenemeyen_tablo_var_mi(markdown, izgaralar.get(hazirlik["no"], []), hazirlik["kelime_kutulari"]):
            try:
                okuma["tablo_ikinci"] = markdown_tablolari(onbellek.sor(
                    sor, baglanti, TABLO_ISTEMI, hazirlik["buyuk_resim"], 4096))
            except Exception:
                okuma["tablo_ikinci"] = None
        if _MATEMATIK.search(markdown):
            try:
                okuma["ikinci"] = _AYRI_FORMUL.findall(onbellek.sor(
                    sor, baglanti, formul_istemi(hazirlik["kaynak"]), hazirlik["buyuk_resim"], 4096))
            except Exception:
                okuma["ikinci_okunamadi"] = True
        return okuma

    def paralel_oku(sayfalar_: list[dict], asama: str, biten: int, hepsi: int, dusunme: bool = False) -> dict[int, dict]:
        sonuclar: dict[int, dict] = {}
        bildir(asama, biten, hepsi)
        if sayfalar_:
            with ThreadPoolExecutor(max_workers=max(1, min(baglanti.eszamanli, len(sayfalar_)))) as havuz:
                isler = {havuz.submit(sayfayi_oku, h, dusunme): h["no"] for h in sayfalar_}
                for is_ in as_completed(isler):
                    sonuclar[isler[is_]] = is_.result()
                    biten += 1
                    bildir(asama, biten, hepsi)
        return sonuclar

    modele_gidenler = [h for h in hazirliklar if h["modele"]]
    okumalar = paralel_oku(modele_gidenler, "sayfa_okuma", toplam - len(modele_gidenler), toplam)

    # 3. Birleştirme: kelime düzeltme, denetimler ve şekillerin yerleştirilmesi.
    def birlestir(hazirlik: dict, okuma: dict) -> dict:
        sayfa_no, kaynak, adlar = hazirlik["no"], hazirlik["kaynak"], hazirlik["adlar"]
        sayfa_uyarilari: list[dict] = []
        sayfa_duzeltmeleri: list[dict] = []
        if "hata" in okuma:
            kaynak_turu = "docling"
            markdown = _docling_sayfasi(belge, sayfa_no, kaynak)
            sayfa_uyarilari.append({"tur": "sayfa_yedek", "alinti": None,
                                    "metin": f"{okuma['hata']}; sayfa yalnızca metin çıkarmayla dönüştürüldü. "
                                             "Formüller ve okuma sırası kaynakla karşılaştırılmalı."})
            markdown, ek_uyarilar = sona_ya_da_konuma(markdown, list(adlar.values()), hazirlik["komsular"])
            sayfa_uyarilari += ek_uyarilar
        else:
            kaynak_turu = "gorsel"
            # Şekil işaretleri kelime denetimine girmesin diye önce görsele bağlanır.
            markdown, eslesme_uyarilari = sekilleri_yerlestir(okuma["markdown"], adlar, hazirlik["komsular"])
            korunan = re.split(r"(!\[[^\]]*\]\([^)]*\))", markdown)
            dogrulanamayan = []
            # Taranmış sayfada metin katmanı boştur; ona dayanan denetimler her kelimeyi, cümleyi ve sayıyı
            # "kaynakta yok" diye işaretlerdi. Orada bu denetimler atlanır, yerine OCR karşılaştırması yapılır.
            taranmis = hazirlik["taranmis"]
            for sira in range(0, len(korunan), 2) if not taranmis else ():
                korunan[sira], d, g = kelimeleri_duzelt(korunan[sira], kaynak, markdown)
                sayfa_duzeltmeleri += d
                dogrulanamayan += g
            markdown = "".join(korunan)
            if dogrulanamayan:
                ornekler = list(dict.fromkeys(dogrulanamayan))
                sayfa_uyarilari.append({
                    "tur": "dogrulanamayan_kelime", "alinti": ", ".join(ornekler[:20]),
                    "metin": f"Bu sayfada {len(dogrulanamayan)} kelime kaynağın metin katmanıyla doğrulanamadı; "
                             "model değiştirmiş ya da şeklin içinden okumuş olabilir. Kaynakla karşılaştırın."})
            if not taranmis:
                sayfa_uyarilari += (metin_farklari(markdown, kaynak, hazirlik["govde"]) + sayi_farklari(markdown, kaynak)
                                    + simge_farklari(markdown, kaynak)
                                    + sayim_farklari(markdown, kaynak, sayfa_duzeltmeleri,
                                                     yaygin | hazirlik["sekil_ici"] | hazirlik["bant"]))
            sayfa_uyarilari += formul_uyarilari(markdown)
            # Derlenen ama kaynakla uyuşmayan formül: cümle içi formüller metin katmanıyla karşılaştırılır.
            if not taranmis:
                sayfa_uyarilari += formul_kaynak_farklari(markdown, kaynak)
            if okuma["ikinci"] is not None:
                sayfa_uyarilari += formulleri_karsilastir(_AYRI_FORMUL.findall(markdown), okuma["ikinci"])
                # Benzerlik eşiğini geçen ama tek bir simgede ayrışan okumalar.
                isaretli = {u["alinti"] for u in sayfa_uyarilari if u["tur"] == "formul_uyusmazligi"}
                sayfa_uyarilari += [u for u in okuma_farklari(_AYRI_FORMUL.findall(markdown), okuma["ikinci"])
                                    if u["alinti"] not in isaretli]
                # Cümle içi formüller (kesirli ve köklüler dahil) de ikinci okumayla karşılaştırılır.
                sayfa_uyarilari += satir_ici_okuma_farklari(satir_ici_formuller(markdown), okuma["ikinci"])
            elif okuma["ikinci_okunamadi"]:
                sayfa_uyarilari.append({"tur": "formul_denetlenemedi", "alinti": None,
                                        "metin": "Bu sayfadaki formüller ikinci kez okunamadı; kaynakla karşılaştırın."})
            # Modelin yazdığı tablolar, kaynağın hücre ızgarasıyla hücre hücre karşılaştırılır.
            ocr = okuma.get("ocr")
            if ocr is not None:
                sayfa_uyarilari += tarama_uyarilari(
                    markdown, ocr, hazirlik["yukseklik"] * ALT_BANT,
                    hazirlik["yukseklik"] * (1 - ILK_SAYFA_UST_BANDI) if sayfa_no == 1 else None)
            sayfa_uyarilari += sayfa_tablo_uyarilari(
                markdown, izgaralar.get(sayfa_no, []), hazirlik["kelime_kutulari"],
                bool(_BOZUK_KARAKTER.search(kaynak)), okuma.get("tablo_ikinci"))[0]
            sayfa_uyarilari += eslesme_uyarilari
        return {"markdown": markdown, "uyarilar": sayfa_uyarilari, "duzeltmeler": sayfa_duzeltmeleri,
                "kaynak": kaynak_turu, "ikinciOkuma": None,
                "denetim": ("ocr" if tarama.ocr_guvenilir_mi(okuma.get("ocr") or []) else "yok") if hazirlik["taranmis"]
                           else "metin_katmani"}

    sonuclar: dict[int, dict] = {h["no"]: birlestir(h, okumalar[h["no"]]) for h in modele_gidenler}

    # 4. İkinci okuma: ağır uyarıyla çıkan sayfa düşünme kipi açık yeniden okutulur; daha az sorunlu olan kalır.
    if ikinci_okuma:
        agirlar = [h for h in modele_gidenler if ikinci_okuma_gerekli(sonuclar[h["no"]]["uyarilar"])]
        for sayfa_no, okuma in paralel_oku(agirlar, "ikinci_okuma", 0, len(agirlar), dusunme=True).items():
            hazirlik = next(h for h in agirlar if h["no"] == sayfa_no)
            yeni = birlestir(hazirlik, okuma)
            ilk_puan, yeni_puan = sayfa_puani(sonuclar[sayfa_no]["uyarilar"]), sayfa_puani(yeni["uyarilar"])
            secildi = yeni_puan < ilk_puan
            if secildi:
                sonuclar[sayfa_no] = yeni
            sonuclar[sayfa_no]["ikinciOkuma"] = {"secildi": secildi, "ilkPuan": ilk_puan, "ikinciPuan": yeni_puan}

    bolumler, sayfalar, uyarilar, duzeltmeler = [], [], [], []
    for hazirlik in hazirliklar:
        sayfa_no = hazirlik["no"]
        if hazirlik["modele"]:
            sayfa = sonuclar[sayfa_no]
        else:
            markdown, sayfa_uyarilari = hizli_sayfa(
                _docling_sayfasi(belge, sayfa_no, hazirlik["kaynak"], yer_tutuculu=True), rapor, sayfa_no,
                [sira_adlari.get(sira) for sira, v in enumerate(resimler) if (v.page_number or 1) == sayfa_no],
                hazirlik["komsular"])
            # Docling formülü kendi çıkardıysa o da çizilebilir olmalı.
            sayfa = {"markdown": markdown, "uyarilar": sayfa_uyarilari + formul_uyarilari(markdown),
                     "duzeltmeler": [], "kaynak": "hizli", "ikinciOkuma": None, "denetim": "metin_katmani"}
        bolumler.append(f"<!-- sayfa: {sayfa_no} -->\n\n{sayfa['markdown'].strip()}")
        uyarilar += [{"tur": u["tur"], "sayfalar": [sayfa_no], "metin": u["metin"], "alinti": u.get("alinti")}
                     for u in sayfa["uyarilar"]]
        duzeltmeler += [{**d, "sayfa": sayfa_no} for d in sayfa["duzeltmeler"]]
        sayfalar.append({"no": sayfa_no, "kaynak": sayfa["kaynak"], "neden": hazirlik["neden"],
                         "ikinciOkuma": sayfa["ikinciOkuma"], "denetim": sayfa["denetim"]})

    return {"markdown": "\n\n".join(bolumler) + "\n", "gorseller": gorseller, "uyarilar": uyarilar,
            "duzeltmeler": duzeltmeler, "sayfalar": sayfalar, "atilanGorselSayisi": len(resimler) - len(secilen),
            "onbellektenOkuma": onbellek.isabet}
