"""Qdrant'taki parça vektörleri için tek erişim noktası (KonuLab `vector_store.py` dosyasından uyarlanmıştır).

Parçanın metni de Qdrant'ta saklanır: arama sonucu başka bir veritabanına gitmeden döner ve PostgreSQL büyümez.
Her nokta belgenin kimliğini ve çağıranın verdiği sürüm damgasını taşır; hangi sürümün geçerli olduğuna bu
servis değil çağıran (ai_teach API) karar verir.
"""

from dataclasses import dataclass
from typing import Any
import uuid

from qdrant_client import QdrantClient
from qdrant_client.http import models as qm


class VektorDeposuHatasi(RuntimeError):
    pass


@dataclass(frozen=True)
class ParcaKaydi:
    belge_id: str
    surum: str
    sira: int
    konu_id: str | None
    belge_adi: str
    baslik_yolu: str
    metin: str
    tur: str
    satir_bas: int
    satir_son: int
    sayfa_bas: int | None
    sayfa_son: int | None
    yogun: list[float]
    seyrek_indisler: list[int]
    seyrek_degerler: list[float]
    arama_baglami: str | None = None   # gömmeye katılan bağlam; yalnızca izlenebilirlik için saklanır


@dataclass(frozen=True)
class Isabet:
    puan: float                 # birleşik sıra puanı (RRF); yalnızca sıralama içindir, ölçeği anlamlı değildir
    alanlar: dict[str, Any]
    benzerlik: float | None     # sorguyla anlam yakınlığı (kosinüs); anlam aramasının adayları arasında değilse None


_AD_ALANI = uuid.UUID("6b1f3f0e-6c1d-4b53-9d5e-2a1c5f0e7a11")


def nokta_kimligi(belge_id: str, surum: str, sira: int) -> str:
    """Aynı belge, sürüm ve sıra her zaman aynı noktayı verir: yinelenen indeksleme çoğaltmaz."""
    return str(uuid.uuid5(_AD_ALANI, f"{belge_id}:{surum}:{sira}"))


