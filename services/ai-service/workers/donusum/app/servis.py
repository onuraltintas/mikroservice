"""Kaynak belgeyi Markdown'a çeviren küçük HTTP servisi.

Yalnızca ai-service tarafından, aynı makineden çağrılır. Belge saklamaz: yüklenen dosya
geçici klasörde işlenir ve yanıt döndükten sonra silinir. Tek kalıcı iz, görsel modelin sayfa
okumalarının geçici önbelleğidir (DONUSUM_ONBELLEK; 14 günden eski kayıtlar silinir, "kapali" ise tutulmaz).
"""

import asyncio
import base64
import os
import re
import tempfile
import time
from pathlib import Path

from fastapi import FastAPI, Form, HTTPException, UploadFile
from fastapi.concurrency import run_in_threadpool

from app.conversion import (
    _MEANINGFUL_TEXT,
    SUPPORTED_CONVERTIBLE_SUFFIXES,
    ConversionQualityError,
    ConversionUnavailableError,
    ConvertedAsset,
    ConvertedContent,
    _convert_once,
)

from app.guclendirme import ModelBaglantisi, SayfaOnbellegi, guclendir

EN_BUYUK_DOSYA = 50 * 1024 * 1024
EN_FAZLA_ESZAMANLI_SAYFA = 8
_ONBELLEK_AYARI = os.environ.get("DONUSUM_ONBELLEK", str(Path(tempfile.gettempdir()) / "ai_teach-sayfa-onbellegi"))
ONBELLEK_KLASORU = None if _ONBELLEK_AYARI.strip().lower() in {"", "kapali"} else Path(_ONBELLEK_AYARI)
GORSEL_YER_TUTUCU = "<!-- image -->"
_KONULAB_ISARETI = re.compile(r"[ \t]*<!-- konulab-table(?:-body)?:\d+(?::(?:start|end))? -->[ \t]*\n?")
_FAZLA_BOS_SATIR = re.compile(r"\n{3,}")

_UYARI_METINLERI = {
    "formula_not_decoded": "Formül okunamadı; kaynak belgeden kontrol edilip elle yazılmalı.",
    "font_mapping": "Bu metinde belgenin özel fontundan çözülemeyen karakterler var.",
    "suspicious_spacing": "Türkçe harflerin çevresinde şüpheli boşluklar var; kelimeler bölünmüş olabilir.",
    "asset_coverage": "Belgedeki bazı tablo ya da görseller dışa aktarılamadı.",
}

app = FastAPI(title="EduPlatform belge dönüştürme işçisi", docs_url=None, redoc_url=None)

# Docling modelleri GPU belleğini paylaşır; aynı anda tek belge işlenir.
_kilit = asyncio.Lock()

# İşlenen belgenin aşaması; ai_teach bunu yöneticiye göstermek için /durum ile okur.
_durum: dict = {"asama": None, "sayfaSayisi": None, "baslangic": None, "tamamlanan": None, "toplam": None}


def _asama(ad: str | None, **ek) -> None:
    _durum.update(asama=ad, **ek)


def sayfa_say(yol: Path) -> int | None:
    """PDF'in sayfa sayısını dönüşüm başlamadan, hızlıca okur; başka türlerde bilinmez."""
    if yol.suffix.lower() != ".pdf":
        return None
    try:
        import pypdfium2 as pdfium
        with pdfium.PdfDocument(str(yol)) as pdf:
            return len(pdf)
    except Exception:
        return None


def asamali_donustur(yol: Path, donustur=_convert_once) -> ConvertedContent:
    """conversion.convert_to_markdown ile aynı kurallar; farkı, aşamaları bildirmesidir.

    Önce OCR'sız dönüştürülür. PDF'ten anlamlı metin çıkmadıysa belge taranmış sayılır ve
    yalnızca o zaman OCR ile yinelenir. Yine yeterli metin yoksa boş çıktı yerine hata verilir.
    """
    _asama("metin")
    sonuc = donustur(yol, use_ocr=False)
    anlamli = len(_MEANINGFUL_TEXT.findall(sonuc.markdown))
    if yol.suffix.lower() == ".pdf" and anlamli < 200:
        _asama("ocr")
        sonuc = donustur(yol, use_ocr=True)
        anlamli = len(_MEANINGFUL_TEXT.findall(sonuc.markdown))
    if anlamli < 40:
        raise ConversionQualityError(
            "Dönüşümden yeterli metin alınamadı. Dosyayı ya da tarama kalitesini kontrol edin.")
    return sonuc


