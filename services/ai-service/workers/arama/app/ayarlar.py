"""Servis ayarları; hepsi ortam değişkeninden okunur."""

from dataclasses import dataclass
import os


@dataclass(frozen=True)
class Ayarlar:
    qdrant_adresi: str = "http://vektor-deposu:6333"
    # Gömme modeli ya da seyrek kodlama değişirse yeni koleksiyon adı verilir; eski indeks bozulmaz.
    koleksiyon: str = "eduplatform_parcalar_e5_large_bm25tr_v1"
    gomme_modeli: str = "ytu-ce-cosmos/turkish-e5-large"
    cihaz: str = "auto"      # "auto": GPU varsa cuda, yoksa cpu
    toplu_is: int = 16


def ayarlari_oku() -> Ayarlar:
    v = Ayarlar()
    return Ayarlar(
        qdrant_adresi=os.environ.get("ARAMA_QDRANT_ADRESI", v.qdrant_adresi),
        koleksiyon=os.environ.get("ARAMA_KOLEKSIYON", v.koleksiyon),
        gomme_modeli=os.environ.get("ARAMA_GOMME_MODELI", v.gomme_modeli),
        cihaz=os.environ.get("ARAMA_CIHAZ", v.cihaz),
        toplu_is=int(os.environ.get("ARAMA_TOPLU_IS", v.toplu_is)))


def cihazi_sec(istenen: str) -> str:
    if istenen != "auto":
        return istenen
    try:
        import torch

        return "cuda" if torch.cuda.is_available() else "cpu"
    except Exception:
        return "cpu"
