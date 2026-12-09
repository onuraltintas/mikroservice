r"""Formüllerin (LaTeX) derlenebilirliğini denetler.

Görsel model bir formülü bozuk yazabilir: kapanmayan süslü parantez, eşi olmayan \left, yanlış yazılmış
komut. Böyle bir formül inceleme ekranında ve öğrencinin ekranında çizilemez, ham metin olarak kalır.
Bu modül KaTeX'i çalıştırmaz (dönüşüm servisinde Node yoktur); KaTeX'in en sık verdiği hataları kural
tabanlı yakalar. Komut ve ortam adları KaTeX 0.19'un tanıdıklarından çıkarılmıştır. Her KaTeX hatasını
yakalamaz (örneğin bir komutun eksik bağımsız değişkeni); yakaladığını ise gerekçesiyle söyler.
"""

import re

_KOMUTLAR = frozenset((
    "@binrel @cdots @char @firstoftwo @gvertneqq @hspace @hspacer @ifnextchar @ifstar @imath @jmath @llcorner "
    "@lrcorner @lvertneqq @ngeqq @ngeqslant @nleqq @nleqslant @not @nshortmid @nshortparallel @nsubseteqq "
    "@nsupseteqq @secondoftwo @ulcorner @urcorner @varsubsetneq @varsubsetneqq @varsupsetneq @varsupsetneqq "
    "AA Alpha And Bbb Bbbk Beta Big Bigg Biggl Biggm Biggr Bigl Bigm Bigr Box Bra Braket Bumpeq Cap Chi "
    "Colonapprox Coloneq Coloneqq Colonsim Complex Cup DOTSB DOTSI DOTSX Dagger Darr Delta Diamond Doteq "
    "Downarrow Epsilon Eqcolon Eqqcolon Eta Finv Game Gamma H Harr Huge Im Iota Join KaTeX Kappa Ket LARGE "
    "LaTeX Lambda Large Larr Leftarrow Leftrightarrow Lleftarrow Longleftarrow Longleftrightarrow "
    "Longrightarrow Lrarr Lsh Mu N Nu Omega Omicron Overrightarrow P Phi Pi Pr Psi R Rarr Re Reals Rho "
    "Rightarrow Rrightarrow Rsh S Set Sigma Subset Supset Tau TeX TextOrMath Theta Uarr Uparrow Updownarrow "
    "Upsilon Vdash Vert Vvdash Xi Z Zeta aa above acute alef alefsym aleph allowbreak alpha amalg angl angle "
    "angln approx approxcolon approxcoloncolon approxeq arccos arcctg arcsin arctan arctg arg argmax argmin "
    "ast asymp atop backepsilon backprime backsim backsimeq backslash bar barwedge bcancel because begin "
    "begingroup beta beth between bf bgroup big bigcap bigcirc bigcup bigg biggl biggm biggr bigl bigm "
    "bigodot bigoplus bigotimes bigr bigsqcup bigstar bigtriangledown bigtriangleup biguplus bigvee bigwedge "
    "binom blacklozenge blacksquare blacktriangle blacktriangledown blacktriangleleft blacktriangleright blue "
    "blueA blueB blueC blueD blueE bm bmod bold boldsymbol bot bowtie boxdot boxed boxminus boxplus boxtimes "
    "bra bra@ket bra@set brace brack braket breve bull bullet bumpeq c cal cancel cap cdot cdotp cdots "
    "centerdot cfrac ch char check checkmark chi choose circ circeq circlearrowleft circlearrowright circledR "
    "circledS circledast circledcirc circleddash clap clubs clubsuit cnums colon colonapprox coloncolon "
    "coloncolonapprox coloncolonequals coloncolonminus coloncolonsim coloneq coloneqq colonequals colonminus "
    "colonsim color colorbox complement cong coprod copyright cos cosec cosh cot cotg coth csc ctg cth cup "
    "curlyeqprec curlyeqsucc curlyvee curlywedge curvearrowleft curvearrowright dArr dag dagger daleth darr "
    "dashleftarrow dashrightarrow dashv dbinom dblcolon ddag ddagger ddddot dddot ddot ddots def deg degree "
    "delta det dfrac diagdown diagup diamond diamonds diamondsuit digamma dim displaystyle div divideontimes "
    "dot doteq doteqdot dotplus dots dotsb dotsc dotsi dotsm dotso dotsx doublebarwedge doublecap doublecup "
    "downarrow downdownarrows downharpoonleft downharpoonright edef egroup ell emph empty emptyset end "
    "endgroup enskip enspace epsilon eqcirc eqcolon eqqcolon eqsim eqslantgtr eqslantless equalscolon "
    "equalscoloncolon equiv errmessage eta eth exist exists exp expandafter fallingdotseq fbox fcolorbox flat "
    "footnotesize forall frac frak frown futurelet gamma gcd gdef ge genfrac geq geqq geqslant gets gg ggg "
    "gggtr gimel global gnapprox gneq gneqq gnsim goldA goldB goldC goldD goldE grave gray grayA grayB grayC "
    "grayD grayE grayF grayG grayH grayI green greenA greenB greenC greenD greenE gt gtrapprox gtrdot "
    "gtreqless gtreqqless gtrless gtrsim gvertneqq hArr harr hat hbar hbox hdashline hearts heartsuit hline "
    "hom hookleftarrow hookrightarrow hphantom href hskip hslash hspace html@mathml htmlClass htmlData htmlId "
    "htmlStyle huge iff iiint iint image imageof imath impliedby implies in includegraphics inf infin infty "
    "injlim int intercal intop iota isin it jmath kaBlue kaGreen kappa ker kern ket lArr lBrace lVert lambda "
    "land lang langle large larr lbrace lbrack lceil ldotp ldots le leadsto left leftarrow leftarrowtail "
    "leftharpoondown leftharpoonup leftleftarrows leftrightarrow leftrightarrows leftrightharpoons "
    "leftrightsquigarrow leftthreetimes leq leqq leqslant lessapprox lessdot lesseqgtr lesseqqgtr lessgtr "
    "lesssim let lfloor lg lgroup lhd lim liminf limits limsup ll llap llbracket llcorner lll llless "
    "lmoustache ln lnapprox lneq lneqq lnot lnsim log long longleftarrow longleftrightarrow longmapsto "
    "longrightarrow looparrowleft looparrowright lor lozenge lparen lq lrArr lrarr lrcorner lt ltimes lvert "
    "lvertneqq maltese mapsfrom mapsto maroonA maroonB maroonC maroonD maroonE mathbb mathbf mathbin mathcal "
    "mathchoice mathclap mathclose mathellipsis mathfrak mathinner mathit mathllap mathnormal mathop mathopen "
    "mathord mathpunct mathreflectbox mathrel mathring mathrlap mathrm mathscr mathsf mathsfit mathsterling "
    "mathstrut mathtt max measuredangle medspace message mho mid middle min mintA mintB mintC minuscolon "
    "minuscoloncolon minuso mkern mod models mp mskip mu multimap nLeftarrow nLeftrightarrow nRightarrow "
    "nVDash nVdash nabla natnums natural ncong ne nearrow neg negmedspace negthickspace negthinspace neq "
    "newcommand newline nexists ngeq ngeqq ngeqslant ngtr ni nleftarrow nleftrightarrow nleq nleqq nleqslant "
    "nless nmid nobreak nobreakspace noexpand nolimits nonumber normalsize not notag notin notni nparallel "
    "nprec npreceq nrightarrow nshortmid nshortparallel nsim nsubseteq nsubseteqq nsucc nsucceq nsupseteq "
    "nsupseteqq ntriangleleft ntrianglelefteq ntriangleright ntrianglerighteq nu nvDash nvdash nwarrow odot "
    "oiiint oiint oint omega omicron ominus operatorname operatorname@ operatornamewithlimits oplus orange "
    "ordinarycolon origof oslash otimes over overbrace overbracket overgroup overleftarrow overleftharpoon "
    "overleftrightarrow overline overlinesegment overrightarrow overrightharpoon overset owns parallel "
    "partial perp phantom phase phi pi pink pitchfork plim plusmn pm pmb pmod pod pounds prec precapprox "
    "preccurlyeq preceq precnapprox precneqq precnsim precsim prime prod projlim propto providecommand psi "
    "purple purpleA purpleB purpleC purpleD purpleE qquad quad r rArr rBrace rVert raisebox rang rangle rarr "
    "ratio rbrace rbrack rceil real reals red redA redB redC redD redE reflectbox relax renewcommand "
    "restriction rfloor rgroup rhd rho right rightarrow rightarrowtail rightharpoondown rightharpoonup "
    "rightleftarrows rightleftharpoons rightrightarrows rightsquigarrow rightthreetimes risingdotseq rlap rm "
    "rmoustache rparen rq rrbracket rtimes rule rvert scriptscriptstyle scriptsize scriptstyle sdot searrow "
    "sec sect set setminus sf sh sharp shortmid shortparallel show sigma sim simcolon simcoloncolon simeq sin "
    "sinh sixptsize small smallfrown smallint smallsetminus smallsmile smash smile sout space spades "
    "spadesuit sphericalangle sqcap sqcup sqrt sqsubset sqsubseteq sqsupset sqsupseteq square stackrel star "
    "sub sube subset subseteq subseteqq subsetneq subsetneqq substack succ succapprox succcurlyeq succeq "
    "succnapprox succneqq succnsim succsim sum sup supe supset supseteq supseteqq supsetneq supsetneqq surd "
    "swarrow tag tag@literal tag@paren tan tanh tau tbinom tealA tealB tealC tealD tealE text textbf "
    "textcircled textcolor textcopyright textit textmd textnormal textregistered textrm textsf textstyle "
    "texttt textup tfrac tg th therefore theta thetasym thickapprox thicksim thickspace thinspace tilde times "
    "tiny tmspace to top triangle triangledown triangleleft trianglelefteq triangleq triangleright "
    "trianglerighteq tt twoheadleftarrow twoheadrightarrow u uArr uarr ulcorner underbar underbrace "
    "underbracket undergroup underleftarrow underleftrightarrow underline underlinesegment underrightarrow "
    "underset unlhd unrhd uparrow updownarrow upharpoonleft upharpoonright uplus upsilon upuparrows urcorner "
    "url utilde v vDash varDelta varGamma varLambda varOmega varPhi varPi varPsi varSigma varTheta varUpsilon "
    "varXi varepsilon varinjlim varkappa varliminf varlimsup varnothing varphi varpi varprojlim varpropto "
    "varrho varsigma varsubsetneq varsubsetneqq varsupsetneq varsupsetneqq vartheta vartriangle "
    "vartriangleleft vartriangleright varvdots vcentcolon vcenter vdash vdots vec vee veebar verb vert "
    "vphantom wedge weierp widecheck widehat widetilde wp wr xLeftarrow xLeftrightarrow xRightarrow xcancel "
    "xdef xhookleftarrow xhookrightarrow xi xleftarrow xleftequilibrium xleftharpoondown xleftharpoonup "
    "xleftrightarrow xleftrightharpoons xlongequal xmapsto xrightarrow xrightequilibrium xrightharpoondown "
    "xrightharpoonup xrightleftarrows xrightleftharpoons xtofrom xtwoheadleftarrow xtwoheadrightarrow yen "
    "zeta"
).split())

