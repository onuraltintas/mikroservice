from app.parcalama import satir_araliklarini_duzelt, parcala, tablo_arama_metni, token_sinirina_gore_bol

UZUN = "Suyun kendi kendine iyonlaşmasına otoiyonizasyon denir. " * 6


def test_basliklar_yol_olur_ve_sayfa_isaretleri_metne_girmez():
    md = (f"<!-- sayfa: 1 -->\n\n# Sulu Çözeltiler\n\n## Suyun İyonlaşması\n\n{UZUN}\n\n"
          f"<!-- sayfa: 2 -->\n\n## pH Kavramı\n\n{UZUN}\n")
    parcalar = parcala(md)
    assert [p.baslik_yolu for p in parcalar] == [("Sulu Çözeltiler", "Suyun İyonlaşması"), ("Sulu Çözeltiler", "pH Kavramı")]
    assert [(p.sayfa_bas, p.sayfa_son) for p in parcalar] == [(1, 1), (2, 2)]
    assert all("sayfa:" not in p.metin and "<!--" not in p.metin for p in parcalar)
    assert md.splitlines()[parcalar[1].satir_bas - 1].startswith("Suyun")


def test_kisa_bolum_atilmaz_sonraki_bolume_eklenir():
    md = f"# Konu\n\n## Tanım\n\nAsit, suya proton veren maddedir.\n\n## Açıklama\n\n{UZUN}\n"
    parcalar = parcala(md)
    assert len(parcalar) == 1 and parcalar[0].metin.startswith("Tanım: Asit, suya proton veren maddedir.")
    assert parcalar[0].baslik_yolu == ("Konu", "Açıklama")
    # Belgenin sonunda kalan kısa bölüm de kaybolmaz.
    sonda = parcala(f"# Konu\n\n## Açıklama\n\n{UZUN}\n\n## Not\n\nBazlar proton alır, unutma.\n")
    assert len(sonda) == 1 and sonda[0].metin.endswith("Not: Bazlar proton alır, unutma.")


def test_uzun_bolum_paragraflardan_bolunur_tablo_bolunmez():
    paragraf = "Kuvvetli asitler suda tamamen iyonlaşır ve iletkenlikleri yüksektir. " * 12
    parcalar = parcala("# Asitler\n\n" + "\n\n".join([paragraf] * 5))
    assert len(parcalar) > 1 and all(len(p.metin) <= 2_400 for p in parcalar)
    assert "".join(p.metin for p in parcalar).count("Kuvvetli asitler") == 60
    tablo = "| Asit | Ka |\n|---|---|\n" + "\n".join(f"| HA{i} | 1,{i}·10⁻⁵ |" for i in range(200))
    tek = parcala("# Tablo\n\n" + tablo)
    assert len(tek) == 1 and tek[0].tur == "tablo"


class _Sozcukleyici:
    """Boşluktan bölen sahte sözcükleyici (transformers arayüzüyle)."""

    def __call__(self, metin, add_special_tokens=False, return_offsets_mapping=False):
        import re
        eslesmeler = list(re.finditer(r"\S+", metin))
        cikti = {"input_ids": list(range(len(eslesmeler)))}
        if return_offsets_mapping:
            cikti["offset_mapping"] = [(e.start(), e.end()) for e in eslesmeler]
        return cikti


def test_token_sinirini_asan_parca_ortusmeli_ve_kayipsiz_bolunur():
    kelimeler = [f"kelime{i}" for i in range(300)]
    parca = parcala("# Başlık\n\n" + " ".join(kelimeler))[0]
    bolunmus = token_sinirina_gore_bol([parca], _Sozcukleyici(), 100, ortusme=10)
    assert len(bolunmus) > 3 and all(len(p.metin.split()) <= 100 for p in bolunmus)
    assert {k for p in bolunmus for k in p.metin.split()} == set(kelimeler)
    assert bolunmus[1].metin.split()[0] in bolunmus[0].metin.split()   # örtüşme


def test_tablo_arama_metni_sutun_adiyla_degeri_eslestirir():
    metin = tablo_arama_metni("Giriş\n\n| Çözelti | pH |\n|---|---|\n| Asit | < 7 |\n| Baz | > 7 |")
    assert "Çözelti: Asit; pH: < 7" in metin and "Çözelti: Baz; pH: > 7" in metin and metin.startswith("Giriş")


def test_bolunen_parcalarin_satir_ve_sayfa_araligi_metinden_bulunur():
    paragraflar = [f"Paragraf {i} " + " ".join(f"sözcük{i}_{j}" for j in range(60)) + "." for i in range(8)]
    belge = ("<!-- sayfa: 1 -->\n\n# Konu\n\n## Bölüm\n\n" + "\n\n".join(paragraflar[:4])
             + "\n\n<!-- sayfa: 2 -->\n\n" + "\n\n".join(paragraflar[4:]) + "\n")
    satirlar = belge.splitlines()
    parcalar = satir_araliklarini_duzelt(token_sinirina_gore_bol(parcala(belge), _Sozcukleyici(), 150), belge)
    assert len(parcalar) >= 3
    sade = lambda m: " ".join(m.replace("<!-- sayfa: 2 -->", "").split())
    for p in parcalar:
        # Parçanın metni, gösterdiği satır aralığının içindedir ve aralık gereğinden geniş değildir.
        assert sade(p.metin) in sade("\n".join(satirlar[p.satir_bas - 1:p.satir_son]))
        assert sade(p.metin).split()[0] in satirlar[p.satir_bas - 1] and sade(p.metin).split()[-1] in satirlar[p.satir_son - 1]
    assert (parcalar[0].sayfa_bas, parcalar[-1].sayfa_bas, parcalar[-1].sayfa_son) == (1, 2, 2)


def test_belgede_bulunamayan_parca_eski_araligini_korur():
    belge = "# Konu\n\n## Kısa\n\nTek cümle.\n\n## Uzun\n\n" + "Uzun bölümün metni burada sürer. " * 12
    parcalar = parcala(belge)
    assert parcalar[0].metin.startswith("Kısa: Tek cümle.")
    assert [(p.satir_bas, p.satir_son) for p in satir_araliklarini_duzelt(parcalar, belge)] == [(p.satir_bas, p.satir_son) for p in parcalar]
