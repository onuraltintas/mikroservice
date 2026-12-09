"""Metni arama vektörlerine çeviren iki gömücü: anlam (yoğun) ve kelime (seyrek).

- Yoğun: `ytu-ce-cosmos/turkish-e5-large` (KonuLab ile aynı model). İlk kullanımda belleğe alınır.
- Seyrek: Türkçe için yazılmış küçük bir BM25 kodlayıcı; model dosyası gerektirmez. KonuLab `fastembed`in
  İngilizce ayarlı BM25'ini kullanıyordu; Türkçe sondan eklemeli olduğu için burada kelimenin ilk beş harfi
  kök sayılır (Türkçe bilgi erişiminde bilinen, basit ve etkili bir yöntem) ve Türkçe işlev kelimeleri atılır.
  Terimin belge sıklığı (IDF) Qdrant tarafında hesaplanır.
"""

from dataclasses import dataclass
import hashlib
import re


class GommeHatasi(RuntimeError):
    """Gömme modeli yüklenemedi ya da çalıştırılamadı."""


@dataclass(frozen=True)
class SeyrekVektor:
    indisler: list[int]
    degerler: list[float]


class YogunGomucu:
    """E5 modeli. Sorgu ve parça için modelin beklediği ön ekleri kendisi ekler."""

    def __init__(self, model_adi: str, cihaz: str, toplu_is: int = 16) -> None:
        self.model_adi, self.cihaz, self._toplu_is = model_adi, cihaz, toplu_is
        try:
            from sentence_transformers import SentenceTransformer

            self._model = SentenceTransformer(model_adi, device=cihaz)
        except Exception as hata:
            raise GommeHatasi(f"Gömme modeli yüklenemedi: {model_adi}") from hata

    @property
    def sozcukleyici(self):
        return self._model.tokenizer

    @property
    def boyut(self) -> int:
        return int(self._model.get_sentence_embedding_dimension())

    def parca_token_butcesi(self) -> int:
        """Model penceresinden ön ek ve özel tokenlar için pay çıkarır; sessiz kırpmayı önler."""
        on_ek = len(self.sozcukleyici("passage: ", add_special_tokens=False).get("input_ids", []))
        return max(32, int(self._model.max_seq_length) - on_ek - 16)

    def parcalari_gom(self, metinler: list[str]) -> list[list[float]]:
        return self._gom([f"passage: {m}" for m in metinler])

    def sorguyu_gom(self, sorgu: str) -> list[float]:
        return self._gom([f"query: {sorgu}"])[0]

    def _gom(self, girdiler: list[str]) -> list[list[float]]:
        try:
            vektorler = self._model.encode(girdiler, batch_size=self._toplu_is, normalize_embeddings=True,
                                           show_progress_bar=False)
        except Exception as hata:
            raise GommeHatasi("Metin gömülemedi.") from hata
        return [v.tolist() for v in vektorler]


_SOZCUK = re.compile(r"[a-zçğıöşüâîû]+|\d+(?:[.,]\d+)?")
# Aramada ayırt edici olmayan Türkçe işlev kelimeleri (kök biçimleriyle karşılaştırılır).
_ETKISIZ = frozenset("""ve veya ile ama fakat ancak çünkü için gibi kadar göre daha en çok az bir bu şu o de da ki mi mı mu mü
ise değil her hem ya ne nasıl neden niçin hangi kim nedir olan olarak olur olup olduğu eder edilir var yok ben sen biz siz
onlar bunu şunu onu bunun onun buna ona burada şurada üzere tüm bütün bazı diye yani ayrıca sonra önce""".split())
KOK_UZUNLUGU = 5


def sozcuklere_ayir(metin: str) -> list[str]:
    """Küçük harfe çevirir, işlev kelimelerini atar, kelimeleri ilk KOK_UZUNLUGU harfine indirger."""
    kucuk = metin.replace("İ", "i").replace("I", "ı").lower()
    return [s if s[0].isdigit() else s[:KOK_UZUNLUGU]
            for s in _SOZCUK.findall(kucuk) if (s[0].isdigit() or len(s) >= 2) and s not in _ETKISIZ]


def _indis(sozcuk: str) -> int:
    return int.from_bytes(hashlib.blake2b(sozcuk.encode("utf-8"), digest_size=4).digest(), "big")


class SeyrekGomucu:
    """BM25'in terim sıklığı bölümü; IDF'yi vektör deposu uygular."""

    K1, B, ORTALAMA_UZUNLUK = 1.2, 0.75, 200.0

    def parcalari_gom(self, metinler: list[str]) -> list[SeyrekVektor]:
        cikti = []
        for metin in metinler:
            sozcukler = sozcuklere_ayir(metin)
            sayim: dict[int, int] = {}
            for s in sozcukler:
                sayim[_indis(s)] = sayim.get(_indis(s), 0) + 1
            norm = self.K1 * (1 - self.B + self.B * len(sozcukler) / self.ORTALAMA_UZUNLUK)
            cikti.append(SeyrekVektor(list(sayim), [tf * (self.K1 + 1) / (tf + norm) for tf in sayim.values()]))
        return cikti

    def sorguyu_gom(self, sorgu: str) -> SeyrekVektor:
        indisler = list(dict.fromkeys(_indis(s) for s in sozcuklere_ayir(sorgu)))
        return SeyrekVektor(indisler, [1.0] * len(indisler))
