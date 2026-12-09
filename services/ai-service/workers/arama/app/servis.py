"""Arama servisinin HTTP katmanı. Yalnızca aynı makinedeki ai-service erişir (127.0.0.1).

İş kuralı içermez: istekleri doğrular, `AramaMotoru`na iletir, hataları durum koduna çevirir.
"""

from functools import lru_cache
import threading

from fastapi import FastAPI, HTTPException
from pydantic import BaseModel, Field

from app.ayarlar import ayarlari_oku, cihazi_sec
from app.gomme import GommeHatasi, SeyrekGomucu, YogunGomucu
from app.motor import AramaMotoru, IndekslenecekBelge
from app.vektor_deposu import VektorDeposu, VektorDeposuHatasi

app = FastAPI(title="EduPlatform arama işçisi")
_kilit = threading.Lock()   # Gömme modeli tek; indeksleme ve arama GPU'yu sırayla kullanır.


@lru_cache
def _depo() -> VektorDeposu:
    from qdrant_client import QdrantClient

    ayarlar = ayarlari_oku()
    return VektorDeposu(QdrantClient(url=ayarlar.qdrant_adresi, timeout=30), ayarlar.koleksiyon)


@lru_cache
def _motor() -> AramaMotoru:
    ayarlar = ayarlari_oku()
    return AramaMotoru(YogunGomucu(ayarlar.gomme_modeli, cihazi_sec(ayarlar.cihaz), ayarlar.toplu_is),
                       SeyrekGomucu(), _depo())


class BelgeIstegi(BaseModel):
    surum: str = Field(min_length=1, max_length=200)
    konuId: str | None = Field(default=None, max_length=64)
    belgeAdi: str = Field(default="", max_length=300)
    metin: str = Field(max_length=5_000_000)
    baglamPayi: int = Field(default=0, ge=0, le=256)
    baglamlar: list[str | None] | None = None


class ParcalamaIstegi(BaseModel):
    metin: str = Field(max_length=5_000_000)
    baglamPayi: int = Field(default=0, ge=0, le=256)


class AramaIstegi(BaseModel):
    sorgu: str = Field(min_length=1, max_length=2_000)
    adet: int = Field(default=6, ge=1, le=30)
    konuIdleri: list[str] | None = None
    belgeIdleri: list[str] | None = None


class GommeIstegi(BaseModel):
    metinler: list[str] = Field(min_length=1, max_length=500)


def _calistir(islem):
    try:
        with _kilit:
            return islem()
    except (GommeHatasi, VektorDeposuHatasi) as hata:
        raise HTTPException(status_code=503, detail=str(hata)) from hata
    except ValueError as hata:
        raise HTTPException(status_code=422, detail=str(hata)) from hata


@app.get("/saglik")
def saglik():
    ayarlar = ayarlari_oku()
    return {"durum": "hazir", "vektorDeposu": _depo().hazir_mi(), "koleksiyon": ayarlar.koleksiyon,
            "gommeModeli": ayarlar.gomme_modeli, "modelYuklu": _motor.cache_info().currsize > 0}


@app.get("/belgeler")
def belgeler():
    """İndeksteki belgeler ve sürümleri; çağıran bununla kendi kayıtlarını karşılaştırır."""
    ozet = _calistir(lambda: _depo().belgeler())
    return [{"belgeId": belge, "surum": surum, "parcaSayisi": sayi}
            for belge, surumler in ozet.items() for surum, sayi in surumler.items()]


@app.put("/belgeler/{belge_id}")
def indeksle(belge_id: str, istek: BelgeIstegi):
    sonuc = _calistir(lambda: _motor().indeksle(IndekslenecekBelge(
        belge_id, istek.surum, istek.konuId, istek.belgeAdi, istek.metin, istek.baglamlar, istek.baglamPayi)))
    return {"belgeId": belge_id, "surum": istek.surum, "parcaSayisi": sonuc.parca_sayisi,
            "baglamliParca": sonuc.baglamli}


@app.post("/parcala")
def parcala(istek: ParcalamaIstegi):
    """Belgenin indekslenirken bölüneceği parçalar; çağıran bunlara arama bağlamı yazıp indekslemeye geri verir."""
    parcalar = _calistir(lambda: _motor().parcala(istek.metin, istek.baglamPayi))
    return [{"sira": sira, "baslikYolu": " > ".join(p.baslik_yolu), "metin": p.metin, "tur": p.tur}
            for sira, p in enumerate(parcalar)]


@app.delete("/belgeler/{belge_id}", status_code=204)
def sil(belge_id: str):
    _calistir(lambda: _depo().belgeyi_sil(belge_id))


@app.post("/gom")
def gom(istek: GommeIstegi):
    """Metinlerin yoğun vektörleri (normalleştirilmiş). Çağıran benzerliği kendisi hesaplar (ör. yinelenen soru denetimi)."""
    metinler = [m[:4000] for m in istek.metinler]
    return {"vektorler": _calistir(lambda: _motor().benzerlik_vektorleri(metinler))}


@app.post("/ara")
def ara(istek: AramaIstegi):
    isabetler = _calistir(lambda: _motor().ara(istek.sorgu, istek.adet, istek.konuIdleri, istek.belgeIdleri))
    return [{"puan": round(i.puan, 6), "benzerlik": None if i.benzerlik is None else round(i.benzerlik, 4), "belgeId": i.alanlar["belge_id"], "surum": i.alanlar["surum"],
             "sira": i.alanlar["sira"], "konuId": i.alanlar.get("konu_id"), "belgeAdi": i.alanlar.get("belge_adi"),
             "baslikYolu": i.alanlar["baslik_yolu"], "metin": i.alanlar["metin"], "tur": i.alanlar["tur"],
             "satirBas": i.alanlar["satir_bas"], "satirSon": i.alanlar["satir_son"],
             "sayfaBas": i.alanlar.get("sayfa_bas"), "sayfaSon": i.alanlar.get("sayfa_son")} for i in isabetler]
