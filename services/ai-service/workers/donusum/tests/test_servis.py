from app.conversion import ConvertedAsset
from app.servis import GORSEL_YER_TUTUCU, gorselleri_bagla, hizli_sayfa_sorunlari, markdownu_temizle, uyarilari_cevir


def varlik(tur, tablo_sirasi=None):
    return ConvertedAsset(kind=tur, page_number=1, content=b"png", table_index=tablo_sirasi)


def test_gorseller_belge_sirasiyla_baglanir_tablolar_baglanmaz():
    markdown = f"Giriş\n\n{GORSEL_YER_TUTUCU}\n\nOrta\n\n{GORSEL_YER_TUTUCU}\n"
    sonuc, gorseller, uyarilar = gorselleri_bagla(
        markdown, (varlik("picture"), varlik("table", 0), varlik("picture")))

    assert "![Görsel 1](gorseller/gorsel-1.png)" in sonuc
    assert sonuc.index("gorsel-1.png") < sonuc.index("Orta") < sonuc.index("gorsel-2.png")
    assert GORSEL_YER_TUTUCU not in sonuc
    assert [g["ad"] for g in gorseller] == ["gorsel-1.png", "tablo-1.png", "gorsel-2.png"]
    assert uyarilar == []


def test_sayi_tutmazsa_gorsel_baglanmaz_ve_uyari_dusulur():
    markdown = f"{GORSEL_YER_TUTUCU}\n\n{GORSEL_YER_TUTUCU}\n"
    sonuc, gorseller, uyarilar = gorselleri_bagla(markdown, (varlik("picture"),))

    assert sonuc == markdown
    assert len(gorseller) == 1
    assert uyarilar[0]["tur"] == "gorsel_eslesmesi"


def test_ic_tablo_isaretleri_temizlenir_icerik_korunur():
    ham = "A\n\n<!-- konulab-table-body:0:start -->\n\n| x |\n|---|\n\n<!-- konulab-table-body:0:end -->\n\n<!-- konulab-table:0 -->\n\nB"

    assert markdownu_temizle(ham) == "A\n\n| x |\n|---|\n\nB\n"


def test_uyarilar_turkceye_cevrilir():
    uyarilar = uyarilari_cevir([
        {"type": "formula_not_decoded", "text": "x = 1", "pages": [3]},
        {"type": "table_structure", "text": "Tablo konumu eşleştirilemedi.", "pages": [2, None]},
    ])

    assert uyarilar[0]["sayfalar"] == [3] and uyarilar[0]["alinti"] == "x = 1"
    assert "Formül okunamadı" in uyarilar[0]["metin"]
    assert uyarilar[1] == {"tur": "table_structure", "sayfalar": [2], "metin": "Tablo konumu eşleştirilemedi.", "alinti": None}


class _Sonuc:
    def __init__(self, markdown):
        self.markdown = markdown


def test_metni_olan_pdf_tek_geciste_donusur(tmp_path):
    from app import servis
    cagrilar = []

    def sahte(yol, *, use_ocr):
        cagrilar.append((use_ocr, servis._durum["asama"]))
        return _Sonuc("kelime " * 100)

    servis.asamali_donustur(tmp_path / "belge.pdf", sahte)

    assert cagrilar == [(False, "metin")]


def test_metni_seyrek_pdf_ocr_ile_yinelenir_ve_asama_bildirilir(tmp_path):
    from app import servis
    cagrilar = []

    def sahte(yol, *, use_ocr):
        cagrilar.append((use_ocr, servis._durum["asama"]))
        return _Sonuc("kelime " * 100 if use_ocr else "az")

    servis.asamali_donustur(tmp_path / "taranmis.pdf", sahte)

    assert cagrilar == [(False, "metin"), (True, "ocr")]


def test_office_belgesinde_ocr_denenmez_ve_bos_cikti_hata_verir(tmp_path):
    import pytest
    from app import servis
    from app.conversion import ConversionQualityError
    cagrilar = []

    def sahte(yol, *, use_ocr):
        cagrilar.append(use_ocr)
        return _Sonuc("az")

    with pytest.raises(ConversionQualityError):
        servis.asamali_donustur(tmp_path / "belge.docx", sahte)
    assert cagrilar == [False]


def test_bostayken_durum_asama_bildirmez():
    from app import servis
    servis._asama(None, sayfaSayisi=None, baslangic=None, tamamlanan=None, toplam=None)

    assert servis.durum() == {
        "asama": None, "sayfaSayisi": None, "gecenSaniye": None, "tamamlanan": None, "toplam": None}


def test_docling_uyarilari_yalnizca_docling_ciktisiyla_kalan_sayfalar_icin_alinir():
    sorunlar = [{"type": "suspicious_spacing", "pages": [1], "text": "a"},
                {"type": "font_mapping", "pages": [2], "text": "b"},
                {"type": "suspicious_spacing", "pages": [1, 2], "text": "c"},
                {"type": "asset_coverage", "expected": 3, "exported": 2}]

    assert [s["text"] for s in hizli_sayfa_sorunlari(sorunlar, {1, 3})] == ["a"]
    assert hizli_sayfa_sorunlari(sorunlar, set()) == []