class VektorDeposu:
    # Anlamsal yakınlık ana sinyaldir; kelime eşleşmesi terim ve kısaltmalarda destek verir (KonuLab ağırlıkları).
    YOGUN_AGIRLIK, SEYREK_AGIRLIK, RRF_K = 0.72, 0.28, 60

    def __init__(self, istemci: QdrantClient, koleksiyon: str) -> None:
        self._istemci, self.koleksiyon = istemci, koleksiyon

    def hazir_mi(self) -> bool:
        try:
            self._istemci.get_collections()
            return True
        except Exception:
            return False

    def _koleksiyonu_hazirla(self, boyut: int) -> None:
        if self._istemci.collection_exists(self.koleksiyon):
            return
        self._istemci.create_collection(
            collection_name=self.koleksiyon,
            vectors_config={"yogun": qm.VectorParams(size=boyut, distance=qm.Distance.COSINE)},
            sparse_vectors_config={"seyrek": qm.SparseVectorParams(modifier=qm.Modifier.IDF)})
        for alan in ("belge_id", "konu_id", "surum"):
            self._istemci.create_payload_index(self.koleksiyon, alan, qm.PayloadSchemaType.KEYWORD)

    @staticmethod
    def _belge_suzgeci(belge_id: str) -> qm.FieldCondition:
        return qm.FieldCondition(key="belge_id", match=qm.MatchValue(value=belge_id))

    def belgeyi_yaz(self, belge_id: str, surum: str, kayitlar: list[ParcaKaydi]) -> None:
        """Belgenin yeni sürümünü yazar, sonra eski sürümlerin noktalarını siler (arama hiç boş kalmaz)."""
        try:
            if kayitlar:
                self._koleksiyonu_hazirla(len(kayitlar[0].yogun))
                noktalar = [qm.PointStruct(
                    id=nokta_kimligi(k.belge_id, k.surum, k.sira),
                    vector={"yogun": k.yogun,
                            "seyrek": qm.SparseVector(indices=k.seyrek_indisler, values=k.seyrek_degerler)},
                    payload={"belge_id": k.belge_id, "surum": k.surum, "sira": k.sira, "konu_id": k.konu_id,
                             "belge_adi": k.belge_adi, "baslik_yolu": k.baslik_yolu, "metin": k.metin, "tur": k.tur,
                             "satir_bas": k.satir_bas, "satir_son": k.satir_son,
                             "sayfa_bas": k.sayfa_bas, "sayfa_son": k.sayfa_son,
                             "arama_baglami": k.arama_baglami}) for k in kayitlar]
                self._istemci.upsert(collection_name=self.koleksiyon, points=noktalar, wait=True)
            if self._istemci.collection_exists(self.koleksiyon):
                eski = qm.Filter(must=[self._belge_suzgeci(belge_id)],
                                 must_not=[qm.FieldCondition(key="surum", match=qm.MatchValue(value=surum))]
                                 if kayitlar else None)
                self._istemci.delete(collection_name=self.koleksiyon, points_selector=qm.FilterSelector(filter=eski),
                                     wait=True)
        except Exception as hata:
            raise VektorDeposuHatasi("Parçalar vektör deposuna yazılamadı.") from hata

    def belgeyi_sil(self, belge_id: str) -> None:
        self.belgeyi_yaz(belge_id, "", [])

    def belgeler(self) -> dict[str, dict[str, int]]:
        """İndeksteki belgeler: {belge_id: {sürüm: parça sayısı}}."""
        ozet: dict[str, dict[str, int]] = {}
        try:
            if not self._istemci.collection_exists(self.koleksiyon):
                return ozet
            konum = None
            while True:
                noktalar, konum = self._istemci.scroll(self.koleksiyon, limit=512, offset=konum,
                                                       with_payload=["belge_id", "surum"], with_vectors=False)
                for nokta in noktalar:
                    surumler = ozet.setdefault(nokta.payload["belge_id"], {})
                    surumler[nokta.payload["surum"]] = surumler.get(nokta.payload["surum"], 0) + 1
                if konum is None:
                    return ozet
        except Exception as hata:
            raise VektorDeposuHatasi("İndeksteki belgeler okunamadı.") from hata

    def ara(self, yogun: list[float], seyrek_indisler: list[int], seyrek_degerler: list[float], adet: int,
            konu_idleri: list[str] | None = None, belge_idleri: list[str] | None = None) -> list[Isabet]:
        """Anlam ve kelime aramasını ayrı ayrı yapar, sıralarını ağırlıklı RRF ile birleştirir.

        İki aramanın ham puanları aynı ölçekte olmadığı için puan değil sıra birleştirilir.
        """
        kosullar = []
        if konu_idleri:
            kosullar.append(qm.FieldCondition(key="konu_id", match=qm.MatchAny(any=konu_idleri)))
        if belge_idleri:
            kosullar.append(qm.FieldCondition(key="belge_id", match=qm.MatchAny(any=belge_idleri)))
        suzgec = qm.Filter(must=kosullar) if kosullar else None
        try:
            if not self._istemci.collection_exists(self.koleksiyon):
                return []
            aday = adet * 4
            listeler = [(self.YOGUN_AGIRLIK, self._istemci.query_points(
                self.koleksiyon, query=yogun, using="yogun", query_filter=suzgec, limit=aday, with_payload=True).points)]
            if seyrek_indisler:
                listeler.append((self.SEYREK_AGIRLIK, self._istemci.query_points(
                    self.koleksiyon, query=qm.SparseVector(indices=seyrek_indisler, values=seyrek_degerler),
                    using="seyrek", query_filter=suzgec, limit=aday, with_payload=True).points))
        except Exception as hata:
            raise VektorDeposuHatasi("Vektör deposunda arama yapılamadı.") from hata
        benzerlikler = {str(n.id): float(n.score) for n in listeler[0][1]}
        adaylar: dict[str, tuple[Any, float]] = {}
        for agirlik, noktalar in listeler:
            for sira, nokta in enumerate(noktalar, start=1):
                onceki = adaylar.get(str(nokta.id))
                adaylar[str(nokta.id)] = (nokta, (onceki[1] if onceki else 0.0) + agirlik / (self.RRF_K + sira))
        sirali = sorted(adaylar.values(), key=lambda a: a[1], reverse=True)[:adet]
        return [Isabet(puan, dict(nokta.payload), benzerlikler.get(str(nokta.id))) for nokta, puan in sirali]
