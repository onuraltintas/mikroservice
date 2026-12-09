import pytest

from app.formul_denetimi import formul_hatasi, formul_uyarilari


@pytest.mark.parametrize("latex", [
    r"L = I \cdot \omega",
    r"\vec{L} = \vec{r} \times \vec{P}",
    r"K_{su} = [H_3O^+][OH^-] = 1 \cdot 10^{-14}",
    r"\frac{d}{dx}\left( f(x) \cdot g(x) \right) = f'(x) g(x) + f(x) g'(x)",
    r"HA \rightleftharpoons H^+ + A^-",
    r"\tau = F \cdot r \cdot \sin\theta \text{ olur_ve^biter}",
    r"\begin{aligned} a &= b \\ c &= d \end{aligned}",
    r"x_1^2 + x_2^2",
    r"\%50 \{a\}",
])
def test_gecerli_formulde_hata_bulunmaz(latex):
    assert formul_hatasi(latex) is None


@pytest.mark.parametrize("latex, beklenen", [
    (r"\frac{a}{b", "kapanmayan"),
    (r"\frac{a}b}", "fazladan"),
    (r"\farc{a}{b}", "tanınmayan komut"),
    (r"\left( a + b", "\\left ile \\right"),
    (r"\begin{aligned} a &= b", "kapanmamış"),
    (r"\begin{tablo} a \end{tablo}", "tanınmayan ortam"),
    (r"a \end{cases}", "eşleşmiyor"),
    (r"x^2^3", "iki üst"),
    (r"\sqrt{K_a_a}", "iki alt"),
    (r"a = b^", "içeriği yok"),
    (r"a & = b", "& işareti"),
    ("  ", "boş"),
])
def test_bozuk_formulun_nedeni_soylenir(latex, beklenen):
    assert beklenen in formul_hatasi(latex)


def test_markdowndaki_bozuk_formuller_uyariya_donusur_ve_yinelenmez():
    markdown = ("Tork $\\tau = F \\cdot r$ ile bulunur.\n\n$$L = \\farc{a}{b}$$\n\n"
                "Fiyatı 5$ olan kalem. Yine $$L = \\farc{a}{b}$$ ve $x_{1$ yazılmış.")

    uyarilar = formul_uyarilari(markdown)

    assert [u["tur"] for u in uyarilar] == ["formul_derlenmiyor", "formul_derlenmiyor"]
    assert uyarilar[0]["alinti"] == "L = \\farc{a}{b}"
    assert "kapanmayan" in uyarilar[1]["metin"]
