"""Aramanın kullanım durumları: belgeyi indeksle, sil, ara. Web katmanından ve model yüklemeden bağımsızdır.

Bağımlılıklar (gömücüler ve vektör deposu) dışarıdan verilir; testlerde sahteleriyle çalışır.
"""

from dataclasses import dataclass
from typing import Protocol

from app.parcalama import Parca, parcala, satir_araliklarini_duzelt, tablo_arama_metni, token_sinirina_gore_bol
from app.vektor_deposu import Isabet, ParcaKaydi, VektorDeposu


class Yogun(Protocol):
    sozcukleyici: object

    def parca_token_butcesi(self) -> int: ...
    def parcalari_gom(self, metinler: list[str]) -> list[list[float]]: ...
    def sorguyu_gom(self, sorgu: str) -> list[float]: ...


class Seyrek(Protocol):
    def parcalari_gom(self, metinler: list) -> list: ...
    def sorguyu_gom(self, sorgu: str): ...


@dataclass(frozen=True)
class IndekslenecekBelge:
    belge_id: str
    surum: str             # çağıranın damgası (ai_teach: onaylı metnin özeti + konu); servis yorumlamaz
    konu_id: str | None
    belge_adi: str
    metin: str
    # Parça başına isteğe bağlı arama bağlamı (çağıran üretir; sırası `parcala` çıktısıyla aynıdır).
    baglamlar: list[str | None] | None = None
    # Bağlam için ayrılan token payı; `parcala` ile aynı değer verilmelidir ki parçalar aynı çıksın.
    baglam_payi: int = 0


@dataclass(frozen=True)
class IndeksSonucu:
    parca_sayisi: int
    baglamli: int = 0      # arama bağlamı gömmeye katılan parça sayısı


BAGLAM_ON_EKI = "Arama bağlamı: "


def gomme_girdisi(parca: Parca, baglam: str | None = None) -> str:
    """Parçanın gömülen hâli: (varsa arama bağlamı +) başlık yolu + içerik. Tablolar "sütun: değer" biçimine
    çevrilir. Bağlam yalnızca aramayı etkiler; kaynak metne (`metin` alanına) hiçbir zaman yazılmaz."""
    icerik = tablo_arama_metni(parca.metin) if parca.tur == "tablo" else parca.metin
    govde = f"{' > '.join(parca.baslik_yolu)}\n\n{icerik}"
    return f"{BAGLAM_ON_EKI}{baglam}\n\n{govde}" if baglam else govde


class AramaMotoru:
    def __init__(self, yogun: Yogun, seyrek: Seyrek, depo: VektorDeposu) -> None:
        self._yogun, self._seyrek, self._depo = yogun, seyrek, depo

    def parcala(self, metin: str, baglam_payi: int = 0) -> list[Parca]:
        """Metni indekslemede kullanılacak parçalara böler. Bağlam payı verilirse parçalar o kadar token kısa
        tutulur; böylece sonradan eklenecek arama bağlamı gömme penceresine sığar."""
        butce = self._yogun.parca_token_butcesi()
        if not 0 <= baglam_payi <= butce // 2:
            raise ValueError("Bağlam payı gömme token bütçesinin yarısını aşamaz.")
        parcalar = token_sinirina_gore_bol(parcala(metin), self._yogun.sozcukleyici, butce - baglam_payi)
        return satir_araliklarini_duzelt(parcalar, metin)

    def _girdi(self, parca: Parca, baglam: str | None) -> tuple[str, str | None]:
        """Bağlam yalnızca gömme penceresine sığıyorsa eklenir; asıl kaynaktan tek token bile kesilmez."""
        baglam = " ".join((baglam or "").split()) or None
        if baglam:
            aday = gomme_girdisi(parca, baglam)
            uzunluk = len(self._yogun.sozcukleyici(aday, add_special_tokens=False).get("input_ids", []))
            if uzunluk <= self._yogun.parca_token_butcesi():
                return aday, baglam
        return gomme_girdisi(parca), None

    def indeksle(self, belge: IndekslenecekBelge) -> IndeksSonucu:
        """Belgeyi parçalar, gömer ve yazar; eski sürümün parçaları yenisi yazıldıktan sonra silinir.
        Metinde parça çıkmazsa belge indeksten kaldırılır."""
        parcalar = self.parcala(belge.metin, belge.baglam_payi)
        if not parcalar:
            self._depo.belgeyi_sil(belge.belge_id)
            return IndeksSonucu(0)
        baglamlar = belge.baglamlar or [None] * len(parcalar)
        if len(baglamlar) != len(parcalar):
            raise ValueError(f"Bağlam sayısı ({len(baglamlar)}) parça sayısıyla ({len(parcalar)}) aynı olmalıdır.")
        eslesen = [self._girdi(p, b) for p, b in zip(parcalar, baglamlar, strict=True)]
        girdiler = [girdi for girdi, _ in eslesen]
        yogunlar = self._yogun.parcalari_gom(girdiler)
        seyrekler = self._seyrek.parcalari_gom(girdiler)
        kayitlar = [ParcaKaydi(
            belge_id=belge.belge_id, surum=belge.surum, sira=sira, konu_id=belge.konu_id, belge_adi=belge.belge_adi,
            baslik_yolu=" > ".join(p.baslik_yolu), metin=p.metin, tur=p.tur, satir_bas=p.satir_bas,
            satir_son=p.satir_son, sayfa_bas=p.sayfa_bas, sayfa_son=p.sayfa_son, yogun=y,
            seyrek_indisler=s.indisler, seyrek_degerler=s.degerler, arama_baglami=b)
            for sira, (p, y, s, (_, b)) in enumerate(zip(parcalar, yogunlar, seyrekler, eslesen, strict=True))]
        self._depo.belgeyi_yaz(belge.belge_id, belge.surum, kayitlar)
        return IndeksSonucu(len(kayitlar), sum(1 for _, b in eslesen if b))

    def sil(self, belge_id: str) -> None:
        self._depo.belgeyi_sil(belge_id)

    def belgeler(self) -> dict[str, dict[str, int]]:
        return self._depo.belgeler()

    def benzerlik_vektorleri(self, metinler: list[str]) -> list[list[float]]:
        """Metinleri birbirleriyle karşılaştırmak için gömer (normalleştirilmiş; iç çarpım = kosinüs benzerliği).
        E5'te simetrik karşılaştırmada iki taraf da "query:" ön ekiyle gömülür."""
        return [self._yogun.sorguyu_gom(m) for m in metinler]

    def ara(self, sorgu: str, adet: int = 6, konu_idleri: list[str] | None = None,
            belge_idleri: list[str] | None = None) -> list[Isabet]:
        seyrek = self._seyrek.sorguyu_gom(sorgu)
        return self._depo.ara(self._yogun.sorguyu_gom(sorgu), seyrek.indisler, seyrek.degerler, adet,
                              konu_idleri, belge_idleri)
