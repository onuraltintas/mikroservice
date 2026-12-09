from app.gomme import SeyrekGomucu, sozcuklere_ayir


def test_turkce_ekler_ayni_koke_iner_ve_islev_kelimeleri_atilir():
    assert sozcuklere_ayir("Çözeltilerin ve çözeltide bir ÇÖZELTİ") == ["çözel", "çözel", "çözel"]
    assert sozcuklere_ayir("İyonlaşma ile IŞIK için pH 7,5") == ["iyonl", "ışık", "ph", "7,5"]


def test_seyrek_vektor_sik_gecen_terime_daha_yuksek_ama_doygun_agirlik_verir():
    gomucu = SeyrekGomucu()
    vektor = gomucu.parcalari_gom(["asit asit asit baz"])[0]
    agirlik = dict(zip(vektor.indisler, vektor.degerler))
    sorgu = gomucu.sorguyu_gom("asit baz asit")
    assert len(sorgu.indisler) == 2 and set(sorgu.indisler) == set(agirlik)
    asit, baz = (agirlik[i] for i in sorgu.indisler)
    assert baz < asit < 3 * baz
