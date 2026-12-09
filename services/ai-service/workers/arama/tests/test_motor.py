"""Motorun uçtan uca davranışı: bellek içi Qdrant ve sahte yoğun gömücüyle (model indirmeden)."""
import hashlib
import math

import pytest
from qdrant_client import QdrantClient

from app.gomme import SeyrekGomucu, sozcuklere_ayir
from app.motor import AramaMotoru, IndekslenecekBelge
from app.vektor_deposu import VektorDeposu
from tests.test_parcalama import _Sozcukleyici


class SahteYogun:
    """Kelime köklerini 64 boyuta dağıtan belirlenimci gömücü: ortak kelimesi olan metinler yakın düşer."""
    sozcukleyici = _Sozcukleyici()

    def parca_token_butcesi(self):
        return 480

    def _gom(self, metin):
        v = [0.0] * 64
        for s in sozcuklere_ayir(metin):
            v[int(hashlib.md5(s.encode()).hexdigest(), 16) % 64] += 1.0
        boy = math.sqrt(sum(x * x for x in v)) or 1.0
        return [x / boy for x in v]

    def parcalari_gom(self, metinler):
        return [self._gom(m) for m in metinler]

    def sorguyu_gom(self, sorgu):
        return self._gom(sorgu)


ASIT = ("# Asitler ve Bazlar\n\n## Kuvvetli Asitler\n\nKuvvetli asitler suda tamamen iyonlaşır. Hidroklorik asit ve "
        "nitrik asit kuvvetli asittir; çözeltilerinde hidrojen iyonu derişimi yüksektir ve pH değeri düşüktür. "
        "Bu çözeltiler elektriği iyi iletir.\n\n## Zayıf Bazlar\n\nAmonyak zayıf bir bazdır ve suda kısmen iyonlaşır. "
        "Zayıf bazların çözeltilerinde hidroksit iyonu derişimi düşüktür; denge tepkimesi girenler yönündedir. "
        "Eşlenik asitleri ölçülebilir asitlik gösterir.\n")
HAREKET = ("# Çembersel Hareket\n\n## Merkezcil Kuvvet\n\nDüzgün çembersel hareket yapan cisme merkeze doğru bir kuvvet "
           "etki eder. Merkezcil kuvvet cismin kütlesi ve çizgisel hızının karesiyle doğru, yarıçapla ters orantılıdır. "
           "Virajı dönen araçta bu kuvveti sürtünme sağlar.\n")


@pytest.fixture
def motor():
    return AramaMotoru(SahteYogun(), SeyrekGomucu(), VektorDeposu(QdrantClient(":memory:"), "deneme"))


def test_indekslenen_belge_aranir_ve_konuya_gore_suzulur(motor):
    assert motor.indeksle(IndekslenecekBelge("b1", "s1", "kimya", "Asitler", ASIT)).parca_sayisi == 2
    assert motor.indeksle(IndekslenecekBelge("b2", "s1", "fizik", "Hareket", HAREKET)).parca_sayisi == 1
    ilk = motor.ara("amonyak zayıf baz mıdır", adet=3)[0].alanlar
    assert (ilk["belge_id"], ilk["baslik_yolu"]) == ("b1", "Asitler ve Bazlar > Zayıf Bazlar") and "Amonyak" in ilk["metin"]
    assert motor.ara("çembersel harekette merkezcil etki yarıçapla nasıl değişir", adet=1)[0].alanlar["belge_id"] == "b2"
    assert {i.alanlar["belge_id"] for i in motor.ara("kuvvet", adet=5, konu_idleri=["kimya"])} == {"b1"}
    # Anlam yakınlığı ayrıca döner: ilgili soruda yüksek, ilgisiz soruda düşük.
    ilgili = motor.ara("amonyak zayıf baz mıdır", adet=1)[0].benzerlik
    ilgisiz = max(i.benzerlik or 0.0 for i in motor.ara("osmanlı padişahları kimlerdir", adet=3))
    assert ilgili > ilgisiz + 0.2
    assert motor.ara("kuvvet", adet=5, belge_idleri=["yok"]) == []


