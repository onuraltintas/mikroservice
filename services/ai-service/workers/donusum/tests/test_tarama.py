"""Taranmış sayfa denetimleri: OCR çıktısının çözülmesi ve görsel modelle karşılaştırılması."""
from app import tarama
from app.guclendirme import tarama_uyarilari

BASLIK = "level\tpage_num\tblock_num\tpar_num\tline_num\tword_num\tleft\ttop\twidth\theight\tconf\ttext\n"


def _tsv(satirlar: list[list[tuple[str, float]]]) -> str:
    """Her satırın kelimeleri (metin, güven); 300 dpi'da soldan sağa, satırlar yukarıdan aşağı dizilir."""
    cikti = BASLIK
    for i, satir in enumerate(satirlar, start=1):
        x = 100
        for j, (metin, guven) in enumerate(satir, start=1):
            cikti += f"5\t1\t1\t1\t{i}\t{j}\t{x}\t{100 + i * 60}\t{20 * len(metin)}\t40\t{guven}\t{metin}\n"
            x += 20 * len(metin) + 20
    return cikti


def _ocr(metin: str, guven: float = 95.0) -> list[tuple]:
    return tarama.tsv_kelimeleri(_tsv([[(k, guven) for k in satir.split()] for satir in metin.split("\n")]),
                                 tarama.OCR_OLCEGI, 842.0)


SAYFA = ("Ekonomik faaliyet türlerini doğal ortam başta olmak üzere iklim şartları belirler.\n"
         "Türkiye'de 1950 yılından sonra sanayi kentlerinde nüfus hızla artmıştır.\n"
         "Tarım toplumundan sanayi toplumuna geçiş kentleşmeyi hızlandırmış ve göçleri artırmıştır.\n"
         "Ulaşım imkânlarının gelişmesi ticaret hacmini büyütmüş, hizmet sektörünü öne çıkarmıştır.\n"
         "Bu değişim sosyal ve kültürel yaşamı da derinden etkilemiştir.")


def test_tsv_kelimeleri_pdf_koordinatina_cevrilir_ve_satirlar_korunur():
    kelimeler = _ocr("Birinci satır\nİkinci satır")
    assert [k[0] for k in kelimeler] == ["Birinci", "satır", "İkinci", "satır"]
    sol, alt, sag, ust = kelimeler[0][1:5]
    assert round(sol, 1) == 24.0 and alt < ust < 842 and kelimeler[2][4] < kelimeler[0][2]  # ikinci satır daha aşağıda
    assert tarama.ocr_metni(kelimeler) == "Birinci satır\nİkinci satır"
    assert tarama.ocr_metni(_ocr("tekno-\nlojik gelişme")) == "teknolojik gelişme"


def test_ayni_okuma_uyari_uretmez_farkli_okunan_kelime_isaretlenir():
    ocr = _ocr(SAYFA)
    assert tarama_uyarilari(SAYFA.replace("\n", " "), ocr) == []
    model = SAYFA.replace("\n", " ").replace("kentleşmeyi", "kentleşmesi")
    uyarilar = tarama_uyarilari(model, ocr)
    assert [u["tur"] for u in uyarilar] == ["ocr_kelime_farki"] and "kentleşmesi (OCR: kentleşmeyi)" in uyarilar[0]["alinti"]


def test_ocr_dusuk_guvenle_okudugu_kelime_kanit_sayilmaz():
    satirlar = [[(k, 40.0 if k == "kentleşmeyi" else 95.0) for k in satir.split()] for satir in SAYFA.split("\n")]
    ocr = tarama.tsv_kelimeleri(_tsv(satirlar), tarama.OCR_OLCEGI, 842.0)
    assert tarama.kelime_ayrismalari(SAYFA.replace("kentleşmeyi", "kentleşmesi"), ocr) == []


def test_yalnizca_birinde_olan_kelime_ayrisma_degildir():
    # Model bir kelime eklemiş ama OCR'da benzeri yok: kelime ayrışması değil (cümle denetiminin işi).
    assert tarama.kelime_ayrismalari(SAYFA + " Grafikteki açıklama.", _ocr(SAYFA)) == []