def gorselleri_bagla(markdown: str, varliklar: tuple[ConvertedAsset, ...]) -> tuple[str, list[dict], list[dict]]:
    """Görselleri adlandırır ve Markdown'daki yer tutucuları resim bağlantısına çevirir.

    Docling her şeklin yerine bir yer tutucu bırakır. Dışa aktarılan şekil sayısı yer
    tutucu sayısıyla aynıysa sırayla eşleştirilir; değilse hangi görselin nereye ait
    olduğu bilinemeyeceği için bağlantı kurulmaz ve inceleme uyarısı düşülür.
    """
    gorseller: list[dict] = []
    uyarilar: list[dict] = []
    sekiller = []
    for varlik in varliklar:
        if varlik.kind == "table":
            ad = f"tablo-{(varlik.table_index or 0) + 1}.png"
        else:
            ad = f"gorsel-{len(sekiller) + 1}.png"
            sekiller.append(ad)
        gorseller.append({
            "ad": ad,
            "tur": "tablo" if varlik.kind == "table" else "gorsel",
            "sayfa": varlik.page_number,
            "icerik": base64.b64encode(varlik.content).decode("ascii"),
        })

    yer_tutucu_sayisi = markdown.count(GORSEL_YER_TUTUCU)
    if yer_tutucu_sayisi == len(sekiller):
        for sira, ad in enumerate(sekiller, start=1):
            markdown = markdown.replace(GORSEL_YER_TUTUCU, f"![Görsel {sira}](gorseller/{ad})", 1)
    elif yer_tutucu_sayisi or sekiller:
        uyarilar.append({
            "tur": "gorsel_eslesmesi",
            "sayfalar": [],
            "metin": f"Metinde {yer_tutucu_sayisi} görsel yeri var ama {len(sekiller)} görsel dışa aktarıldı; "
                     "görseller metne bağlanmadı, yerleri elle kontrol edilmeli.",
            "alinti": None,
        })
    return markdown, gorseller, uyarilar


def uyarilari_cevir(sorunlar: list[dict]) -> list[dict]:
    """Dönüştürücünün kalite sorunlarını inceleme ekranında gösterilecek biçime getirir."""
    uyarilar = []
    for sorun in sorunlar:
        tur = sorun.get("type", "diger")
        alinti = sorun.get("text")
        if tur == "table_structure":
            metin, alinti = alinti or "Tablo yapısı kaynak görselden kontrol edilmeli.", None
        else:
            metin = _UYARI_METINLERI.get(tur, "Bu bölüm kaynak belgeden kontrol edilmeli.")
        uyarilar.append({
            "tur": tur,
            "sayfalar": [sayfa for sayfa in sorun.get("pages", []) if sayfa is not None],
            "metin": metin,
            "alinti": alinti[:300] if alinti else None,
        })
    return uyarilar


def hizli_sayfa_sorunlari(sorunlar: list[dict], hizli_sayfalar: set[int]) -> list[dict]:
    """Docling'in kalite sorunlarından, tamamı Docling çıktısıyla kalan sayfalara ait olanlar."""
    return [sorun for sorun in sorunlar
            if (sayfalar := [s for s in sorun.get("pages", []) if s is not None]) and set(sayfalar) <= hizli_sayfalar]


def markdownu_temizle(markdown: str) -> str:
    """KonuLab'in iç tablo işaretlerini atar; içerik değişmez."""
    return _FAZLA_BOS_SATIR.sub("\n\n", _KONULAB_ISARETI.sub("", markdown)).strip() + "\n"


@app.get("/saglik")
def saglik() -> dict:
    return {"durum": "hazir"}


@app.get("/durum")
def durum() -> dict:
    """Şu an işlenen belgenin aşaması. Boştaysa asama null döner."""
    baslangic = _durum["baslangic"]
    return {
        "asama": _durum["asama"],
        "sayfaSayisi": _durum["sayfaSayisi"],
        "gecenSaniye": None if baslangic is None else round(time.monotonic() - baslangic),
        "tamamlanan": _durum["tamamlanan"],
        "toplam": _durum["toplam"],
    }