_ORTAMLAR = frozenset((
    "Bmatrix Bmatrix* CD Vmatrix Vmatrix* align align* alignat alignat* aligned alignedat array bmatrix "
    "bmatrix* cases darray dcases drcases equation equation* gather gather* gathered matrix matrix* pmatrix "
    "pmatrix* rcases smallmatrix subarray vmatrix vmatrix*"
).split())

_KOMUT = re.compile(r"\\([A-Za-z@]+)")
_ORTAM = re.compile(r"\\(begin|end)\s*\{([^{}]*)\}")
_METIN = re.compile(r"\\(?:text|textbf|textit|textrm|textsf|texttt|textnormal|mbox|hbox)\s*\{")
_FORMUL = re.compile(r"\$\$(.+?)\$\$|(?<![\\$])\$(?!\s)([^$\n]+?)(?<!\s)\$", re.S)


def _metinsiz(latex: str) -> str:
    r"""\text{...} gibi metin kiplerinin içini boşaltır: orada _ ^ gibi işaretler matematik anlamı taşımaz."""
    sonuc, konum = [], 0
    for eslesme in _METIN.finditer(latex):
        if eslesme.start() < konum:
            continue
        derinlik, i = 1, eslesme.end()
        while i < len(latex) and derinlik:
            if latex[i] == "\\":
                i += 2
                continue
            derinlik += {"{": 1, "}": -1}.get(latex[i], 0)
            i += 1
        if derinlik:  # Kapanmamış metin kipi: olduğu gibi bırakılır, parantez sayımı yakalar.
            break
        sonuc.append(latex[konum:eslesme.end()] + "}")
        konum = i
    return "".join(sonuc) + latex[konum:]