def test_ocrda_olmayan_sayi_ve_atlanan_cumle_isaretlenir():
    ocr = _ocr(SAYFA)
    uyarilar = tarama_uyarilari(SAYFA.replace("\n", " ").replace("1950", "1960"), ocr)
    assert [(u["tur"], u["alinti"]) for u in uyarilar] == [("sayi_bulunamadi", "1960")] and "OCR" in uyarilar[0]["metin"]
    eksik = " ".join(SAYFA.split("\n")[:2] + SAYFA.split("\n")[3:])
    uyarilar = tarama_uyarilari(eksik, ocr)
    assert [u["tur"] for u in uyarilar] == ["eksik_metin"] and uyarilar[0]["alinti"].startswith("Tarım toplumundan")


def test_ocr_okuyamadiysa_sayfa_denetlenemedi_diye_bildirilir():
    assert [u["tur"] for u in tarama_uyarilari(SAYFA, [])] == ["tarama_denetlenemedi"]
    assert [u["tur"] for u in tarama_uyarilari(SAYFA, _ocr(SAYFA, guven=35.0))] == ["tarama_denetlenemedi"]


def test_kelime_sayfada_baska_yerde_dogru_gecse_de_komsulariyla_bulunur():
    metin = "Kırsal kesimde yaşayan insanların geçimi tarımdır. Bu insanların büyük bir kısmı kırsal kesimde yaşar."
    model = metin.replace("Bu insanların büyük", "Bu insanlara büyük")
    assert tarama.kelime_ayrismalari(model, _ocr(metin)) == [("insanlara", "insanların")]


def test_yalnizca_turkce_isaretinde_ayrisan_ya_da_ocrin_boldugu_kelime_fark_sayilmaz():
    model = "Standart şartlarda yapılan deneyde oyuncular alanı tasarlamışlardır ve sonucu yazmışlardır."
    ocr = "Standart sartlarda yapılan deneyde oyuncular alanı sarlamışlardır ve sonucu yazmışlardır."
    assert tarama.kelime_ayrismalari(model, _ocr(ocr)) == []


def test_formul_icindeki_sayi_ocrla_denetlenmez_duz_metindeki_denetlenir():
    ocr = _ocr(SAYFA)
    duz = SAYFA.replace("\n", " ")
    assert tarama_uyarilari(duz + " Sabit $K = 1 \\cdot 10^{-14}$ olur.", ocr) == []


def test_atlanan_cumle_kelimeleri_baska_cumlelerde_gecse_de_bulunur():
    metin = ("Asit çözeltilerinde hidrojen iyonu derişimi hidroksit iyonu derişiminden büyüktür.\n"
             "Hidroksit iyonu fazla olan çözeltilerde ortam bazik olur, hidrojen iyonu derişimi küçüktür.\n"
             "Nötr çözeltilerde hidrojen iyonu derişimi ile hidroksit iyonu derişimi birbirine eşittir.\n"
             "Sulu çözeltilerde bu iki iyonun derişimleri çarpımı sabit sıcaklıkta sabit kalır ve değişmez.\n"
             "Sıcaklık arttığında suyun iyonlaşması artar, iyonların derişimleri çarpımı büyür.\n"
             "Bazik ortam turnusol kâğıdını maviye çevirir; çözeltilerde ortam türü böyle anlaşılır.")
    satirlar = metin.split("\n")
    uyarilar = tarama_uyarilari(" ".join(satirlar[:1] + satirlar[2:]), _ocr(metin))
    assert [u["tur"] for u in uyarilar] == ["eksik_metin"] and uyarilar[0]["alinti"].startswith("Hidroksit iyonu fazla")


def test_ocrin_isaret_yapistirdigi_sayi_ve_turkcede_olmayan_harfli_okuma_fark_sayilmaz():
    ocr = _ocr(SAYFA.replace("1950", "261950").replace("kentleşmeyi", "kentleşmeyw"))
    assert tarama_uyarilari(SAYFA.replace("\n", " "), ocr) == []