@app.post("/donustur")
async def donustur(
    dosya: UploadFile,
    kip: str = Form("hizli"),
    modelAdresi: str | None = Form(None),
    modelAdi: str | None = Form(None),
    modelAnahtari: str | None = Form(None),
    dusunmeKapali: bool = Form(False),
    eszamanliSayfa: int = Form(1),
    ikinciOkuma: bool = Form(False),
) -> dict:
    """Belgeyi Markdown'a çevirir.

    kip "guclendirilmis" ise ve bir görsel model bağlantısı verildiyse PDF sayfaları ayrıca
    görsel modele okutulur ve iki çıktı birleştirilir. kip "otomatik" ise yalnızca gereken sayfalar
    (formül, simge, tablo, şekil, bozuk ya da eksik metin katmanı) modele gider. Aksi halde yalnızca Docling
    kullanılır. eszamanliSayfa, modele aynı anda gönderilecek sayfa sayısıdır. ikinciOkuma açıksa ağır
    uyarıyla çıkan sayfa düşünme kipi açık bir kez daha okutulur.
    """
    uzanti = Path(dosya.filename or "").suffix.lower()
    if uzanti not in SUPPORTED_CONVERTIBLE_SUFFIXES:
        raise HTTPException(status_code=415, detail="Bu dosya türü dönüştürülemiyor.")

    icerik = await dosya.read(EN_BUYUK_DOSYA + 1)
    if len(icerik) > EN_BUYUK_DOSYA:
        raise HTTPException(status_code=413, detail="Dosya 50 MB sınırını aşıyor.")
    if uzanti == ".pdf" and not icerik.startswith(b"%PDF-"):
        raise HTTPException(status_code=415, detail="Dosya geçerli bir PDF değil.")

    guclendirilecek = kip in {"guclendirilmis", "otomatik"} and uzanti == ".pdf" and bool(modelAdresi and modelAdi)
    guclu = None
    async with _kilit:
        with tempfile.TemporaryDirectory(prefix="donusum-") as klasor:
            # İstemcinin verdiği dosya adı diske yazılmaz; yalnızca uzantısı kullanılır.
            yol = Path(klasor) / f"kaynak{uzanti}"
            yol.write_bytes(icerik)
            _asama("hazirlaniyor", sayfaSayisi=sayfa_say(yol), baslangic=time.monotonic())
            try:
                sonuc = await run_in_threadpool(asamali_donustur, yol)
                rapor = sonuc.quality_report
                if guclendirilecek:
                    baglanti = ModelBaglantisi(modelAdresi, modelAdi, modelAnahtari or None, dusunmeKapali,
                                               eszamanli=max(1, min(eszamanliSayfa, EN_FAZLA_ESZAMANLI_SAYFA)))
                    guclu = await run_in_threadpool(
                        guclendir, yol, sonuc, baglanti,
                        lambda asama, tamamlanan, toplam: _asama(asama, tamamlanan=tamamlanan, toplam=toplam),
                        yonlendir=kip == "otomatik", ikinci_okuma=ikinciOkuma,
                        onbellek=SayfaOnbellegi(ONBELLEK_KLASORU))
                else:
                    _asama("gorseller")
                    markdown, gorseller, eslesme_uyarilari = gorselleri_bagla(
                        markdownu_temizle(sonuc.markdown), sonuc.assets)
            except ConversionQualityError as hata:
                raise HTTPException(status_code=422, detail=str(hata)) from hata
            except ConversionUnavailableError as hata:
                raise HTTPException(status_code=503, detail=str(hata)) from hata
            finally:
                _asama(None, sayfaSayisi=None, baslangic=None, tamamlanan=None, toplam=None)

    ortak = {
        "donusturucu": sonuc.converter,
        "donusturucuSurumu": sonuc.converter_version,
        "ocrKullanildi": sonuc.ocr_used,
        "sayfaSayisi": sonuc.page_count,
        "tabloSayisi": sonuc.table_count,
        "gorselSayisi": sonuc.image_count,
        "formulSayisi": len(rapor.get("formulas", [])),
        "duzeltilenBosluk": sum(1 for onarim in rapor.get("spacing_repairs", []) if "after" in onarim),
        "duzeltilenFontKarakteri": rapor.get("corrected_font_characters", 0),
    }
    if guclu is not None:
        # Docling'in kendi uyarıları yalnızca Docling çıktısıyla kalan sayfalar için gösterilir;
        # görsel modelin okuduğu sayfalarda o metin kullanılmaz.
        hizli_sayfalar = {s["no"] for s in guclu["sayfalar"] if s["kaynak"] == "hizli"}
        model_sayfasi = sum(1 for s in guclu["sayfalar"] if s["kaynak"] == "gorsel")
        return {
            **ortak,
            "kip": kip,
            "gorselModeli": modelAdi if model_sayfasi else None,
            "modelSayfaSayisi": model_sayfasi,
            "markdown": guclu["markdown"],
            "formulSayisi": len(re.findall(r"\$\$.+?\$\$", guclu["markdown"], re.S)),
            "uyarilar": guclu["uyarilar"] + uyarilari_cevir(hizli_sayfa_sorunlari(rapor.get("issues", []), hizli_sayfalar)),
            "duzeltmeler": guclu["duzeltmeler"],
            "sayfalar": guclu["sayfalar"],
            "atilanGorselSayisi": guclu["atilanGorselSayisi"],
            "onbellektenOkuma": guclu["onbellektenOkuma"],
            "ikinciOkunanSayfa": sum(1 for s in guclu["sayfalar"] if s["ikinciOkuma"]),
            "gorseller": [{**g, "icerik": base64.b64encode(g["icerik"]).decode("ascii")} for g in guclu["gorseller"]],
        }
    return {
        **ortak,
        "kip": "hizli",
        "gorselModeli": None,
        "modelSayfaSayisi": 0,
        "markdown": markdown,
        "uyarilar": uyarilari_cevir(rapor.get("issues", [])) + eslesme_uyarilari,
        "duzeltmeler": [],
        "sayfalar": [],
        "atilanGorselSayisi": 0,
        "gorseller": gorseller,
    }