def test_yeni_surum_eskisinin_yerine_gecer_ve_yinelenen_indeksleme_cogaltmaz(motor):
    motor.indeksle(IndekslenecekBelge("b1", "s1", "kimya", "Asitler", ASIT))
    motor.indeksle(IndekslenecekBelge("b1", "s1", "kimya", "Asitler", ASIT))
    assert motor.belgeler() == {"b1": {"s1": 2}}
    motor.indeksle(IndekslenecekBelge("b1", "s2", "kimya", "Asitler", ASIT.split("## Zayıf Bazlar")[0]))
    assert motor.belgeler() == {"b1": {"s2": 1}}
    assert all("Amonyak" not in i.alanlar["metin"] for i in motor.ara("amonyak", adet=5))


def test_silinen_ya_da_bosalan_belge_indeksten_kalkar(motor):
    assert motor.ara("asit") == [] and motor.belgeler() == {}
    motor.indeksle(IndekslenecekBelge("b1", "s1", None, "Asitler", ASIT))
    motor.indeksle(IndekslenecekBelge("b2", "s1", None, "Hareket", HAREKET))
    motor.sil("b1")
    assert motor.belgeler() == {"b2": {"s1": 1}}
    assert motor.indeksle(IndekslenecekBelge("b2", "s2", None, "Hareket", "   ")).parca_sayisi == 0 and motor.belgeler() == {}


def test_arama_baglami_gommeye_katilir_ama_kaynak_metne_yazilmaz(motor):
    # Parçanın kendisinde "viraj" geçmez; yalnızca bağlamı sayesinde bulunur.
    metin = "# Notlar\n\n## Bölüm\n\n" + "Bu durumda gereken kuvveti yol ile lastik arasındaki sürtünme sağlar. " * 3
    parcalar = motor.parcala(metin, 100)
    assert len(parcalar) == 1
    sonuc = motor.indeksle(IndekslenecekBelge("b1", "s1", None, "Notlar", metin,
                                              baglamlar=["Virajı dönen araçta merkezcil kuvvet anlatılır."], baglam_payi=100))
    assert (sonuc.parca_sayisi, sonuc.baglamli) == (1, 1)
    isabet = motor.ara("viraj merkezcil", adet=1)[0]
    assert isabet.alanlar["arama_baglami"].startswith("Virajı") and "Viraj" not in isabet.alanlar["metin"]
    assert isabet.benzerlik > 0.3


def test_baglam_sayisi_uyusmazsa_ya_da_sigmazsa(motor):
    with pytest.raises(ValueError):
        motor.indeksle(IndekslenecekBelge("b1", "s1", None, "Asitler", ASIT, baglamlar=["tek"]))
    with pytest.raises(ValueError):
        motor.parcala(ASIT, 400)
    # Pencereye sığmayan bağlam atlanır; parça bağlamsız indekslenir.
    sonuc = motor.indeksle(IndekslenecekBelge("b2", "s1", None, "Hareket", HAREKET, baglamlar=["sözcük " * 600]))
    assert (sonuc.parca_sayisi, sonuc.baglamli) == (1, 0)
    assert motor.ara("merkezcil", adet=1)[0].alanlar["arama_baglami"] is None


def test_benzerlik_vektorleri_normallestirilir_ve_benzer_metinler_yakin_duser(motor):
    a, b, c = motor.benzerlik_vektorleri(["buz patencisi kollarını çeker", "buz patencisi kollarını açar",
                                          "türevin zincir kuralı"])
    ic = lambda x, y: sum(p * q for p, q in zip(x, y))
    assert abs(ic(a, a) - 1) < 1e-6
    assert ic(a, b) > ic(a, c)
