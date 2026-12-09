# Seslendirme işçisi: Piper CPU'da çalışır; ARM64 ve x86'da aynı imaj kurulur.
FROM python:3.12-slim

RUN apt-get update \
    && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends ffmpeg curl ca-certificates \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /srv/ses
COPY requirements.txt ./
RUN python -m pip install --no-cache-dir -r requirements.txt

# Ses modelleri sabit bir sürümden indirilir (rhasspy/piper-voices; veri kümeleri CC0).
ARG SES_SURUMU=2083514c726ed4e54d15dbf8d86285d6059642f0
RUN mkdir -p sesler && for ses in fettah fahrettin; do for uzanti in onnx onnx.json; do \
      curl -fL -o "sesler/tr_TR-$ses-medium.$uzanti" \
        "https://huggingface.co/rhasspy/piper-voices/resolve/$SES_SURUMU/tr/tr_TR/$ses/medium/tr_TR-$ses-medium.$uzanti"; \
    done; done

COPY servis.py ./
ENV PYTHONUNBUFFERED=1
# Kap içinde bütün arayüzleri dinler; dışarıya yalnız WireGuard adresinden açılır.
CMD ["python", "-m", "uvicorn", "servis:app", "--host", "0.0.0.0", "--port", "8012"]
