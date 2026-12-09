"""Seslendirme işçisi (ADR-005 A3): metni iki Türkçe sesle okur, MP3 döndürür. Yalnız ai-service erişir.

POST /seslendir  {"bolumler": [{"konusmaci": "A"|"B", "metin": "..."}]}  ->  audio/mpeg
Sesler Piper modelleridir (veri kümeleri CC0); imaj kurulurken indirilir.
"""
import pathlib
import subprocess
import tempfile
import threading
import wave

from fastapi import FastAPI, HTTPException
from fastapi.responses import Response
from piper import PiperVoice
from pydantic import BaseModel, Field

SESLER = pathlib.Path("/srv/ses/sesler")
MODELLER = {"A": SESLER / "tr_TR-fettah-medium.onnx", "B": SESLER / "tr_TR-fahrettin-medium.onnx"}
ARA = 0.35  # bölümler arası sessizlik (sn)

app = FastAPI(title="EduPlatform seslendirme işçisi")
_kilit = threading.Lock()
_sesler: dict[str, PiperVoice] = {}


class Bolum(BaseModel):
    konusmaci: str = Field(default="A", max_length=1)
    metin: str = Field(min_length=1, max_length=5000)


class Istek(BaseModel):
    bolumler: list[Bolum] = Field(min_length=1, max_length=400)


def _ses(ad: str) -> PiperVoice:
    ad = ad if ad in MODELLER else "A"
    if ad not in _sesler:
        _sesler[ad] = PiperVoice.load(str(MODELLER[ad]))
    return _sesler[ad]


@app.get("/saglik")
def saglik():
    return {"durum": "hazir", "sesler": sorted(ad for ad, yol in MODELLER.items() if yol.exists())}


@app.post("/seslendir")
def seslendir(istek: Istek):
    with _kilit, tempfile.TemporaryDirectory() as gecici:
        girdiler, suzgecler = [], []
        for i, bolum in enumerate(istek.bolumler):
            dosya = pathlib.Path(gecici) / f"{i:03d}.wav"
            with wave.open(str(dosya), "wb") as w:
                _ses(bolum.konusmaci).synthesize_wav(bolum.metin, w)
            girdiler += ["-i", str(dosya)]
            suzgecler.append(f"[{i}:a]apad=pad_dur={ARA}[s{i}]")
        adet = len(istek.bolumler)
        zincir = ";".join(suzgecler) + ";" + "".join(f"[s{i}]" for i in range(adet)) + f"concat=n={adet}:v=0:a=1,loudnorm=I=-18:TP=-1.5[c]"
        cikti = pathlib.Path(gecici) / "cikti.mp3"
        sonuc = subprocess.run(
            ["ffmpeg", "-v", "error", "-y", *girdiler, "-filter_complex", zincir, "-map", "[c]", "-ac", "1", "-ar", "44100",
             "-c:a", "libmp3lame", "-q:a", "5", str(cikti)], capture_output=True, text=True)
        if sonuc.returncode != 0:
            raise HTTPException(status_code=500, detail="Ses dosyası üretilemedi.")
        return Response(content=cikti.read_bytes(), media_type="audio/mpeg")
