"""Türkçe metin, tablo, formül ve şekil içeren küçük bir deneme PDF'i üretir (matplotlib ile).

Kullanım: python tests/turkce_ornek_pdf_uret.py --output /tmp/basinc.pdf
"""
import argparse

import matplotlib
matplotlib.use("pdf")
matplotlib.rcParams["pdf.fonttype"] = 42  # Metin katmanı korunur.
import matplotlib.pyplot as plt
import numpy as np
from matplotlib.backends.backend_pdf import PdfPages


def uret(hedef: str) -> None:
    with PdfPages(hedef) as pdf:
        sayfa = plt.figure(figsize=(8.27, 11.69))
        sayfa.text(0.1, 0.93, "Katı Basıncı", fontsize=20, weight="bold")
        sayfa.text(0.1, 0.89, "Basınç ve yüzey alanı", fontsize=14, weight="bold")
        sayfa.text(0.1, 0.80, (
            "Katı bir cisim, ağırlığı nedeniyle bulunduğu yüzeye kuvvet uygular. Birim yüzeye etki eden\n"
            "dik kuvvete basınç denir. Kuvvet aynıyken yüzey alanı küçüldükçe basınç artar; bu yüzden\n"
            "çivinin sivri ucu tahtaya kolayca girer, geniş tabanlı kar ayakkabısı ise kara gömülmez."),
            fontsize=10.5, va="top", linespacing=1.6)
        sayfa.text(0.1, 0.70, "Basınç şu bağıntıyla hesaplanır:", fontsize=10.5)
        sayfa.text(0.42, 0.655, r"$P = \frac{F}{S}$", fontsize=18)
        sayfa.text(0.1, 0.60, "Şekil 1. Aynı tuğlanın iki farklı yüzeyi üzerine konulması", fontsize=10.5, style="italic")

        # Şekil, PDF'e resim olarak gömülür.
        resim = np.ones((120, 320, 3))
        resim[70:110, 30:150] = (0.75, 0.35, 0.2)   # geniş yüzeyi üzerinde
        resim[20:110, 210:250] = (0.75, 0.35, 0.2)  # dar yüzeyi üzerinde
        resim[110:114, :] = 0.2
        eksen = sayfa.add_axes([0.2, 0.42, 0.6, 0.16])
        eksen.imshow(resim)
        eksen.axis("off")

        sayfa.text(0.1, 0.38, "Tablo 1. Aynı kuvvette yüzey alanına göre basınç", fontsize=10.5, style="italic")
        tablo_ekseni = sayfa.add_axes([0.1, 0.22, 0.8, 0.14])
        tablo_ekseni.axis("off")
        tablo = tablo_ekseni.table(
            cellText=[["100", "0,5", "200"], ["100", "0,25", "400"], ["100", "0,1", "1000"]],
            colLabels=["Kuvvet (N)", "Yüzey alanı (m²)", "Basınç (Pa)"],
            loc="center", cellLoc="center")
        tablo.auto_set_font_size(False)
        tablo.set_fontsize(10)
        tablo.scale(1, 1.6)
        sayfa.text(0.1, 0.17, "Öğrenciler çoğunlukla ağır cismin her zaman daha çok basınç yaptığını düşünür.", fontsize=10.5)
        pdf.savefig(sayfa)
        plt.close(sayfa)


if __name__ == "__main__":
    secenekler = argparse.ArgumentParser()
    secenekler.add_argument("--output", required=True)
    uret(secenekler.parse_args().output)