def formul_hatasi(latex: str) -> str | None:
    """Formül derlenemeyecekse nedenini, sorun görülmediyse None döndürür."""
    if not latex.strip():
        return "formül boş"
    govde = _metinsiz(latex)
    # Kaçışlı karakterler (\{ \} \\ \% \, ...) parantez ve simge sayımına girmesin.
    duz = re.sub(r"\\[^A-Za-z@]", "  ", govde)

    derinlik = 0
    for harf in duz:
        derinlik += {"{": 1, "}": -1}.get(harf, 0)
        if derinlik < 0:
            return "fazladan kapanan süslü parantez }"
    if derinlik:
        return "kapanmayan süslü parantez {"

    yigin = []
    for tur, ad in _ORTAM.findall(govde):
        if ad not in _ORTAMLAR:
            return f"tanınmayan ortam: {ad}"
        if tur == "begin":
            yigin.append(ad)
        elif not yigin or yigin.pop() != ad:
            return f"\\end{{{ad}}} eşleşmiyor"
    if yigin:
        return f"\\begin{{{yigin[-1]}}} kapanmamış"

    komutlar = _KOMUT.findall(duz)
    if komutlar.count("left") != komutlar.count("right"):
        return "\\left ile \\right sayısı eşit değil"
    for komut in komutlar:
        if komut not in _KOMUTLAR and komut not in ("begin", "end"):
            return f"tanınmayan komut: \\{komut}"

    if "&" in duz and not _ORTAM.search(govde):
        return "& işareti bir tablo ya da hizalama ortamının dışında"

    # Art arda iki üst ya da iki alt simge (a^b^c) hatadır. Süslü parantezli gruplar ve komutlar tek öğe sayılır;
    # iç içe gruplar en içten başlanarak tek tek denetlenir.
    sade = re.sub(r"\\[A-Za-z@]+\s*", "K", _ORTAM.sub(" ", duz))
    oge = r"\s*[^\s^_]\s*"

    def simge_hatasi(parca: str) -> str | None:
        if re.search(r"\^" + oge + r"(?:_" + oge + r")?\^", parca):
            return "art arda iki üst simge"
        if re.search(r"_" + oge + r"(?:\^" + oge + r")?_", parca):
            return "art arda iki alt simge"
        if re.search(r"[\^_]\s*(?:$|[\^_&])", parca):
            return "üst ya da alt simgenin içeriği yok"
        return None

    while True:
        gruplar = re.findall(r"\{([^{}]*)\}", sade)
        for grup in gruplar:
            if (hata := simge_hatasi(grup)) is not None:
                return hata
        if not gruplar:
            break
        sade = re.sub(r"\{[^{}]*\}", "G", sade)
    return simge_hatasi(sade)


def formul_uyarilari(markdown: str) -> list[dict]:
    """Markdown'daki derlenemeyecek formüller için inceleme uyarıları."""
    uyarilar, gorulen = [], set()
    for eslesme in _FORMUL.finditer(markdown):
        latex = eslesme.group(1) if eslesme.group(1) is not None else eslesme.group(2)
        neden = formul_hatasi(latex)
        if neden and latex not in gorulen:
            gorulen.add(latex)
            uyarilar.append({"tur": "formul_derlenmiyor", "alinti": latex.strip()[:300],
                             "metin": f"Bu formül çizilemeyecek gibi görünüyor ({neden}); kaynakla karşılaştırıp düzeltin."})
    return uyarilar
